using System.Linq;
using CustomPlayerEffects;
using InventorySystem.Items.Usables.Scp330;
using LabApi.Features.Wrappers;
using PlayerRoles;
using UnityEngine;

namespace ScpBots.Ai
{
    /// <summary>
    /// Uso rápido de Adrenalina e SCP-500 no meio da ação (combate e fuga), sem parar de se mexer.
    /// A cura "parada" (Medkit/Analgésicos, fora de combate) continua no estado Heal do BotController.
    /// - SCP-500: cura 100 de vida na hora + regeneração e remove efeitos ruins. Usado em combate com vida baixa,
    ///   e a qualquer momento contra efeitos graves (parada cardíaca, veneno, hemorragia...).
    /// - Adrenalina: +40 de vida artificial, estamina cheia e Invigorated (8 s). Usada em combate com vida baixa
    ///   (quando não há SCP-500) e na fuga, para correr mais.
    /// O uso é o do próprio jogo: equipar e UsableItem.IsUsing = true (respeita cooldowns e eventos UsingItem).
    /// </summary>
    public sealed class Consumables
    {
        private const float CombatLowHpFraction = 0.35f;

        private readonly BotController _bot;
        private ushort _serial;
        private bool _started;
        private float _startAt;
        private float _endAt;
        private float _nextTry;
        private bool _hat;
        private bool _hatWorn;
        private float _nextHatTry;
        private bool _gramophone;
        private float _nextGramophoneTry;
        private CandyKindID _candyKind;
        private int _candyCountBefore;

        public Consumables(BotController bot) => _bot = bot;

        public bool Busy => _serial != 0;

