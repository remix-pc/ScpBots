using System.Linq;
using InventorySystem.Items.Firearms.Modules;
using InventorySystem.Disarming;
using InventorySystem.Items.Jailbird;
using InventorySystem.Items.MicroHID.Modules;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using LabApi.Features.Wrappers;
using ScpBots.Core;
using UnityEngine;
using JailbirdItem = LabApi.Features.Wrappers.JailbirdItem;

namespace ScpBots.Ai
{
    /// <summary>
    /// Combate estilo CS: tempo de reação, mira com velocidade de giro e erro que diminui enquanto acompanha o alvo,
    /// rajadas curtas com pausa, recarga e troca para a melhor arma. Nunca atira com aliado na linha de tiro.
    /// O tiro é o input emulado do dummy ("Shoot->Click"), então dano, recuo, munição e hitreg são os do jogo.
    /// </summary>
    public sealed class Combat
    {
        private readonly BotController _bot;
        private float _nextShot;
        private int _burstCount;
        private float _nextErrorRoll;
        private Vector3 _errorOffset;
        private bool _aimHead;
        private ReferenceHub _errorFor;
        private float _nextReloadTry;
        private float _nextSwitch;
        private float _strafeUntil;
        private float _strafeSign = 1f;

        public Combat(BotController bot) => _bot = bot;

        public FirearmItem CurrentFirearm => _bot.Player.CurrentItem as FirearmItem;

        public static int Tier(ItemType type)
        {
            switch (type)
            {
                case ItemType.GunCOM15: return 1;
                case ItemType.GunCOM18: return 2;
                case ItemType.GunCom45: return 3;
                case ItemType.GunRevolver: return 3;
                case ItemType.GunFSP9: return 4;
                case ItemType.GunCrossvec: return 5;
                case ItemType.GunShotgun: return 5;
                case ItemType.GunA7: return 6;
                case ItemType.GunAK: return 6;
                case ItemType.GunE11SR: return 7;
                case ItemType.GunLogicer: return 7;
                case ItemType.GunFRMG0: return 8;
                // SCP-127: automática, carregador se regenera sozinho (sem recarga) e sobe de nível com abates.
                case ItemType.GunSCP127: return Plugin.Instance.Config.UseScp127 ? 8 : 0;
                default: return 0; // Micro, Disruptor e Jailbird têm lógica própria; o resto os bots não usam
            }
        }

        public int TotalAmmo(FirearmItem fa) => fa.StoredAmmo + fa.ChamberedAmmo + (Regenerates(fa) ? 0 : _bot.Player.GetAmmo(fa.AmmoType));

        /// <summary>SCP-127 não usa munição do inventário: o carregador volta sozinho depois de uma pausa sem atirar.</summary>
        public static bool Regenerates(FirearmItem fa) => fa.Type == ItemType.GunSCP127;

        public FirearmItem BestFirearm()
        {
            return _bot.Player.Items.OfType<FirearmItem>()
                .Where(f => Tier(f.Type) > 0 && TotalAmmo(f) > 0)
                .OrderByDescending(f => Tier(f.Type))
                .FirstOrDefault();
        }

        public int BestTierOwned()
        {
            int best = 0;
            foreach (Item item in _bot.Player.Items)
                best = Mathf.Max(best, Tier(item.Type));
            return best;
        }

        public bool IsArmed => BestFirearm() != null || UsableMicro() != null || UsableDisruptor() != null || UsableJailbird() != null;

        /// <summary>Depois de jogar uma granada: volta para a arma rápido.</summary>
        public void ForceWeaponSwitchSoon() => _nextSwitch = Time.time + 0.4f;

        private float _holdUntil;

        /// <summary>Não troca para a arma por alguns segundos (ex.: cartão na mão para abrir uma porta).</summary>
        public void HoldCurrentItem(float seconds) => _holdUntil = Time.time + seconds;

