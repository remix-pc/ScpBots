using System.Linq;
using Interactables;
using InventorySystem;
using LabApi.Features.Wrappers;
using PlayerRoles;
using Scp914;
using UnityEngine;

namespace ScpBots.Ai
{
    /// <summary>
    /// SCP-914 para melhorar o cartão, como um jogador faz:
    /// 1. entra na câmara de entrada e larga o melhor cartão;
    /// 2. vai ao painel e gira o botão até "Fine" (ServerInteract com ChangeMode, respeitando o cooldown);
    /// 3. ativa (ServerInteract com Activate: dispara os eventos Scp914Activating/Activated do LabAPI);
    /// 4. espera a máquina terminar e vai até a câmara de saída, onde o loot normal pega o cartão novo.
    /// Só quando o modo do servidor processa itens largados (914_mode com "Dropped", o padrão).
    /// </summary>
    public sealed class Scp914Use
    {
        private enum Phase { None, GoIntake, GoPanel, SetKnob, WaitDone, GoOutput }

        private const Scp914KnobSetting Target = Scp914KnobSetting.Fine;

        private readonly BotController _bot;
        private Phase _phase;
        private ushort _cardSerial;
        private float _deadline;
        private float _nextAction;
        private float _retryAt;

        public Scp914Use(BotController bot) => _bot = bot;

        private static Scp914Controller Machine => Scp914Controller.Singleton;

        public bool InProgress => _phase != Phase.None;

        public void Reset()
        {
            _phase = Phase.None;
            _cardSerial = 0;
            if (_user == this)
                _user = null;
        }

        /// <summary>
        /// Vale a viagem? Tem cartão que ainda melhora (abaixo do nível 6), a máquina está livre, o modo aceita itens largados,
        /// e ela fica a até maxDistance (sem descontaminação perto).
        /// </summary>
        public bool Wants(bool avoidLcz, float maxDistance)
        {
            if (_phase != Phase.None)
                return true;
            if (!Plugin.Instance.Config.UseScp914 || avoidLcz || Time.time < _retryAt || Machine == null || Machine.IsUpgrading)
                return false;
            if ((Machine.ConfigMode.Value & Scp914Mode.Dropped) != Scp914Mode.Dropped || !_bot.Hub.IsHuman() || _bot.Player.IsDisarmed)
                return false;
            if (Vector3.Distance(Machine.IntakeChamber.position, _bot.Position) > maxDistance)
                return false;
            // Um bot por vez: dois bots largando cartões e girando o botão juntos se atrapalham.
            if (_user != null && _user != this && _user._phase != Phase.None && _user._bot.Player != null && _user._bot.Player.IsAlive)
                return false;
            Item card = BestCard();
            if (card == null || Looting.KeycardRank(card.Type) >= 6)
                return false;

            _user = this;
            _cardSerial = card.Serial;
            _phase = Phase.GoIntake;
            _deadline = Time.time + 60f;
            _bot.Navigator.Clear();
            return true;
        }

        private Item BestCard()
        {
            return _bot.Player.Items.Where(i => Looting.KeycardRank(i.Type) > 0)
                .OrderByDescending(i => Looting.KeycardRank(i.Type)).FirstOrDefault();
        }

