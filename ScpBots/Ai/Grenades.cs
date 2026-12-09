using System.Linq;
using InventorySystem.Items.ThrowableProjectiles;
using InventorySystem.Disarming;
using LabApi.Features.Wrappers;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using ScpBots.Core;
using UnityEngine;
using ThrowableItem = InventorySystem.Items.ThrowableProjectiles.ThrowableItem;

namespace ScpBots.Ai
{
    /// <summary>
    /// Granadas estilo CS: HE em grupos ou em quem está atrás de cobertura (última posição vista), flash em quem está à vista.
    /// Usa o fluxo de servidor do próprio item, o mesmo de um jogador:
    /// equipar → ServerProcessInitiation (puxar o pino) → esperar ThrowingAnimTime → ServerProcessThrowConfirmation.
    /// Assim os eventos ThrowingProjectile/ThrewProjectile do LabAPI disparam e o projétil é o real do jogo.
    /// O ângulo de arremesso é calculado simulando a trajetória com a velocidade e o "upwards factor" da granada.
    /// Nunca joga se houver aliado perto do ponto de impacto ou se o próprio bot estiver perto demais.
    /// </summary>
    public sealed class Grenades
    {
        private enum Phase { None, Equipping, Priming }

        private const float DecisionInterval = 1.5f;

        private readonly BotController _bot;
        private Phase _phase;
        private float _phaseUntil;
        private float _deadline;
        private ushort _serial;
        private ItemType _type;
        private Vector3 _targetPoint;
        private bool _fullForce;
        private float _aimPitch;
        private float _nextDecision;
        private float _cooldownUntil;

        public Grenades(BotController bot) => _bot = bot;

        public bool Busy => _phase != Phase.None;

        /// <summary>Decide se vale jogar uma granada agora. Retorna true se começou um arremesso.</summary>
        /// <summary>
        /// SCP-2176 na fuga: a lâmpada quebra na sala onde cai, apaga as luzes e fecha/tranca as portas dessa sala por 13 s.
        /// O bot joga no perseguidor (de preferência SCP) quando ele está em OUTRA sala, a 4–18 m e à vista,
        /// para prendê-lo lá dentro. Nunca se houver aliado, neutro ou prisioneiro naquela sala.
        /// </summary>
        public bool ConsiderFleeThrow(ReferenceHub target)
        {
            if (Busy || target == null || !Plugin.Instance.Config.UseScp2176 || _bot.Consumables.Busy
                || Time.time < _cooldownUntil || Time.time < _nextDecision)
                return false;
            _nextDecision = Time.time + DecisionInterval;
            Item bulb = Find(ItemType.SCP2176);
            if (bulb == null || !_bot.Perception.TargetVisible)
                return false;

            Vector3 point = BotController.ChestOf(target);
            float dist = Vector3.Distance(_bot.Position, point);
            if (dist < 4f || dist > 18f)
                return false;
            LabApi.Features.Wrappers.Room theirs = Navigator.RoomAt(point);
            LabApi.Features.Wrappers.Room mine = Navigator.RoomAt(_bot.Position);
            if (theirs == null || mine == null || theirs == mine)
                return false; // na mesma sala o bot se trancaria junto
            if (CountInRoom(theirs) > 0)
                return false;
            return Begin(bulb, point, dist);
        }