        public void EnsureWeaponEquipped()
        {
            if (Time.time < _nextSwitch || Time.time < _holdUntil)
                return;
            FirearmItem best = BestFirearm();
            if (best == null)
            {
                // Sem arma de fogo com munição: Micro-HID (gatilho solto), senão Disruptor, senão Jailbird.
                Item fallback = (Item)UsableMicro() ?? (Item)UsableDisruptor() ?? UsableJailbird();
                if (fallback != null && _bot.Player.CurrentItem?.Serial != fallback.Serial)
                {
                    if (_chargeHeld)
                        StopJailbird();
                    _nextSwitch = Time.time + 1f;
                    _bot.Hub.inventory.ServerSelectItem(fallback.Serial);
                }
                return;
            }
            if (_microHeld)
                StopMicro(); // nunca guardar o Micro com o gatilho apertado
            if (IsDisruptorFiring())
                return; // deixa o disparo do Disruptor terminar
            if (_chargeHeld || IsCharging())
            {
                StopJailbird();
                if (IsCharging())
                    return; // termina a investida antes de trocar
            }
            FirearmItem current = CurrentFirearm;
            if (current != null && current.Serial == best.Serial)
                return;
            if (current != null && Tier(current.Type) > 0 && (current.StoredAmmo + current.ChamberedAmmo > 0 || current.IsReloadingOrUnloading))
                return; // não troca no meio do tiroteio se a atual ainda serve
            _nextSwitch = Time.time + 1f;
            _bot.Hub.inventory.ServerSelectItem(best.Serial);
        }

        public void Engage(ReferenceHub target)
        {
            float targetDist = Vector3.Distance(_bot.EyePosition, BotController.ChestOf(target));
            if (WantsMicro(targetDist))
            {
                StopJailbird();
                EngageMicro(target, targetDist);
                return;
            }
            StopMicro();
            if (WantsDisruptor(target, targetDist))
            {
                StopJailbird();
                EngageDisruptor(target, targetDist);
                return;
            }
            StopDisruptor();
            if (WantsJailbird(targetDist))
            {
                EngageJailbird(target, targetDist);
                return;
            }
            StopJailbird();
            EnsureWeaponEquipped();
            DifficultyProfile p = _bot.Profile;

            Vector3 eye = _bot.EyePosition;
            Vector3 aimPoint = AimPoint(target);
            float dist = Vector3.Distance(eye, aimPoint);

            // Erro de mira: re-sorteado de tempos em tempos, menor quanto mais tempo acompanhando o alvo.
            float tracking = Time.time - _bot.Perception.TargetAcquiredAt;
            if (_errorFor != target || Time.time >= _nextErrorRoll)
            {
                _errorFor = target;
                _nextErrorRoll = Time.time + 0.35f;
                _aimHead = Random.value < p.HeadshotChance;
                float factor = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(tracking / 2.5f));
                float radius = Mathf.Tan(p.AimError * factor * Mathf.Deg2Rad) * dist;
                _errorOffset = Random.insideUnitSphere * radius;
            }
            aimPoint += _errorOffset;
            _bot.LookAt(aimPoint, p.TurnSpeed);

            Movement(target, dist);

            if (tracking < p.ReactionTime)
                return;

            FirearmItem fa = CurrentFirearm;
            if (fa == null || Tier(fa.Type) == 0 || fa.IsReloadingOrUnloading)
                return;

            if (fa.StoredAmmo + fa.ChamberedAmmo <= 0)
            {
                TryReload(fa);
                return;
            }

            // Só atira se a mira está perto o bastante do alvo.
            float angle = Vector3.Angle(_bot.Hub.PlayerCameraReference.forward, AimPoint(target) - eye);
            float allowed = Mathf.Max(3f, Mathf.Atan2(0.6f, dist) * Mathf.Rad2Deg * 1.5f);
            if (angle > allowed)
                return;

            if (!LineOfFireClear(target, dist))
                return;

            if (Time.time < _nextShot)
                return;

            if (DummyInput.InvokeItemAction(_bot.Hub, fa.Serial, "Shoot->Click"))
            {
                float rate = fa.Firerate;
                float interval = rate > 0.5f && rate < 40f ? 1f / rate : 0.15f;
                _nextShot = Time.time + interval * 1.05f;
                _burstCount++;
                if (_burstCount >= p.BurstShots + (dist < 8f ? 3 : 0))
                {
                    _burstCount = 0;
                    _nextShot += p.BurstPause * (dist > 20f ? 1.5f : 1f);
                }
            }
        }

