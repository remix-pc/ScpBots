using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// SCP-3114 (esqueleto):
    /// - Tapa (Shoot) de perto.
    /// - Estrangular (Zoom): humano sozinho (ninguém a 8 m), de costas para o bot, a até ~1,4 m.
    /// </summary>
    public sealed class Scp3114Ai : ScpRoleAi
    {
        private const string Slap = "Scp3114Slap";
        private const string Strangle = "Scp3114Strangle";

        public Scp3114Ai(BotController bot) : base(bot) { }

        public override void Engage(ReferenceHub target, float dist)
        {
            Aim(target, 2f);
            if (dist <= 1.5f)
            {
                Bot.Navigator.Stop();
                if (!Reacted)
                    return;
                Vector3 toBot = Navigator.Flat(Bot.Position - target.transform.position).normalized;
                bool behind = Vector3.Dot(Navigator.Flat(target.PlayerCameraReference.forward).normalized, toBot) < -0.3f;
                if (behind && HumansNear(target.transform.position, 8f, target) == 0 && Press(Strangle, "Zoom", 6f))
                    return;
                if (Aimed(target, 20f))
                    Press(Slap, "Shoot", 0.35f);
                return;
            }
            ChaseMove(target, true, 1.2f);
        }
    }
}
