using System.Collections.Generic;
using System.Linq;
using InventorySystem;
using InventorySystem.Items.Pickups;
using InventorySystem.Searching;
using LabApi.Features.Wrappers;
using PlayerRoles;
using UnityEngine;

namespace ScpBots.Ai
{
    /// <summary>
    /// Pega itens do chão pelo fluxo nativo de busca do jogo (ISearchCompletor), o mesmo que um jogador usa:
    /// respeita tempo de busca, limite de inventário/categoria, itens travados e os eventos do LabAPI
    /// (PlayerSearchingPickup / PickingUpItem), então outros plugins podem cancelar.
    /// </summary>
    public sealed class Looting
    {
        private const float PickupRange = 1.6f;
        private const float NeedCardRadius = 45f;

        private readonly BotController _bot;
        private readonly Dictionary<ushort, float> _ignored = new Dictionary<ushort, float>();
        private float _nextScan;
        private ISearchCompletor _completor;
        private float _searchEnd;
        private float _giveUpAt;

        public Pickup Target { get; private set; }

        public Looting(BotController bot) => _bot = bot;

        public bool IsSearching => _completor != null;

        public void Reset()
        {
            Target = null;
            _completor = null;
        }

        /// <summary>Procura o item mais útil por perto. Retorna true se há um alvo.</summary>
        public bool FindTarget()
        {
            if (!Plugin.Instance.Config.AllowLooting || _bot.Navigator.UsingElevator)
                return false;
            if (Target != null && IsValid(Target) && Time.time <= _giveUpAt)
                return true;
            Target = null;

            if (Time.time < _nextScan)
                return false;
            _nextScan = Time.time + 0.6f;

            Vector3 eye = _bot.EyePosition;
            Vector3 pos = _bot.Position;
            float radius = Plugin.Instance.Config.LootRadius;
            bool needCard = _bot.Navigator.NeedsKeycard;
            Pickup best = null;
            float bestScore = 0f;

            foreach (Pickup pickup in Pickup.List)
            {
                if (!IsValid(pickup))
                    continue;
                Vector3 pp = pickup.Position;
                float dist = Vector3.Distance(pos, pp);
                // Precisando de cartão (porta que nenhum cartão abre): busca cartões bem mais longe e sem precisar ver,
                // o Navigator monta o caminho por salas até lá.
                bool wantedCard = needCard && KeycardRank(pickup.Type) > 0;
                if (dist > (wantedCard ? NeedCardRadius : radius) || Mathf.Abs(pp.y - pos.y) > (wantedCard ? 6f : 2.5f))
                    continue;
                float score = Score(pickup);
                if (score <= 0f)
                    continue;
                score -= dist * 1.5f;
                if (score <= bestScore)
                    continue;
                if (!wantedCard && !Perception.HasLineOfSight(eye, pp + Vector3.up * 0.15f))
                    continue;
                best = pickup;
                bestScore = score;
            }

            if (best != null)
            {
                Target = best;
                _giveUpAt = Time.time + (KeycardRank(best.Type) > 0 && needCard ? 40f : 15f);
                // O caminho até o item é montado no Tick, só se o bot escolher o estado Loot.
            }
            return best != null;
        }

        /// <summary>Anda até o item e faz a busca. Retorna false quando terminou ou desistiu.</summary>
        public bool Tick()
        {
            if (Target == null || !IsValid(Target) || Time.time > _giveUpAt)
            {
                Abort();
                return false;
            }

            Vector3 itemPos = Target.Position;
            float dist = Navigator.Flat(itemPos - _bot.Position).magnitude;
            if (dist > PickupRange && _completor == null)
            {
                if (dist < 3f)
                {
                    _bot.Navigator.MoveTowards(itemPos, false);
                }
                else
                {
                    if (!_bot.Navigator.HasPath || Navigator.Flat(_bot.Navigator.Destination - itemPos).magnitude > 0.5f)
                        _bot.Navigator.SetDestination(itemPos);
                    if (!_bot.Navigator.Tick(false) && _bot.Navigator.Failed)
                    {
                        Ignore(Target.Serial, 30f);
                        Abort();
                        return false;
                    }
                }
                _bot.LookAt(itemPos, _bot.Profile.TurnSpeed * 0.6f);
                return true;
            }

            _bot.Navigator.Stop();
            _bot.LookAt(itemPos, _bot.Profile.TurnSpeed);

            ItemPickupBase pickupBase = Target.Base;
            if (_completor == null && KeycardRank(Target.Type) > 0 && _bot.Player.IsInventoryFull)
                DropWorstCard();
            if (_completor == null)
            {
                SearchCoordinator sc = _bot.Hub.searchCoordinator;
                _completor = pickupBase.GetSearchCompletor(sc, sc.ServerMaxRayDistanceSqr);
                if (_completor == null || !_completor.ValidateStart())
                {
                    Ignore(Target.Serial, 60f);
                    Abort();
                    return false;
                }
                _searchEnd = Time.time + pickupBase.SearchTimeForPlayer(_bot.Hub);
                return true;
            }

            if (Time.time < _searchEnd)
                return true;

            ushort serial = Target.Serial;
            if (_completor.ValidateUpdate())
                _completor.Complete();
            Ignore(serial, 60f);
            Abort();
            _bot.Combat.EnsureWeaponEquipped();
            return false;
        }

