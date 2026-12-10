using System.Linq;
using PlayerRoles;
using PlayerRoles.PlayableScps.Scp096;
using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// SCP-096: calmo, só anda pelas salas (fica furioso sozinho quando alguém olha o rosto, pelo próprio jogo).
    /// Furioso: persegue só os alvos dele (Scp096TargetsTracker), sabendo onde estão mesmo sem ver;
    /// Charge (Zoom) em linha reta de 4 a 12 m com o alvo na mira; ataque (Shoot) de perto.
    /// </summary>
    public sealed class Scp096Ai : ScpRoleAi
    {
        private const string Attack = "Scp096AttackAbility";
        private const string Charge = "Scp096ChargeAbility";

        public Scp096Ai(BotController bot) : base(bot) { }

        public override bool UsesMemory => false;

        private bool Enraged
        {
            get
            {
                Scp096RageManager rage = Sub<Scp096RageManager>();
                return rage != null && rage.IsEnraged;
            }
        }

        public override ReferenceHub ChooseTarget()
        {
            if (!Enraged)
                return null;
            Scp096TargetsTracker tracker = Sub<Scp096TargetsTracker>();
            if (tracker == null)
                return null;
            Vector3 pos = Bot.Position;
            return tracker.Targets.Where(t => t != null && t.IsAlive())
                .OrderBy(t => Vector3.Distance(t.transform.position, pos)).FirstOrDefault();
        }

        public override bool Knows(ReferenceHub target) => true; // alvo do 096: o jogo mostra onde está

        public override void Engage(ReferenceHub target, float dist)
        {
            Aim(target, 2.5f);
            if (dist <= 2.2f)
            {
                Press(Attack, "Shoot", 0.3f);
                ChaseMove(target, true, 0.8f);
                return;
            }
            bool seen = Perception.HasLineOfSight(Bot.EyePosition, BotController.ChestOf(target));
            if (seen && dist >= 4f && dist <= 12f && Aimed(target, 8f))
                Press(Charge, "Zoom", 1f);
            ChaseMove(target, true, 1f);
        }
    }
}
