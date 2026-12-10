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

        private const string RageCycle = "Scp096RageCycleAbility";
        private float _releaseRageAt;

        /// <summary>Calmo (nem furioso, nem chorando, nem se acalmando).</summary>
        private bool Docile
        {
            get
            {
                Scp096RageManager rage = Sub<Scp096RageManager>();
                Scp096TargetsTracker tracker = Sub<Scp096TargetsTracker>();
                return rage != null && tracker != null && !rage.IsEnragedOrDistressed && tracker.CanReceiveTargets;
            }
        }

        public override void PreTick()
        {
            // Nunca segurar R fora do estado calmo: furioso, segurar R por 0,4 s ENCERRA a fúria.
            if (IsHeld(RageCycle, "Reload") && (Time.time >= _releaseRageAt || !Docile))
                Release(RageCycle, "Reload");
        }

        public override string IdleReason => "alguém viu o rosto: ativando a fúria";

        /// <summary>
        /// No jogo atual, olhar o rosto do 096 só marca a pessoa como alvo e abre uma janela de ~10 s; quem começa a
        /// fúria é o jogador do 096 segurando R (Scp096RageCycleAbility) por 0,4 s. Sem isso, os alvos expiram.
        /// </summary>
        public override bool Idle()
        {
            Scp096TargetsTracker tracker = Sub<Scp096TargetsTracker>();
            if (tracker == null || tracker.Targets.Count == 0 || !Docile)
                return false;
            Bot.Navigator.Stop();
            if (!IsHeld(RageCycle, "Reload") && Hold(RageCycle, "Reload"))
                _releaseRageAt = Time.time + 0.8f;
            return true;
        }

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
