using LabApi.Features.Wrappers;
using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// SCP-049:
    /// - Ataque (Shoot): toque a ~1,7 m, cooldown do jogo.
    /// - Sense (lanterna): marca o humano visto a média distância (o jogo exige olhar para ele).
    /// - Reanimar (segurar Interact olhando o corpo): sem alvo, vai até corpos humanos recentes e cria zumbis.
    /// </summary>
    public sealed class Scp049Ai : ScpRoleAi
    {
        private const string Attack = "Scp049AttackAbility";
        private const string Sense = "Scp049SenseAbility";
        private const string Resurrect = "Scp049ResurrectAbility";

        private Ragdoll _corpse;
        private float _holdUntil;
        private float _corpseRetryAt;

        public Scp049Ai(BotController bot) : base(bot) { }

        public override string IdleReason => _corpse != null ? $"reanimando {_corpse.Nickname}" : null;

        public override void Engage(ReferenceHub target, float dist)
        {
            StopResurrect();
            Aim(target, 2f);
            if (dist <= 1.7f)
            {
                Bot.Navigator.Stop();
                if (Reacted && Aimed(target, 15f))
                    Press(Attack, "Shoot", 0.4f);
                return;
            }
            if (dist >= 4f && dist <= 20f && Reacted && Aimed(target, 6f))
                Press(Sense, "ToggleFlashlight", 20f);
            ChaseMove(target, true, 1.3f);
        }

        public override bool Idle()
        {
            if (_corpse == null || _corpse.IsDestroyed || _corpse.Base == null)
            {
                StopResurrect();
                if (Time.time < _corpseRetryAt)
                    return false;
                _corpse = NearestHumanRagdoll(30f, 16f);
                if (_corpse == null)
                {
                    _corpseRetryAt = Time.time + 2f;
                    return false;
                }
            }

            Vector3 at = _corpse.Base.transform.position;
            if (!IsHeld(Resurrect, "Interact"))
            {
                if (!WalkTo(at, 1.2f, true))
                    return true;
                AimAt(at, 3f);
                if (Hold(Resurrect, "Interact"))
                    _holdUntil = Time.time + 8f;
                return true;
            }

            AimAt(at, 3f); // continua olhando o corpo até o jogo terminar a reanimação
            if (Time.time > _holdUntil)
            {
                // Não deu (corpo inválido, limite de reanimações...): desiste deste corpo.
                StopResurrect();
                _corpse = null;
                _corpseRetryAt = Time.time + 5f;
            }
            return true;
        }

        private void StopResurrect() => Release(Resurrect, "Interact");
    }
}