        /// <summary>Recarrega fora de combate quando o pente não está cheio.</summary>
        public void IdleReload()
        {
            FirearmItem fa = CurrentFirearm;
            if (fa == null || Tier(fa.Type) == 0 || fa.IsReloadingOrUnloading)
                return;
            if (!Regenerates(fa) && fa.StoredAmmo < fa.MaxAmmo && _bot.Player.GetAmmo(fa.AmmoType) > 0)
                TryReload(fa);
        }

        public bool NeedsReload
        {
            get
            {
                FirearmItem fa = CurrentFirearm;
                return fa != null && (fa.IsReloadingOrUnloading || fa.StoredAmmo + fa.ChamberedAmmo <= 0);
            }
        }

        private void TryReload(FirearmItem fa)
        {
            if (Time.time < _nextReloadTry)
                return;
            _nextReloadTry = Time.time + 1f;
            if (Regenerates(fa) || _bot.Player.GetAmmo(fa.AmmoType) <= 0)
            {
                _nextSwitch = 0f;
                EnsureWeaponEquipped();
                return;
            }
            if (!DummyInput.InvokeItemAction(_bot.Hub, fa.Serial, "Reload->Click"))
                fa.Reload();
        }

        private void Movement(ReferenceHub target, float dist)
        {
            Navigator nav = _bot.Navigator;
            Vector3 toTarget = Navigator.Flat(BotController.ChestOf(target) - _bot.Position).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, toTarget);

            if (Time.time >= _strafeUntil)
            {
                _strafeUntil = Time.time + Random.Range(0.6f, 1.4f);
                _strafeSign = Random.value < 0.5f ? -1f : 1f;
                if (Random.value < 0.2f)
                    _strafeSign = 0f; // às vezes para e mira (como o CS)
            }

            bool reloading = NeedsReload;
            bool lowHp = _bot.Player.Health < _bot.Player.MaxHealth * 0.3f;

            Vector3 dir;
            if (reloading || lowHp)
                dir = -toTarget + right * _strafeSign * 0.6f;    // recua enquanto recarrega
            else if (dist > 22f)
                dir = toTarget + right * _strafeSign * 0.4f;     // aproxima
            else if (dist < 5f)
                dir = -toTarget + right * _strafeSign;           // abre distância
            else
                dir = right * _strafeSign;                       // strafe

