using PlayerRoles.PlayableScps.Scp173;
using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// SCP-173: não se mexe enquanto alguém olha (o próprio jogo trava o movimento).
    /// - Snap (Shoot): a até ~1,5 m, com o alvo na mira, quebra o pescoço.
    /// - Blink (segurar Zoom e soltar): teleporta até 8 m para onde olha; mirando no alvo, mata se cair em cima dele.
    ///   Usado quando está sendo observado e o alvo está a até ~8 m (14 m com Breakneck).
    /// - Breakneck (Run): liga com 2+ observadores e alvo à vista, para blinks mais longos.
    /// </summary>
    public sealed class Scp173Ai : ScpRoleAi
    {
        private const string Snap = "Scp173SnapAbility";
        private const string Teleport = "Scp173TeleportAbility";
        private const string Breakneck = "Scp173BreakneckSpeedsAbility";

        private float _releaseBlinkAt;

        public Scp173Ai(BotController bot) : base(bot) { }

        public override bool SprintWhileHunting => true;

        public override void PreTick()
        {
            if (IsHeld(Teleport, "Zoom") && Time.time >= _releaseBlinkAt)
                Release(Teleport, "Zoom"); // soltar a tecla = teleportar para onde está mirando
        }

        public override void Engage(ReferenceHub target, float dist)
        {
            Scp173ObserversTracker observers = Sub<Scp173ObserversTracker>();
            bool observed = observers != null && observers.IsObserved;

            if (IsHeld(Teleport, "Zoom"))
            {
                // Mirando o blink: olha para os pés do alvo (onde quer cair).
                AimAt(target.transform.position + Vector3.up * 0.2f, 3f);
                return;
            }

            if (dist <= 1.6f)
            {
                Bot.Navigator.Stop();
                Aim(target, 3f);
                if (Reacted && Aimed(target, 12f))
                    Press(Snap, "Shoot", 0.3f);
                return;
            }

            Scp173BreakneckSpeedsAbility breakneck = Sub<Scp173BreakneckSpeedsAbility>();
            if (breakneck != null && !breakneck.IsActive && observers != null && observers.CurrentObservers >= 2)
                Press(Breakneck, "Run", 2f);

            float blinkRange = breakneck != null && breakneck.IsActive ? 13f : 7.5f;
            if (observed && dist <= blinkRange && Reacted)
            {
                // Parado pelo olhar: blink em cima do alvo (Hold mira, Release teleporta).
                Bot.Navigator.Stop();
                AimAt(target.transform.position + Vector3.up * 0.2f, 3f);
                if (Hold(Teleport, "Zoom"))
                    _releaseBlinkAt = Time.time + 0.25f;
                return;
            }

            Aim(target, 2f);
            ChaseMove(target, true, 1.2f);
        }
    }
}