        /// <summary>Aliados, neutros e prisioneiros na sala (quem seria trancado junto).</summary>
        private int CountInRoom(LabApi.Features.Wrappers.Room room)
        {
            int n = 0;
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub == _bot.Hub || !hub.IsAlive() || !(hub.roleManager.CurrentRole is IFpcRole fpc))
                    continue;
                bool protect = Teams.IsAlly(_bot.Hub, hub) || hub.GetTeam() == Team.OtherAlive || hub.inventory.IsDisarmed();
                if (protect && Navigator.RoomAt(fpc.FpcModule.Position) == room)
                    n++;
            }
            return n;
        }

        public bool Consider(ReferenceHub target, bool visible)
        {
            if (Busy || target == null || !(Plugin.Instance.Config.ThrowGrenades || Plugin.Instance.Config.UseScp018))
                return false;
            if (Time.time < _cooldownUntil || Time.time < _nextDecision)
                return false;
            _nextDecision = Time.time + DecisionInterval;

            Vector3 point = visible ? BotController.ChestOf(target) : _bot.Perception.LastSeenPosition;
            point.y -= 0.9f; // mira no chão perto dos pés
            float dist = Vector3.Distance(_bot.Position, point);
            int enemiesNear = CountNear(point, 5f, enemies: true);

            bool grenades = Plugin.Instance.Config.ThrowGrenades;
            Item flash = grenades ? Find(ItemType.GrenadeFlash) : null;
            Item he = grenades ? Find(ItemType.GrenadeHE) : null;

            // HE: alvo atrás de cobertura ou 2+ inimigos juntos, a uma distância segura.
            if (he != null && dist >= 8f && dist <= 28f && (!visible || enemiesNear >= 2) && IsSafe(point, 7f)
                && Random.value < Chance(enemiesNear))
                return Begin(he, point, dist);

            // SCP-018: bola que quica e ganha velocidade, ótima em salas fechadas. Acerta todo mundo depois de alguns
            // segundos, então só joga sem nenhum aliado/neutro/prisioneiro a 30 m do alvo nem do próprio bot.
            Item ball = Plugin.Instance.Config.UseScp018 ? Find(ItemType.SCP018) : null;
            if (ball != null && visible && dist >= 10f && dist <= 25f && CountNear(point, 30f, enemies: false) == 0
                && CountNear(_bot.Position, 30f, enemies: false) == 0
                && Random.value < Chance(enemiesNear) * (target.GetTeam() == Team.SCPs ? 1f : 0.5f))
                return Begin(ball, point, dist);

            // Flash: inimigo à vista a média distância (cega antes de avançar).
            if (flash != null && visible && dist >= 6f && dist <= 20f && IsSafe(point, 10f)
                && Random.value < Chance(enemiesNear) * 0.7f)
                return Begin(flash, point, dist);

            return false;
        }

        public void Tick()
        {
            if (!Busy)
                return;

            ThrowableItem item = _bot.Hub.inventory.CurInstance as ThrowableItem;
            bool holding = item != null && item.ItemSerial == _serial;

            if (Time.time > _deadline)
            {
                Abort();
                return;
            }

            _bot.Navigator.Stop();
            AimTowards();

            switch (_phase)
            {
                case Phase.Equipping:
                    if (Time.time < _phaseUntil)
                        return;
                    if (!holding)
                    {
                        Abort();
                        return;
                    }
                    item.ServerProcessInitiation();
                    _fullForce = ChooseForce(item, out _aimPitch);
                    _phase = Phase.Priming;
                    _phaseUntil = Time.time + item.ThrowingAnimTime + 0.15f;
                    break;

                case Phase.Priming:
                    if (!holding)
                    {
                        Abort();
                        return;
                    }
                    if (Time.time < _phaseUntil || !Aimed())
                        return;
                    Transform cam = _bot.Hub.PlayerCameraReference;
                    item.ServerProcessThrowConfirmation(_fullForce, cam.position, cam.rotation, Vector3.zero);
                    bool ball = _type == ItemType.SCP018;
                    Finish();
                    if (ball)
                        _bot.Retreat(6f); // a bola quica e, passado um tempo, acerta qualquer um: sai de perto
                    break;
            }
        }

        /// <summary>Cancela (troca de estado, perigo...). Volta para a arma.</summary>
        public void Abort()
        {
            if (!Busy)
                return;
            if (_bot.Hub.inventory.CurInstance is ThrowableItem item && item.ItemSerial == _serial)
                item.ServerProcessCancellation();
            Finish();
        }

        private void Finish()
        {
            _phase = Phase.None;
            _serial = 0;
            _cooldownUntil = Time.time + 8f;
            _bot.Combat.ForceWeaponSwitchSoon();
        }

        private bool Begin(Item item, Vector3 point, float dist)
        {
            _serial = item.Serial;
            _type = item.Type;
            _targetPoint = point;
            _aimPitch = Mathf.Clamp(dist * 1.2f, 5f, 35f); // provisório até saber a velocidade do item
            _phase = Phase.Equipping;
            _phaseUntil = Time.time + 0.6f;
            _deadline = Time.time + 5f;
            _bot.Combat.StopMicro();
            _bot.Combat.StopJailbird();
            _bot.Hub.inventory.ServerSelectItem(item.Serial);
            return true;
        }

        private void AimTowards()
        {
            FirstPersonMovementModule fpc = _bot.Fpc;
            if (fpc == null)
                return;
            Vector3 d = _targetPoint - _bot.EyePosition;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float step = _bot.Profile.TurnSpeed * Time.deltaTime;
            fpc.MouseLook.CurrentHorizontal = Mathf.MoveTowardsAngle(fpc.MouseLook.CurrentHorizontal, yaw, step);
            fpc.MouseLook.CurrentVertical = Mathf.MoveTowards(fpc.MouseLook.CurrentVertical, _aimPitch, step);
        }

        private bool Aimed()
        {
            FirstPersonMovementModule fpc = _bot.Fpc;
            if (fpc == null)
                return false;
            Vector3 d = _targetPoint - _bot.EyePosition;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            return Mathf.Abs(Mathf.DeltaAngle(fpc.MouseLook.CurrentHorizontal, yaw)) < 3f
                   && Mathf.Abs(fpc.MouseLook.CurrentVertical - _aimPitch) < 3f;
        }

        /// <summary>
        /// Escolhe força (fraca/forte) e ângulo simulando a fórmula do jogo:
        /// v = (forward + camUp * upwardsFactor * (1 - |forward·up|)) * startVelocity, com gravidade, sem arrasto.
        /// Fica com o menor ângulo cujo alcance chega mais perto da distância até o alvo.
        /// </summary>
        private bool ChooseForce(ThrowableItem item, out float pitch)
        {
            Vector3 eye = _bot.EyePosition;
            Vector3 flat = Navigator.Flat(_targetPoint - eye);
            float dist = flat.magnitude;
            float dy = _targetPoint.y - eye.y;
            float g = Mathf.Abs(Physics.gravity.y);

            float bestErr = float.MaxValue;
            pitch = 15f;
            bool full = true;
            foreach (bool useFull in new[] { false, true })
            {
                ThrowableItem.ProjectileSettings s = useFull ? item.FullThrowSettings : item.WeakThrowSettings;
                for (float p = -10f; p <= 60f; p += 2f)
                {
                    float rad = p * Mathf.Deg2Rad;
                    float fx = Mathf.Cos(rad), fy = Mathf.Sin(rad);      // forward (horizontal, vertical)
                    float ux = -Mathf.Sin(rad), uy = Mathf.Cos(rad);     // camera up
                    float k = s.UpwardsFactor * (1f - Mathf.Abs(fy));
                    float vx = (fx + ux * k) * s.StartVelocity;
                    float vy = (fy + uy * k) * s.StartVelocity;
                    if (vx <= 0.1f)
                        continue;
                    float t = dist / vx;
                    float yAt = vy * t - 0.5f * g * t * t;
                    float err = Mathf.Abs(yAt - dy);
                    if (err < bestErr)
                    {
                        bestErr = err;
                        pitch = p;
                        full = useFull;
                    }
                }
            }
            return full;
        }

        private Item Find(ItemType type) => _bot.Player.Items.FirstOrDefault(i => i.Type == type);

        private float Chance(int enemiesNear)
        {
            float baseChance;
            switch (_bot.Difficulty)
            {
                case BotDifficulty.Easy: baseChance = 0.15f; break;
                case BotDifficulty.Hard: baseChance = 0.45f; break;
                case BotDifficulty.Expert: baseChance = 0.6f; break;
                default: baseChance = 0.3f; break;
            }
            return Mathf.Clamp01(baseChance + 0.15f * Mathf.Max(0, enemiesNear - 1));
        }

        /// <summary>Nenhum aliado vivo (nem o próprio bot) a menos de "radius" do ponto de impacto.</summary>
        private bool IsSafe(Vector3 point, float radius)
        {
            if (Vector3.Distance(_bot.Position, point) < radius)
                return false;
            return CountNear(point, radius, enemies: false) == 0;
        }

        private int CountNear(Vector3 point, float radius, bool enemies)
        {
            int n = 0;
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub == _bot.Hub || !hub.IsAlive() || !(hub.roleManager.CurrentRole is IFpcRole fpc))
                    continue;
                bool disarmed = hub.inventory.IsDisarmed();
                // "Não pode atingir": aliados, neutros (Tutorial) e prisioneiros algemados.
                bool match = enemies
                    ? Teams.IsEnemy(_bot.Hub, hub) && !disarmed
                    : Teams.IsAlly(_bot.Hub, hub) || hub.GetTeam() == Team.OtherAlive || disarmed;
                if (match && Vector3.Distance(fpc.FpcModule.Position, point) <= radius)
                    n++;
            }
            return n;
        }
    }
}