            nav.MoveDirection(dir, false);
        }

        // ---------------------------------------------------------------- Micro-HID

        private const float MicroBeamRange = 6f;     // PrimaryFireModeModule.FiringRange
        private const float MicroSpinUpRange = 13f;  // começa a carregar (3 s) antes de chegar no alcance
        private const float MicroDropRange = 18f;    // longe disso volta para a arma de fogo
        private bool _microMode;
        private bool _microHeld;
        private ushort _microSerial;

        /// <summary>Micro-HID utilizável: não quebrado e com energia.</summary>
        public MicroHIDItem UsableMicro()
        {
            if (!Plugin.Instance.Config.UseMicroHid)
                return null;
            return _bot.Player.Items.OfType<MicroHIDItem>().FirstOrDefault(m => !m.IsBroken && m.Energy > 0.02f);
        }

        public bool UsingMicro => _microMode;

        /// <summary>
        /// Usa o Micro quando o alvo está perto (ou quando não há arma de fogo com munição).
        /// "Pegajoso": depois de escolher, só larga quando o alvo se afasta mais de 18 m.
        /// </summary>
        private bool WantsMicro(float dist)
        {
            if (UsableMicro() == null)
                return false;
            if (BestFirearm() == null)
                return true;
            return _microMode ? dist <= MicroDropRange : dist <= MicroSpinUpRange;
        }

        /// <summary>
        /// Micro-HID no modo primário, pelo input emulado do dummy: "Shoot->Hold" segura o gatilho,
        /// o jogo gira por ~3 s (WindingUp) e então dispara o raio (6 m, 400 dano/s) enquanto segurar.
        /// O bot avança até ~4 m, mira no peito e solta o gatilho se um aliado entrar na frente.
        /// </summary>
        private void EngageMicro(ReferenceHub target, float dist)
        {
            MicroHIDItem micro = UsableMicro();
            if (micro == null)
            {
                StopMicro();
                return;
            }
            _microMode = true;
            if (_bot.Player.CurrentItem?.Serial != micro.Serial)
            {
                ReleaseMicroTrigger();
                if (Time.time >= _nextSwitch)
                {
                    _nextSwitch = Time.time + 1f;
                    _bot.Hub.inventory.ServerSelectItem(micro.Serial);
                }
                return;
            }
            _microSerial = micro.Serial;

            Vector3 aimPoint = BotController.ChestOf(target);
            _bot.LookAt(aimPoint, _bot.Profile.TurnSpeed);

            // Aproxima até ficar dentro do raio, com um pouco de strafe.
            Vector3 toTarget = Navigator.Flat(aimPoint - _bot.Position).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, toTarget);
            if (Time.time >= _strafeUntil)
            {
                _strafeUntil = Time.time + Random.Range(0.6f, 1.4f);
                _strafeSign = Random.value < 0.5f ? -1f : 1f;
            }
            Vector3 dir = dist > 4.5f ? toTarget + right * _strafeSign * 0.3f
                        : dist < 2.5f ? -toTarget
                        : right * _strafeSign * 0.5f;
            _bot.Navigator.MoveDirection(dir, dist > 9f);

            bool reacted = Time.time - _bot.Perception.TargetAcquiredAt >= _bot.Profile.ReactionTime;
            float angle = Vector3.Angle(_bot.Hub.PlayerCameraReference.forward, aimPoint - _bot.EyePosition);
            bool aimed = angle < 12f;

            // Antes do raio sair (ainda girando) basta o alvo estar perto; já disparando, precisa mira e linha livre.
            bool hold = reacted && dist <= MicroSpinUpRange
                        && (micro.Phase != MicroHidPhase.Firing || (aimed && LineOfFireClear(target, Mathf.Min(dist, MicroBeamRange))));

            if (hold)
                PressMicroTrigger();
            else
                ReleaseMicroTrigger();
        }

        private void PressMicroTrigger()
        {
            if (_microHeld)
                return;
            if (DummyInput.InvokeItemAction(_bot.Hub, _microSerial, "Shoot->Hold"))
                _microHeld = true;
        }

        private void ReleaseMicroTrigger()
        {
            if (!_microHeld)
                return;
            // Se a ação não aparece (item já trocado), o próprio jogo zera o input ao guardar o item.
            DummyInput.InvokeItemAction(_bot.Hub, _microSerial, "Shoot->Release");
            _microHeld = false;
        }

        /// <summary>Solta o gatilho e sai do modo Micro (troca de estado, alvo perdido, granada...).</summary>
        public void StopMicro()
        {
            ReleaseMicroTrigger();
            _microMode = false;
        }
        // ---------------------------------------------------------------- Jailbird

        private const float JailbirdSwingRange = 2.2f;   // MeleeAutoSync.HitregRadius 1,5 m à frente da câmera
        private const float JailbirdUseRange = 5f;       // com arma de fogo, só troca bem de perto
        private const float JailbirdDropRange = 9f;
        private const float ChargeMinRange = 3.5f;
        private const float ChargeMaxRange = 9f;
        private bool _jailbirdMode;
        private bool _chargeHeld;
        private float _chargeHeldSince;
        private float _nextChargeTry;
        private float _nextSwing;
        private ushort _jailbirdSerial;

        /// <summary>Jailbird que ainda não quebrou.</summary>
        public JailbirdItem UsableJailbird()
        {
            if (!Plugin.Instance.Config.UseJailbird)
                return null;
            return _bot.Player.Items.OfType<JailbirdItem>().FirstOrDefault(j => j.WearState != JailbirdWearState.Broken);
        }

        /// <summary>
        /// Sem arma de fogo nem Micro: Jailbird sempre. Com arma de fogo: só quando o inimigo está colado
        /// (até 5 m, largando a 9 m) ou quando a arma está vazia/recarregando.
        /// </summary>
        private bool WantsJailbird(float dist)
        {
            if (UsableJailbird() == null)
                return false;
            if (BestFirearm() == null)
                return true;
            if (_jailbirdMode && IsCharging())
                return true; // nunca larga no meio da investida
            if (NeedsReload && dist <= JailbirdDropRange)
                return true;
            return _jailbirdMode ? dist <= JailbirdDropRange : dist <= JailbirdUseRange;
        }

        private bool IsCharging()
        {
            JailbirdItem jb = _bot.Player.CurrentItem as JailbirdItem;
            return jb != null && jb.IsCharging;
        }

        /// <summary>
        /// Jailbird pelo input emulado do dummy, como um jogador:
        /// "Shoot->Click" = golpe (o próprio item faz a detecção e o cooldown);
        /// "Zoom->Hold" = carregar a investida; o item dispara a investida sozinho ao fim da carga, aí o bot solta.
        /// Investe de 3,5 a 9 m com caminho livre de aliados; golpeia a até ~2,2 m.
        /// </summary>
        private void EngageJailbird(ReferenceHub target, float dist)
        {
            JailbirdItem jb = UsableJailbird();
            if (jb == null)
            {
                StopJailbird();
                return;
            }
            _jailbirdMode = true;
            if (_bot.Player.CurrentItem?.Serial != jb.Serial)
            {
                ReleaseCharge();
                if (Time.time >= _nextSwitch)
                {
                    _nextSwitch = Time.time + 1f;
                    _bot.Hub.inventory.ServerSelectItem(jb.Serial);
                }
                return;
            }
            _jailbirdSerial = jb.Serial;

            Vector3 aimPoint = BotController.ChestOf(target);
            _bot.LookAt(aimPoint, _bot.Profile.TurnSpeed);
            Vector3 toTarget = Navigator.Flat(aimPoint - _bot.Position).normalized;

            if (jb.IsCharging)
            {
                // O jogo empurra o jogador para frente; o bot só acompanha correndo na direção do alvo.
                ReleaseCharge();
                _bot.Navigator.MoveDirection(toTarget, true);
                return;
            }

            bool reacted = Time.time - _bot.Perception.TargetAcquiredAt >= _bot.Profile.ReactionTime;
            float angle = Vector3.Angle(_bot.Hub.PlayerCameraReference.forward, aimPoint - _bot.EyePosition);

            // Carregando a investida: parado, mirando; desiste se o alvo saiu do alcance ou um aliado entrou na frente.
            if (_chargeHeld)
            {
                _bot.Navigator.Stop();
                bool keep = dist <= ChargeMaxRange + 2f && LineOfFireClear(target, dist) && Time.time - _chargeHeldSince < 3f;
                if (!keep)
                    ReleaseCharge();
                return;
            }

            // Aproxima correndo; colado, faz um strafe curto.
            Vector3 right = Vector3.Cross(Vector3.up, toTarget);
            if (Time.time >= _strafeUntil)
            {
                _strafeUntil = Time.time + Random.Range(0.5f, 1.1f);
                _strafeSign = Random.value < 0.5f ? -1f : 1f;
            }
            Vector3 dir = dist > 1.6f ? toTarget + right * _strafeSign * 0.25f : right * _strafeSign * 0.6f;
            _bot.Navigator.MoveDirection(dir, dist > 3f);

            if (!reacted)
                return;

            if (dist <= JailbirdSwingRange && angle < 25f && Time.time >= _nextSwing && SwingClearOfAllies(target))
            {
                if (DummyInput.InvokeItemAction(_bot.Hub, jb.Serial, "Shoot->Click"))
                    _nextSwing = Time.time + 0.35f; // o item recusa sozinho se ainda estiver em cooldown
                return;
            }

            if (dist >= ChargeMinRange && dist <= ChargeMaxRange && angle < 8f && Time.time >= _nextChargeTry
                && LineOfFireClear(target, dist))
            {
                _nextChargeTry = Time.time + Random.Range(4f, 7f);
                if (Random.value < ChargeChance() && DummyInput.InvokeItemAction(_bot.Hub, jb.Serial, "Zoom->Hold"))
                {
                    _chargeHeld = true;
                    _chargeHeldSince = Time.time;
                }
            }
        }

        private float ChargeChance()
        {
            switch (_bot.Difficulty)
            {
                case BotDifficulty.Easy: return 0.25f;
                case BotDifficulty.Hard: return 0.65f;
                case BotDifficulty.Expert: return 0.8f;
                default: return 0.45f;
            }
        }

        /// <summary>O golpe acerta uma esfera à frente: não golpeia se um aliado/neutro estiver colado no alvo.</summary>
        private bool SwingClearOfAllies(ReferenceHub target)
        {
            Vector3 hitCenter = _bot.EyePosition + _bot.Hub.PlayerCameraReference.forward * 1.5f;
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub == _bot.Hub || hub == target || !hub.IsAlive() || Teams.IsEnemy(_bot.Hub, hub) && !hub.inventory.IsDisarmed())
                    continue;
                if (hub.roleManager.CurrentRole is IFpcRole fpc && Vector3.Distance(fpc.FpcModule.Position, hitCenter) < 2f)
                    return false;
            }
            return true;
        }

        private void ReleaseCharge()
        {
            if (!_chargeHeld)
                return;
            DummyInput.InvokeItemAction(_bot.Hub, _jailbirdSerial, "Zoom->Release");
            _chargeHeld = false;
        }

        /// <summary>Solta a carga e sai do modo Jailbird.</summary>
        public void StopJailbird()
        {
            ReleaseCharge();
            _jailbirdMode = false;
        }
        // ---------------------------------------------------------------- Particle Disruptor

        private const float DisruptorSingleMinRange = 6f;  // o tiro único explode no impacto: nunca perto de si
        private const float DisruptorSnipeRange = 18f;
        private bool _disruptorMode;
        private float _nextModeSwitch;

        /// <summary>Disruptor com carga no carregador.</summary>
        public FirearmItem UsableDisruptor()
        {
            if (!Plugin.Instance.Config.UseDisruptor)
                return null;
            return _bot.Player.Items.OfType<FirearmItem>()
                .FirstOrDefault(f => f.Type == ItemType.ParticleDisruptor && f.StoredAmmo > 0);
        }

        /// <summary>
        /// Cargas são poucas (5): o bot guarda para o que vale a pena, como a AWP no CS.
        /// SCPs, alvos longe (≥ 18 m) ou quando não tem outra arma de fogo com munição.
        /// </summary>
        private bool WantsDisruptor(ReferenceHub target, float dist)
        {
            if (UsableDisruptor() == null)
                return false;
            if (_disruptorMode && IsDisruptorFiring())
                return true; // não larga no meio do disparo
            if (BestFirearm() == null || target.GetTeam() == Team.SCPs)
                return true;
            return _disruptorMode ? dist >= DisruptorSnipeRange - 4f : dist >= DisruptorSnipeRange;
        }

        private bool IsDisruptorFiring()
        {
            FirearmItem cur = CurrentFirearm;
            return cur != null && cur.Type == ItemType.ParticleDisruptor
                   && cur.Base.TryGetModule(out DisruptorActionModule action) && action.IsFiring;
        }

        /// <summary>
        /// Disruptor pelo input emulado (é uma arma de fogo do jogo): "Shoot->Click" começa o disparo e o próprio item
        /// solta o tiro no tempo da animação; "WeaponAlt->Click" alterna tiro único/rajada.
        /// Tiro único (perfura e explode) a partir de 6 m; rajada mais perto. Mira mais caprichada que nas outras armas
        /// e checa aliados também atrás do alvo, porque o tiro único atravessa jogadores.
        /// </summary>
        private void EngageDisruptor(ReferenceHub target, float dist)
        {
            FirearmItem dis = UsableDisruptor();
            if (dis == null)
            {
                _disruptorMode = false;
                return;
            }
            _disruptorMode = true;
            if (_bot.Player.CurrentItem?.Serial != dis.Serial)
            {
                if (Time.time >= _nextSwitch)
                {
                    _nextSwitch = Time.time + 1f;
                    _bot.Hub.inventory.ServerSelectItem(dis.Serial);
                }
                return;
            }

            DifficultyProfile p = _bot.Profile;
            Vector3 eye = _bot.EyePosition;
            Vector3 chest = BotController.ChestOf(target);
            float tracking = Time.time - _bot.Perception.TargetAcquiredAt;
            if (_errorFor != target || Time.time >= _nextErrorRoll)
            {
                _errorFor = target;
                _nextErrorRoll = Time.time + 0.5f;
                float factor = Mathf.Lerp(0.6f, 0.15f, Mathf.Clamp01(tracking / 2f));
                _errorOffset = Random.insideUnitSphere * Mathf.Tan(p.AimError * factor * Mathf.Deg2Rad) * dist;
            }
            _bot.LookAt(chest + _errorOffset, p.TurnSpeed);

            bool firing = IsDisruptorFiring();
            if (firing)
            {
                _bot.Navigator.Stop(); // parado enquanto o tiro carrega
                return;
            }
            Movement(target, dist);

            if (!dis.Base.TryGetModule(out DisruptorModeSelector selector))
                return;
            bool wantSingle = dist >= DisruptorSingleMinRange;
            if (selector.SingleShotSelected != wantSingle)
            {
                if (Time.time >= _nextModeSwitch)
                {
                    _nextModeSwitch = Time.time + 1f;
                    DummyInput.InvokeItemAction(_bot.Hub, dis.Serial, "WeaponAlt->Click");
                }
                return;
            }

            if (tracking < p.ReactionTime + 0.2f || Time.time < _nextShot)
                return;

            float angle = Vector3.Angle(_bot.Hub.PlayerCameraReference.forward, chest - eye);
            float allowed = Mathf.Max(2f, Mathf.Atan2(0.4f, dist) * Mathf.Rad2Deg);
            if (angle > allowed || !LineOfFireClear(target, dist) || (wantSingle && !PenetrationClear(target, dist)))
                return;

            if (DummyInput.InvokeItemAction(_bot.Hub, dis.Serial, "Shoot->Click"))
                _nextShot = Time.time + 1.2f;
        }

        /// <summary>O tiro único atravessa jogadores: nenhum aliado/neutro/prisioneiro perto da linha até 25 m depois do alvo.</summary>
        private bool PenetrationClear(ReferenceHub target, float dist)
        {
            Transform cam = _bot.Hub.PlayerCameraReference;
            Vector3 origin = cam.position;
            Vector3 dir = cam.forward;
            float maxLen = dist + 25f;
            if (Physics.Raycast(origin, dir, out RaycastHit wall, maxLen, FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore))
                maxLen = Mathf.Min(maxLen, wall.distance + 1f);
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub == _bot.Hub || hub == target || !hub.IsAlive() || !(hub.roleManager.CurrentRole is IFpcRole fpc))
                    continue;
                if (Teams.IsEnemy(_bot.Hub, hub) && !hub.inventory.IsDisarmed())
                    continue;
                Vector3 rel = fpc.FpcModule.Position - origin;
                float along = Vector3.Dot(rel, dir);
                if (along < 0f || along > maxLen)
                    continue;
                if ((rel - dir * along).magnitude < 1.5f)
                    return false;
            }
            return true;
        }

        public void StopDisruptor() => _disruptorMode = false;
        private Vector3 AimPoint(ReferenceHub target)
        {
            return _aimHead ? target.PlayerCameraReference.position : BotController.ChestOf(target);
        }

        /// <summary>Raycast na mesma máscara do hitreg das armas: segura o tiro se um aliado ou parede estiver antes do alvo.</summary>
        private bool LineOfFireClear(ReferenceHub target, float dist)
        {
            Transform cam = _bot.Hub.PlayerCameraReference;
            RaycastHit[] hits = Physics.RaycastAll(cam.position, cam.forward, dist + 1f, HitscanHitregModuleBase.HitregMask, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (RaycastHit hit in hits)
            {
                HitboxIdentity hitbox = hit.collider.GetComponent<HitboxIdentity>();
                if (hitbox == null)
                    return hit.distance >= dist - 1f; // parede/porta antes do alvo
                ReferenceHub owner = hitbox.TargetHub;
                if (owner == _bot.Hub)
                    continue;
                if (owner == target || Teams.IsEnemy(_bot.Hub, owner))
                    return true;
                return false; // aliado (ou neutro) na frente
            }
            return true;
        }
    }
}