        public void Abort()
        {
            if (Target != null)
                _bot.Navigator.Clear();
            Target = null;
            _completor = null;
        }

        /// <summary>Inventário cheio e um cartão melhor no chão: larga o pior cartão para caber o novo.</summary>
        private void DropWorstCard()
        {
            Item worst = _bot.Player.Items.Where(i => KeycardRank(i.Type) > 0).OrderBy(i => KeycardRank(i.Type)).FirstOrDefault();
            if (worst == null)
                return;
            Ignore(worst.Serial, 120f); // não pegar de volta o cartão largado
            _bot.Hub.inventory.ServerDropItem(worst.Serial);
        }

        private void Ignore(ushort serial, float seconds) => _ignored[serial] = Time.time + seconds;

        private bool IsValid(Pickup pickup)
        {
            if (pickup == null || pickup.IsDestroyed || pickup.Base == null)
                return false;
            PickupSyncInfo info = pickup.Base.Info;
            if (info.Locked || (info.InUse && pickup != Target))
                return false;
            if (_ignored.TryGetValue(pickup.Serial, out float until) && Time.time < until)
                return false;
            return true;
        }

        private float Score(Pickup pickup)
        {
            Player player = _bot.Player;
            ItemType type = pickup.Type;
            bool full = player.IsInventoryFull;

            int gunTier = Combat.Tier(type);
            if (gunTier > 0)
                return !full && gunTier > _bot.Combat.BestTierOwned() ? 100f + gunTier * 5f : 0f;

            switch (type)
            {
                case ItemType.MicroHID:
                    // Arma de curta distância muito forte: vale mais que qualquer arma comum, se ainda não tiver um.
                    if (full || !Plugin.Instance.Config.UseMicroHid || player.Items.Any(i => i.Type == ItemType.MicroHID))
                        return 0f;
                    return pickup is MicroHIDPickup mp && mp.Energy <= 0.02f ? 0f : 150f;

                case ItemType.ParticleDisruptor:
                    // Poucas cargas, mas mata quase tudo: vale pegar se ainda tiver carga; um por bot.
                    if (full || !Plugin.Instance.Config.UseDisruptor || player.Items.Any(i => i.Type == ItemType.ParticleDisruptor))
                        return 0f;
                    return 140f;

                case ItemType.Jailbird:
                    // Arma corpo a corpo forte: ótima para quem está sem arma de fogo; um por bot.
                    if (full || !Plugin.Instance.Config.UseJailbird || player.Items.Any(i => i.Type == ItemType.Jailbird))
                        return 0f;
                    if (pickup is JailbirdPickup jp && jp.WearState == InventorySystem.Items.Jailbird.JailbirdWearState.Broken)
                        return 0f;
                    return _bot.Combat.BestFirearm() == null ? 130f : 60f;

                case ItemType.ArmorLight:
                case ItemType.ArmorCombat:
                case ItemType.ArmorHeavy:
                {
                    // No jogo, armadura no inventário já está vestida. Pegar outra troca: a atual cai no chão,
                    // por isso dá para trocar mesmo com o inventário cheio.
                    if (!Plugin.Instance.Config.UseArmor)
                        return 0f;
                    int current = player.Items.Max(i => (int?)ArmorRank(i.Type)).GetValueOrDefault();
                    if (full && current == 0)
                        return 0f;
                    int rank = ArmorRank(type);
                    // Class-D e Cientista pagam penalidade maior de velocidade/estamina com armadura
                    // (CivilianClassDownsidesMultiplier): quem vai fugir fica no máximo com a de combate.
                    RoleTypeId role = _bot.Hub.GetRoleId();
                    if ((role == RoleTypeId.ClassD || role == RoleTypeId.Scientist) && rank > ArmorRank(ItemType.ArmorCombat))
                        return 0f;
                    return rank > current ? (current == 0 ? 90f : 60f) + rank * 5f : 0f;
                }

                case ItemType.SCP500:
                case ItemType.Medkit:
                case ItemType.Painkillers:
                case ItemType.Adrenaline:
                    return !full && player.Items.Count(i => BotController.IsMedical(i.Type)) < 3 ? (type == ItemType.SCP500 ? 55f : 45f) : 0f;

                case ItemType.SCP330:
                    // Doce/saco no chão: só se o doce à mostra for seguro (nunca Rosa, Preto ou assombrados).
                    if (!Plugin.Instance.Config.UseScp330 || !InventorySystem.Items.Usables.Scp330.Scp330Bag.CanAddCandy(_bot.Hub))
                        return 0f;
                    return pickup.Base is InventorySystem.Items.Usables.Scp330.Scp330Pickup cp && Candy.IsSafe(cp.ExposedCandy) ? 20f : 0f;

                case ItemType.SCP1576:
                    if (full || !Plugin.Instance.Config.UseScp1576 || player.Items.Any(i => i.Type == ItemType.SCP1576))
                        return 0f;
                    return 12f; // pouco útil para o bot: só pega se estiver perto e sem coisa melhor

                case ItemType.SCP244a:
                case ItemType.SCP244b:
                    // Vaso já ativo (névoa saindo) fica no chão: pegar de volta desligaria a armadilha de alguém.
                    if (pickup.Base is InventorySystem.Items.Usables.Scp244.Scp244DeployablePickup vase
                        && vase.State != InventorySystem.Items.Usables.Scp244.Scp244State.Idle)
                        return 0f;
                    if (full || !Plugin.Instance.Config.UseScp244
                        || player.Items.Any(i => i.Type == ItemType.SCP244a || i.Type == ItemType.SCP244b))
                        return 0f;
                    return 25f;

                case ItemType.SCP2176:
                    if (full || !Plugin.Instance.Config.UseScp2176 || player.Items.Any(i => i.Type == ItemType.SCP2176))
                        return 0f;
                    return 25f;

                case ItemType.SCP1853:
                    if (full || !Plugin.Instance.Config.UseScp1853 || player.Items.Any(i => i.Type == ItemType.SCP1853)
                        || player.HasEffect<CustomPlayerEffects.Scp1853>())
                        return 0f;
                    return 35f;

                case ItemType.SCP268:
                    if (full || !Plugin.Instance.Config.UseScp268 || player.Items.Any(i => i.Type == ItemType.SCP268))
                        return 0f;
                    return 35f;

                case ItemType.SCP207:
                case ItemType.AntiSCP207:
                    if (full || !Plugin.Instance.Config.UseScp207 || player.Items.Any(i => i.Type == type))
                        return 0f;
                    return type == ItemType.AntiSCP207 ? 40f : 30f;

                case ItemType.SCP018:
                    if (full || !Plugin.Instance.Config.UseScp018 || player.Items.Any(i => i.Type == ItemType.SCP018))
                        return 0f;
                    return 30f;

                case ItemType.GrenadeHE:
                case ItemType.GrenadeFlash:
                    if (full || !Plugin.Instance.Config.ThrowGrenades)
                        return 0f;
                    return player.Items.Count(i => i.Type == ItemType.GrenadeHE || i.Type == ItemType.GrenadeFlash) < 2
                        ? (type == ItemType.GrenadeHE ? 35f : 25f)
                        : 0f;

                case ItemType.Ammo12gauge:
                case ItemType.Ammo556x45:
                case ItemType.Ammo44cal:
                case ItemType.Ammo762x39:
                case ItemType.Ammo9x19:
                    foreach (FirearmItem fa in player.Items.OfType<FirearmItem>())
                    {
                        if (!Combat.Regenerates(fa) && fa.AmmoType == type && player.GetAmmo(type) < Mathf.Max(30, fa.MaxAmmo * 3))
                            return 50f;
                    }
                    return 0f;
            }

            int card = KeycardRank(type);
            if (card > 0)
            {
                int owned = player.Items.Max(i => (int?)KeycardRank(i.Type)).GetValueOrDefault();
                if (card <= owned)
                    return 0f;
                // Inventário cheio: só vale se já tem um cartão pior para largar no lugar (troca na hora da busca).
                if (full && owned == 0)
                    return 0f;
                return (_bot.Navigator.NeedsKeycard ? 95f : 40f) + card;
            }

            return 0f;
        }

        private static int ArmorRank(ItemType t)
        {
            switch (t)
            {
                case ItemType.ArmorLight: return 1;
                case ItemType.ArmorCombat: return 2;
                case ItemType.ArmorHeavy: return 3;
                default: return 0;
            }
        }

        public static int KeycardRank(ItemType t)
        {
            switch (t)
            {
                case ItemType.KeycardJanitor: return 1;
                case ItemType.KeycardScientist: return 2;
                case ItemType.KeycardResearchCoordinator:
                case ItemType.KeycardZoneManager:
                case ItemType.KeycardGuard: return 3;
                case ItemType.KeycardMTFPrivate: return 4;
                case ItemType.KeycardContainmentEngineer:
                case ItemType.KeycardMTFOperative: return 5;
                case ItemType.KeycardMTFCaptain:
                case ItemType.KeycardFacilityManager:
                case ItemType.KeycardChaosInsurgency: return 6;
                case ItemType.KeycardO5: return 7;
                default: return 0;
            }
        }
    }
}