        /// <summary>
        /// SCP-244 na fuga: o vaso é "usado" e o jogo o solta ativo no chão, aos pés do bot. A névoa cresce, bloqueia a visão
        /// e dá hipotermia a quem fica dentro. O bot larga com o perseguidor a 6–25 m (que terá de atravessar a névoa)
        /// e continua correndo. Nunca com aliado, neutro ou prisioneiro a menos de 15 m.
        /// </summary>
        public bool ConsiderFog()
        {
            if (!CanStart() || !Plugin.Instance.Config.UseScp244 || _bot.Navigator.UsingElevator)
                return false;
            Perception per = _bot.Perception;
            if (!per.HasMemory || per.TimeSinceSeen > 3f)
                return false;
            float dist = Vector3.Distance(per.LastSeenPosition, _bot.Position);
            if (dist < 6f || dist > 25f)
                return false;
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub == _bot.Hub || !hub.IsAlive() || !(hub.roleManager.CurrentRole is PlayerRoles.FirstPersonControl.IFpcRole fpc))
                    continue;
                bool protect = Core.Teams.IsAlly(_bot.Hub, hub) || hub.GetTeam() == Team.OtherAlive
                               || InventorySystem.Disarming.DisarmedPlayers.IsDisarmed(hub.inventory);
                if (protect && Vector3.Distance(fpc.FpcModule.Position, _bot.Position) < 15f)
                    return false;
            }
            return TryStart(ItemType.SCP244a) || TryStart(ItemType.SCP244b);
        }

        /// <summary>Com o SCP-268 na mão (vestindo ou invisível).</summary>
        public bool BusyWithHat => Busy && _hat;

        /// <summary>Tocando o SCP-1576: é só para momentos calmos, qualquer mudança de estado interrompe.</summary>
        public bool BusyWithGramophone => Busy && _gramophone;

        /// <summary>
        /// SCP-1576 (gramofone): por ~30 s, quem está por perto ouve os espectadores. O bot não tem voz, então toca
        /// para os jogadores reais: só quando há um humano real não inimigo a até 10 m e nenhum inimigo foi visto há 15 s.
        /// </summary>
        public bool ConsiderGramophone()
        {
            if (!CanStart() || !Plugin.Instance.Config.UseScp1576 || Time.time < _nextGramophoneTry)
                return false;
            Perception per = _bot.Perception;
            if (per.HasMemory && per.TimeSinceSeen < 15f)
                return false;
            bool listener = false;
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub == _bot.Hub || hub.IsDummy || !hub.IsAlive() || !hub.IsHuman() || Core.Teams.IsEnemy(_bot.Hub, hub)
                    || !(hub.roleManager.CurrentRole is PlayerRoles.FirstPersonControl.IFpcRole fpc))
                    continue;
                if (Vector3.Distance(fpc.FpcModule.Position, _bot.Position) <= 10f)
                {
                    listener = true;
                    break;
                }
            }
            return listener && TryStart(ItemType.SCP1576);
        }

        /// <summary>
        /// SCP-268 na fuga: some da vista de quem persegue por até 15 s. Só com ameaça vista há pouco
        /// (a menos de 25 m) e fora do cooldown do chapéu.
        /// </summary>
        public bool ConsiderStealth()
        {
            if (!CanStart() || Time.time < _nextHatTry || !Plugin.Instance.Config.UseScp268)
                return false;
            Perception per = _bot.Perception;
            if (!per.HasMemory || per.TimeSinceSeen > 3f || Vector3.Distance(per.LastSeenPosition, _bot.Position) > 25f)
                return false;
            return TryStart(ItemType.SCP268);
        }

        /// <summary>Efeitos que o SCP-500 remove e que valem gastar um.</summary>
        public static bool HasSeriousEffect(Player p)
        {
            return p.HasEffect<CardiacArrest>() || p.HasEffect<Poisoned>() || p.HasEffect<Hemorrhage>()
                   || p.HasEffect<Bleeding>() || p.HasEffect<Burned>() || p.HasEffect<Corroding>() || p.HasEffect<Asphyxiated>();
        }

        /// <summary>Em combate: vida baixa → SCP-500, senão Adrenalina (se ainda não tem vida artificial). Efeito grave → SCP-500.</summary>
        public bool ConsiderCombat()
        {
            if (!CanStart())
                return false;
            Player p = _bot.Player;
            bool low = p.Health < p.MaxHealth * CombatLowHpFraction;
            if ((low || p.HasEffect<CardiacArrest>() || p.HasEffect<Poisoned>()) && TryStart(ItemType.SCP500))
                return true;
            // Anti-207: cura andando e salva de um golpe fatal. Nunca junto com o SCP-207 (o jogo explode o jogador).
            if (low && CanDrinkAnti207() && TryStart(ItemType.AntiSCP207))
                return true;
            if (low && p.ArtificialHealth < 10f && TryStart(ItemType.Adrenaline))
                return true;
            // SCP-330: Roxo (menos dano + regeneração), Vermelho (cura rápida), Arco-íris, Azul (vida artificial).
            return low && TryStartCandy(CandyKindID.Purple, CandyKindID.Red, CandyKindID.Rainbow, CandyKindID.Blue);
        }

        /// <summary>Fugindo: Adrenalina para correr mais, se estiver ferido ou fugindo de SCP.</summary>
        public bool ConsiderFlee()
        {
            if (!CanStart())
                return false;
            Player p = _bot.Player;
            ReferenceHub threat = _bot.Perception.Target;
            bool fromScp = threat != null && threat.GetTeam() == Team.SCPs;
            if ((fromScp || p.Health < p.MaxHealth * 0.7f) && !p.HasEffect<Invigorated>() && TryStart(ItemType.Adrenaline))
                return true;
            if (p.Health < p.MaxHealth * CombatLowHpFraction && TryStart(ItemType.SCP500))
                return true;
            if (p.Health < p.MaxHealth * CombatLowHpFraction && CanDrinkAnti207() && TryStart(ItemType.AntiSCP207))
                return true;
            if (fromScp && CanDrink207() && TryStart(ItemType.SCP207))
                return true;
            // SCP-330: Amarelo dá velocidade e estamina; com vida baixa, Vermelho/Arco-íris.
            if ((fromScp || p.Health < p.MaxHealth * 0.7f) && !p.HasEffect<Invigorated>() && TryStartCandy(CandyKindID.Yellow))
                return true;
            return p.Health < p.MaxHealth * CombatLowHpFraction && TryStartCandy(CandyKindID.Red, CandyKindID.Rainbow);
        }

        /// <summary>Trajetos longos (fuga pelos portões, evacuar a LCZ): SCP-207 para correr mais rápido e sem cansar.</summary>
        public bool ConsiderTravel()
        {
            return CanStart() && CanDrink207() && TryStart(ItemType.SCP207);
        }

        /// <summary>
        /// SCP-207: +30 de vida, velocidade e estamina infinita, mas tira vida enquanto se mexe (mais correndo e mais por dose).
        /// O bot só toma uma dose (não acumula), com vida acima da metade, e nunca com o Anti-207 ativo.
        /// </summary>
        private bool CanDrink207()
        {
            Player p = _bot.Player;
            return Plugin.Instance.Config.UseScp207 && !p.HasEffect<CustomPlayerEffects.Scp1853>()
                   && !p.HasEffect<CustomPlayerEffects.Scp207>() && !p.HasEffect<AntiScp207>()
                   && p.Health >= p.MaxHealth * 0.5f;
        }

        private bool CanDrinkAnti207()
        {
            Player p = _bot.Player;
            return Plugin.Instance.Config.UseScp207 && !p.HasEffect<CustomPlayerEffects.Scp1853>()
                   && !p.HasEffect<CustomPlayerEffects.Scp207>() && !p.HasEffect<AntiScp207>();
        }

        /// <summary>
        /// SCP-1853, tomado com calma (patrulhando): efeito permanente que melhora mira, recuo, recarga, sacar arma,
        /// busca de itens e uso de itens, mais forte quanto maior o perigo (SCP perto, inimigo armado, levando dano...).
        /// Misturar com SCP-207 ou Anti-207 envenena o jogador, então nunca junto deles (nos dois sentidos).
        /// </summary>
        public bool ConsiderIdle()
        {
            if (!CanStart())
                return false;
            Player p = _bot.Player;
            if (Plugin.Instance.Config.UseScp1853 && !p.HasEffect<CustomPlayerEffects.Scp1853>()
                && !p.HasEffect<CustomPlayerEffects.Scp207>() && !p.HasEffect<AntiScp207>() && TryStart(ItemType.SCP1853))
                return true;
            // SCP-330 com calma: Azul (+30 de vida artificial que não some) quando não tem nenhuma;
            // ferido, Verde (regeneração longa), Vermelho ou Arco-íris.
            if (p.ArtificialHealth < 5f && TryStartCandy(CandyKindID.Blue))
                return true;
            return p.Health < p.MaxHealth * 0.8f && TryStartCandy(CandyKindID.Green, CandyKindID.Red, CandyKindID.Rainbow);
        }

        /// <summary>Saca o saco de doces; o doce é escolhido e comido no Tick (ServerSelectCandy, o mesmo caminho do jogador).</summary>
        private bool TryStartCandy(params CandyKindID[] preference)
        {
            if (!Plugin.Instance.Config.UseScp330 || !Candy.TryFindCandy(_bot.Hub, preference, out CandyKindID kind)
                || !Scp330Bag.TryGetBag(_bot.Hub, out Scp330Bag bag))
                return false;
            _bot.Combat.StopMicro();
            _bot.Combat.StopJailbird();
            _serial = bag.ItemSerial;
            _candyKind = kind;
            _started = false;
            _startAt = Time.time + 0.5f;
            _nextTry = Time.time + 3f;
            _bot.Hub.inventory.ServerSelectItem(bag.ItemSerial);
            return true;
        }

        private void TickCandy()
        {
            if (!Scp330Bag.TryGetBag(_bot.Hub, out Scp330Bag bag))
            {
                Finish(); // comeu o último doce: o saco some
                return;
            }
            if (!_started)
            {
                if (Time.time < _startAt)
                    return;
                if (_bot.Hub.inventory.CurItem.SerialNumber != bag.ItemSerial)
                    _bot.Hub.inventory.ServerSelectItem(bag.ItemSerial);
                int index = bag.Candies.IndexOf(_candyKind);
                if (index < 0)
                {
                    Finish();
                    return;
                }
                _candyCountBefore = bag.Candies.Count;
                bag.ServerSelectCandy(index);
                _started = true;
                _endAt = Time.time + 4f;
                return;
            }
            if (bag.Candies.Count < _candyCountBefore)
            {
                Finish(); // comido
                return;
            }
            if (Time.time > _endAt)
            {
                _nextTry = Time.time + 10f;
                Finish();
            }
        }

        public void Tick()
        {
            if (!Busy)
                return;
            if (_candyKind != CandyKindID.None)
            {
                TickCandy();
                return;
            }
            UsableItem usable = _bot.Player.Items.FirstOrDefault(i => i.Serial == _serial) as UsableItem;
            if (usable == null)
            {
                Finish(); // consumido
                return;
            }
            if (!_started)
            {
                if (Time.time < _startAt)
                    return;
                if (_bot.Player.CurrentItem?.Serial != _serial)
                    _bot.Hub.inventory.ServerSelectItem(_serial);
                usable.IsUsing = true;
                _started = true;
                _endAt = Time.time + Mathf.Max(1f, usable.UseDuration) + 1.5f;
                return;
            }
            if (_gramophone)
            {
                // SCP-1576 também não é consumido: tocando (efeito Scp1576, ~30 s), fica na mão até a transmissão acabar.
                bool playing = _bot.Player.HasEffect<CustomPlayerEffects.Scp1576>();
                if (playing)
                    _hatWorn = true;
                if (_hatWorn && !playing)
                {
                    _nextGramophoneTry = Time.time + 125f; // cooldown do item: 120 s
                    Finish();
                    return;
                }
                if (!_hatWorn && Time.time > _endAt)
                {
                    _nextGramophoneTry = Time.time + 30f;
                    Finish();
                }
                return;
            }
            if (_hat)
            {
                // SCP-268 não é consumido: depois de vestir, fica na mão enquanto durar a invisibilidade (até 15 s).
                // Guardar o chapéu, atirar ou interagir com algo acaba com ela.
                bool invisible = _bot.Player.HasEffect<Invisible>();
                if (invisible)
                    _hatWorn = true;
                if (_hatWorn && !invisible)
                {
                    _nextHatTry = Time.time + 125f; // cooldown pessoal do item: 120 s
                    Finish();
                    return;
                }
                if (!_hatWorn && Time.time > _endAt)
                {
                    _nextHatTry = Time.time + 30f; // em cooldown ou bloqueado
                    Finish();
                }
                return;
            }
            if (Time.time > _endAt)
            {
                _nextTry = Time.time + 10f; // cooldown do jogo ou uso bloqueado: tenta de novo depois
                Finish();
            }
        }

        public void Cancel()
        {
            if (!Busy)
                return;
            if (_started && _bot.Player.Items.FirstOrDefault(i => i.Serial == _serial) is UsableItem usable && usable.IsUsing)
                usable.IsUsing = false;
            Finish();
        }

        private bool CanStart()
        {
            return !Busy && Time.time >= _nextTry && !_bot.Grenades.Busy;
        }

        private bool TryStart(ItemType type)
        {
            Item item = _bot.Player.Items.FirstOrDefault(i => i.Type == type && i is UsableItem);
            if (item == null)
                return false;
            bool cola = type == ItemType.SCP207 || type == ItemType.AntiSCP207;
            bool hat = type == ItemType.SCP268;
            bool fog = type == ItemType.SCP244a || type == ItemType.SCP244b;
            if (fog && !Plugin.Instance.Config.UseScp244)
                return false;
            bool scp1853 = type == ItemType.SCP1853;
            if (hat ? !Plugin.Instance.Config.UseScp268 : cola ? !Plugin.Instance.Config.UseScp207
                : scp1853 ? !Plugin.Instance.Config.UseScp1853 : fog || type == ItemType.SCP1576 ? false : !Plugin.Instance.Config.UseQuickMedical)
                return false;
            _hat = hat;
            _gramophone = type == ItemType.SCP1576;
            if (_gramophone && !Plugin.Instance.Config.UseScp1576)
            {
                _gramophone = false;
                return false;
            }
            _hatWorn = false;
            _bot.Combat.StopMicro();
            _bot.Combat.StopJailbird();
            _serial = item.Serial;
            _started = false;
            _startAt = Time.time + 0.5f; // tempo de sacar
            _nextTry = Time.time + 3f;
            _bot.Hub.inventory.ServerSelectItem(item.Serial);
            return true;
        }

        private void Finish()
        {
            _serial = 0;
            _candyKind = CandyKindID.None;
            _hat = false;
            _gramophone = false;
            _hatWorn = false;
            _started = false;
            _bot.Combat.ForceWeaponSwitchSoon();
        }
    }
}
