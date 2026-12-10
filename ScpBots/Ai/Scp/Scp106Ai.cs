using PlayerRoles.PlayableScps.Scp106;
using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// SCP-106:
    /// - Ataque (Shoot) de perto: leva o alvo para a Pocket Dimension.
    /// - Stalk (Run): afunda no chão (gasta vigor). Usa para chegar num alvo longe sem ser visto e para escapar
    ///   com pouca vida; sobe perto do alvo para atacar, ou quando a vida volta.
    /// </summary>
    public sealed class Scp106Ai : ScpRoleAi
    {
        private const string Attack = "Scp106Attack";
        private const string Stalk = "Scp106StalkAbility";

        public Scp106Ai(BotController bot) : base(bot) { }

        private bool Stalking
        {
            get
            {
                Scp106StalkAbility s = Sub<Scp106StalkAbility>();
                return s != null && s.StalkActive;
            }
        }

        private float HealthFraction => Bot.Player.Health / Mathf.Max(1f, Bot.Player.MaxHealth);

        public override void Engage(ReferenceHub target, float dist)
        {
            bool stalking = Stalking;
            Aim(target, 2f);

            if (HealthFraction < 0.3f)
            {
                // Vida baixa: afunda e foge do alvo.
                if (!stalking)
                    Press(Stalk, "Run", 3f);
                Vector3 away = Navigator.Flat(Bot.Position - target.transform.position).normalized;
                Bot.Navigator.MoveDirection(away, true);
                return;
            }

            if (stalking)
            {
                if (dist <= 3.5f)
                    Press(Stalk, "Run", 3f); // sobe perto do alvo para atacar
                ChaseMove(target, true, 1f);
                return;
            }

            if (dist <= 1.9f)
            {
                Bot.Navigator.Stop();
                if (Reacted && Aimed(target, 15f))
                    Press(Attack, "Shoot", 0.4f);
                return;
            }
            if (dist >= 18f)
                Press(Stalk, "Run", 6f); // longe: vai afundado
            ChaseMove(target, false, 1.4f);
        }

        public override bool Idle()
        {
            // Sem alvo e afundado com a vida recuperada: sobe para caçar.
            if (Stalking && HealthFraction > 0.7f)
                Press(Stalk, "Run", 3f);
            return false;
        }
    }
}
