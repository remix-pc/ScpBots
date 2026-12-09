using System.Collections.Generic;
using InventorySystem.Disarming;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using LabApi.Features.Wrappers;
using PlayerRoles;
using ScpBots.Core;
using UnityEngine;
using Utils.Networking;

namespace ScpBots.Ai
{
    /// <summary>
    /// Algemar inimigos humanos que não estão com arma na mão, como um jogador:
    /// chega perto com a arma equipada, segura ~1,5 s ao lado do alvo e algema.
    /// O algemar replica o DisarmingHandlers.ServerProcessDisarmMessage do jogo: mesmas checagens
    /// (distância, item na mão do alvo, CanStartDisarming), eventos Cuffing/Cuffed do LabAPI e sincronização da lista.
    /// </summary>
    public sealed class Detaining
    {
        private const float CuffRange = 2.2f;      // o jogo aceita até sqrt(20) ≈ 4,4 m
        private const float CuffHoldTime = 1.5f;
        private const float GiveUpDistance = 15f;

        private readonly BotController _bot;
        private readonly Dictionary<ReferenceHub, float> _gaveUp = new Dictionary<ReferenceHub, float>();
        private ReferenceHub _target;
        private float _holdStart;
        private float _farSince;

        public Detaining(BotController bot) => _bot = bot;

        public void Reset()
        {
            _target = null;
            _holdStart = 0f;
            _farSince = 0f;
        }

        /// <summary>Humano inimigo, ainda solto, sem item perigoso na mão, e que o jogo deixa algemar.</summary>
        public bool CanDetain(ReferenceHub target)
        {
            if (target == null || !Plugin.Instance.Config.CuffUnarmedEnemies)
                return false;
            if (_gaveUp.TryGetValue(target, out float until) && Time.time < until)
                return false;
            if (!Teams.IsEnemy(_bot.Hub, target) || target.GetTeam() == Team.SCPs || !target.IsHuman())
                return false;
            if (target.inventory.IsDisarmed())
                return false;
            ItemBase held = target.inventory.CurInstance;
            if (held != null && (held.TierFlags != ItemTierFlags.Common || !held.AllowHolster))
                return false;
            return _bot.Hub.ValidateDisarmament(target);
        }

        /// <summary>Retorna false quando desistiu (alvo fugiu ou o jogo recusou): aí o bot passa a atirar.</summary>
        public bool Tick(ReferenceHub target)
        {
            if (target != _target)
            {
                Reset();
                _target = target;
            }

            _bot.Combat.EnsureWeaponEquipped();
            _bot.LookAt(BotController.ChestOf(target), _bot.Profile.TurnSpeed);

            float dist = Navigator.Flat(BotController.ChestOf(target) - _bot.Position).magnitude;
            if (dist > CuffRange)
            {
                _holdStart = 0f;
                if (dist > GiveUpDistance)
                {
                    if (_farSince == 0f)
                        _farSince = Time.time;
                    else if (Time.time - _farSince > 3f)
                        return GiveUp(target);
                }
                else
                {
                    _farSince = 0f;
                }
                _bot.Navigator.MoveTowards(BotController.ChestOf(target), dist > 6f);
                return true;
            }

            _bot.Navigator.Stop();
            _farSince = 0f;
            if (_holdStart == 0f)
                _holdStart = Time.time;
            if (Time.time - _holdStart < CuffHoldTime)
                return true;

            if (!TryCuff(target))
                return GiveUp(target);
            Reset();
            return true;
        }

        private bool GiveUp(ReferenceHub target)
        {
            _gaveUp[target] = Time.time + 20f;
            Reset();
            return false;
        }

        private bool TryCuff(ReferenceHub target)
        {
            ReferenceHub hub = _bot.Hub;
            if ((target.transform.position - hub.transform.position).sqrMagnitude > 20f)
                return false;
            if (target.inventory.IsDisarmed() || !hub.CanStartDisarming(target))
                return false;
            ItemBase held = target.inventory.CurInstance;
            if (held != null && (held.TierFlags != ItemTierFlags.Common || !held.AllowHolster))
                return false;

            PlayerCuffingEventArgs cuffing = new PlayerCuffingEventArgs(hub, target);
            PlayerEvents.OnCuffing(cuffing);
            if (!cuffing.IsAllowed)
                return false;

            DisarmingHandlers.InvokeOnPlayerDisarmed(hub, target);
            target.inventory.SetDisarmedStatus(hub.inventory);
            PlayerEvents.OnCuffed(new PlayerCuffedEventArgs(hub, target));
            new DisarmedPlayersListMessage(DisarmedPlayers.Entries).SendToAuthenticated();
            return true;
        }

        /// <summary>Prisioneiros vivos e ainda algemados por este bot.</summary>
        public List<Player> Prisoners()
        {
            var list = new List<Player>();
            uint myId = _bot.Hub.networkIdentity.netId;
            foreach (DisarmedPlayers.DisarmedEntry entry in DisarmedPlayers.Entries)
            {
                if (entry.Disarmer != myId)
                    continue;
                Player p = Player.Get(entry.DisarmedPlayer);
                if (p != null && !p.IsDestroyed && p.IsAlive && p.IsDisarmed)
                    list.Add(p);
            }
            return list;
        }
    }
}