        /// <summary>Retorna false quando terminou (ou desistiu).</summary>
        public bool Tick()
        {
            Scp914Controller m = Machine;
            if (m == null || Time.time > _deadline)
                return Done(120f, m == null ? "SCP-914 não existe" : "demorou demais");

            switch (_phase)
            {
                case Phase.GoIntake:
                {
                    Item card = _bot.Player.Items.FirstOrDefault(i => i.Serial == _cardSerial);
                    if (card == null || m.IsUpgrading)
                        return Done(60f, card == null ? "cartão não está mais no inventário" : "máquina ocupada");
                    if (!WalkTo(m.IntakeChamber.position, 0.7f))
                        return true;
                    _bot.Hub.inventory.ServerDropItem(_cardSerial);
                    _phase = Phase.GoPanel;
                    return true;
                }

                case Phase.GoPanel:
                    if (!CardInIntake(m))
                        return Done(60f, "cartão saiu da câmara de entrada");
                    if (!InteractableCollider.TryGetCollider(m, (byte)Scp914InteractCode.ChangeMode, out InteractableCollider knob))
                        return Done(300f, "painel do SCP-914 não encontrado");
                    if (WalkTo(knob.transform.position, 1.4f))
                        _phase = Phase.SetKnob;
                    return true;

                case Phase.SetKnob:
                    if (!CardInIntake(m))
                        return Done(60f, "cartão saiu da câmara de entrada");
                    _bot.Navigator.Stop();
                    if (Time.time < _nextAction || m.RemainingCooldown > 0f)
                        return true;
                    _nextAction = Time.time + 0.4f;
                    if (InteractableCollider.TryGetCollider(m, (byte)Scp914InteractCode.ChangeMode, out InteractableCollider k))
                        _bot.LookAt(k.transform.position, _bot.Profile.TurnSpeed * 2f);
                    if (m.KnobSetting != Target)
                    {
                        m.ServerInteract(_bot.Hub, (byte)Scp914InteractCode.ChangeMode);
                        return true;
                    }
                    if (InPlayerSafeSpot(m))
                    {
                        m.ServerInteract(_bot.Hub, (byte)Scp914InteractCode.Activate);
                        if (m.IsUpgrading)
                        {
                            _phase = Phase.WaitDone;
                            _deadline = Time.time + m.TotalSequenceTime + 15f;
                        }
                    }
                    return true;

                case Phase.WaitDone:
                    _bot.Navigator.Stop();
                    if (!m.IsUpgrading)
                        _phase = Phase.GoOutput;
                    return true;

                case Phase.GoOutput:
                    // Chegando perto da saída, o loot normal vê o cartão melhor e pega (prioridade de cartão melhor).
                    if (WalkTo(m.OutputChamber.position, 2f))
                        return Done(240f, "terminou, cartão na saída");
                    return true;
            }
            return Done(60f, "fase inválida");
        }

        /// <summary>O bot não está dentro da câmara de entrada (senão seria levado junto).</summary>
        private bool InPlayerSafeSpot(Scp914Controller m)
        {
            return Navigator.Flat(m.IntakeChamber.position - _bot.Position).magnitude > 2.5f;
        }

        private bool CardInIntake(Scp914Controller m)
        {
            Pickup p = Pickup.List.FirstOrDefault(x => x.Serial == _cardSerial);
            return p != null && Vector3.Distance(p.Position, m.IntakeChamber.position) < 3f;
        }

        /// <summary>Anda até o ponto (rota por salas de longe, passo direto de perto). True quando chegou.</summary>
        private bool WalkTo(Vector3 point, float radius)
        {
            float flat = Navigator.Flat(point - _bot.Position).magnitude;
            if (flat <= radius)
            {
                _bot.Navigator.Stop();
                return true;
            }
            if (flat < 6f)
            {
                _bot.Navigator.MoveTowards(point, false);
                _bot.LookAt(point, _bot.Profile.TurnSpeed * 0.6f);
                return false;
            }
            if (!_bot.Navigator.HasPath || _bot.Navigator.Failed)
            {
                if (_bot.Navigator.Failed || !_bot.Navigator.SetDestination(point))
                {
                    Done(120f, "rota falhou: " + (_bot.Navigator.FailReason ?? "sem caminho"));
                    return false;
                }
            }
            _bot.Navigator.Tick(false);
            return false;
        }

        /// <summary>Como terminou a última tentativa (para o log de debug).</summary>
        public string LastResult { get; private set; }

        private static Scp914Use _user;

        private bool Done(float retry, string result)
        {
            LastResult = result;
            if (_user == this)
                _user = null;
            _retryAt = Time.time + retry;
            _phase = Phase.None;
            _cardSerial = 0;
            _bot.Navigator.Clear();
            return false;
        }
    }
}
