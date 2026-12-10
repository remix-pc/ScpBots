using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// SCP-939:
    /// - Garra (Shoot) de perto.
    /// - Investida: segura Focus (Sneak) e aperta Shoot com o alvo a 4–9 m e caminho livre (o jogo só deixa
    ///   investir focado).
    /// - Nuvem amnésica (segurar lanterna): ao achar 2+ humanos juntos a até 10 m.
    /// </summary>
    public sealed class Scp939Ai : ScpRoleAi
    {
        private const string Claw = "Scp939ClawAbility";
        private const string Lunge = "Scp939LungeAbility";
        private const string Focus = "Scp939FocusKeySync";
        private const string Cloud = "Scp939AmnesticCloudAbility";

        private float _lungeAt;
        private float _releaseFocusAt;
        private float _releaseCloudAt;
        private float _nextCloud;

        public Scp939Ai(BotController bot) : base(bot) { }

        public override bool SprintWhileHunting => true;

        public override void PreTick()
        {
            if (IsHeld(Focus, "Sneak") && Time.time >= _releaseFocusAt)
                Release(Focus, "Sneak");
            if (IsHeld(Cloud, "ToggleFlashlight") && Time.time >= _releaseCloudAt)
                Release(Cloud, "ToggleFlashlight");
        }

        public override void Engage(ReferenceHub target, float dist)
        {
            Aim(target, 2f);

            if (Time.time >= _nextCloud && HumansNear(Bot.Position, 10f) >= 2 && Hold(Cloud, "ToggleFlashlight"))
            {
                _releaseCloudAt = Time.time + 1.5f;
                _nextCloud = Time.time + 30f;
            }

            if (dist <= 1.9f)
            {
                Bot.Navigator.Stop();
                if (Reacted && Aimed(target, 20f))
                    Press(Claw, "Shoot", 0.3f);
                return;
            }

            if (IsHeld(Focus, "Sneak"))
            {
                // Focado mirando: investe quando a mira estiver boa.
                Bot.Navigator.Stop();
                if (Time.time >= _lungeAt && Aimed(target, 6f))
                {
                    Press(Lunge, "Shoot", 1f);
                    _releaseFocusAt = Time.time + 0.2f;
                }
                return;
            }

            bool seen = Perception.HasLineOfSight(Bot.EyePosition, BotController.ChestOf(target));
            if (seen && dist >= 4f && dist <= 9f && Reacted && Random.value < 0.05f && Hold(Focus, "Sneak"))
            {
                _lungeAt = Time.time + 0.5f;
                _releaseFocusAt = Time.time + 2.5f;
                return;
            }
            ChaseMove(target, true, 1.3f);
        }
    }
}
