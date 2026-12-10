using System.Collections.Generic;
using System.Linq;
using Interactables.Interobjects;
using InventorySystem.Items.Usables.Scp330;
using PlayerRoles;
using UnityEngine;

namespace ScpBots.Ai
{
    /// <summary>
    /// SCP-330 (pote de doces na LCZ). Pegar: o bot vai até o pote e pega doces pelo próprio ServerInteract do jogo,
    /// sempre parando no limite por vida (MaxAmountPerLife, 2 por padrão): o doce seguinte cortaria as mãos (SeveredHands).
    /// Comer: só doces com efeito conhecido e seguro. Nunca o Rosa (explode quem come), o Preto (efeito aleatório, que pode
    /// ser explosão) nem os assombrados de evento (Laranja, Branco, Cinza, Marrom, Maligno).
    /// </summary>
    public sealed class Candy
    {
        private const float TakeRange = 1.6f;

        private static Scp330Interobject[] _bowls;
        private static int _bowlsFrame = -1;

        private readonly BotController _bot;
        private Scp330Interobject _target;
        private float _giveUpAt;
        private float _nextInteract;
        private float _retryAt;

        public Candy(BotController bot) => _bot = bot;

        public static bool IsSafe(CandyKindID k)
        {
            switch (k)
            {
                case CandyKindID.Red:
                case CandyKindID.Blue:
                case CandyKindID.Green:
                case CandyKindID.Yellow:
                case CandyKindID.Purple:
                case CandyKindID.Rainbow:
                    return true;
                default:
                    return false;
            }
        }

        private static Scp330Interobject[] Bowls()
        {
            // O mapa só muda entre rounds; procura de novo de tempos em tempos (barato: 1 objeto).
            if (_bowls == null || Time.frameCount - _bowlsFrame > 600 || _bowls.Any(b => b == null))
            {
                _bowls = Object.FindObjectsByType<Scp330Interobject>(FindObjectsSortMode.None);
                _bowlsFrame = Time.frameCount;
            }
            return _bowls;
        }

        /// <summary>Doces que o bot já pegou nesta vida, em um pote (a contagem do próprio jogo).</summary>
        private int UsesAt(Scp330Interobject bowl)
        {
            int life = _bot.Hub.roleManager.CurrentRole.UniqueLifeIdentifier;
            return bowl.PreviousUses.Count(u => u.LifeIdentifier == life);
        }

        private bool CanTakeFrom(Scp330Interobject bowl)
        {
            return bowl != null && UsesAt(bowl) < Scp330Interobject.MaxAmountPerLife && Scp330Bag.CanAddCandy(_bot.Hub);
        }

        /// <summary>
        /// Vale ir ao pote? Só fora do aviso de descontaminação, com o pote a até maxDistance e ainda dentro do limite por vida.
        /// </summary>
        public bool WantsCandy(bool avoidLcz, float maxDistance)
        {
            if (!Plugin.Instance.Config.UseScp330 || avoidLcz || Time.time < _retryAt || !_bot.Hub.IsHuman() || _bot.Player.IsDisarmed)
                return false;
            Vector3 pos = _bot.Position;
            Scp330Interobject best = null;
            float bestDist = maxDistance;
            foreach (Scp330Interobject bowl in Bowls())
            {
                if (!CanTakeFrom(bowl))
                    continue;
                float d = Vector3.Distance(bowl.transform.position, pos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = bowl;
                }
            }
            if (best == null)
                return false;
            if (_target != best)
            {
                _target = best;
                _giveUpAt = Time.time + 45f;
                _bot.Navigator.Clear();
            }
            return true;
        }

        public void Reset()
        {
            _target = null;
        }

        /// <summary>Anda até o pote e pega doces até o limite seguro. Retorna false quando terminou ou desistiu.</summary>
        public bool Tick()
        {
            if (!CanTakeFrom(_target))
            {
                Done(60f, _target != null && UsesAt(_target) >= Scp330Interobject.MaxAmountPerLife ? "pegou o limite seguro" : "saco cheio ou pote sumiu");
                return false;
            }
            if (Time.time > _giveUpAt)
            {
                Done(120f, "demorou demais");
                return false;
            }

            Vector3 bowlPos = _target.transform.position;
            float flat = Navigator.Flat(bowlPos - _bot.Position).magnitude;
            if (flat > TakeRange)
            {
                if (flat < 4f)
                    _bot.Navigator.MoveTowards(bowlPos, false);
                else
                {
                    if (!_bot.Navigator.HasPath || _bot.Navigator.Failed)
                    {
                        if (_bot.Navigator.Failed || !_bot.Navigator.SetDestination(bowlPos))
                        {
                            Done(120f, "rota falhou: " + (_bot.Navigator.FailReason ?? "sem caminho"));
                            return false;
                        }
                    }
                    _bot.Navigator.Tick(false);
                }
                _bot.LookAt(bowlPos, _bot.Profile.TurnSpeed * 0.6f);
                return true;
            }

            _bot.Navigator.Stop();
            _bot.LookAt(bowlPos, _bot.Profile.TurnSpeed);
            if (Time.time >= _nextInteract)
            {
                _nextInteract = Time.time + 0.6f;
                _target.ServerInteract(_bot.Hub, 0); // o jogo checa cooldown, limite, eventos e dá o doce
            }
            return true;
        }

        public string LastResult { get; private set; }

        private void Done(float retry, string result)
        {
            LastResult = result;
            _retryAt = Time.time + retry;
            _target = null;
            _bot.Navigator.Clear();
        }

        // ---------------------------------------------------------------- comer

        /// <summary>Primeiro doce seguro da lista de preferência que o bot tem no saco.</summary>
        public static bool TryFindCandy(ReferenceHub hub, IEnumerable<CandyKindID> preference, out CandyKindID kind)
        {
            kind = CandyKindID.None;
            if (!Scp330Bag.TryGetBag(hub, out Scp330Bag bag))
                return false;
            foreach (CandyKindID k in preference)
            {
                if (IsSafe(k) && bag.Candies.Contains(k))
                {
                    kind = k;
                    return true;
                }
            }
            return false;
        }
    }
}
