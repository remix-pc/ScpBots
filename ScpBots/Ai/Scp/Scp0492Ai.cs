using LabApi.Features.Wrappers;
using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// SCP-049-2 (zumbi):
    /// - Ataque (Shoot) de perto, perseguindo correndo.
    /// - Comer corpo (segurar Interact olhando o corpo): sem alvo e ferido, recupera vida num corpo humano perto.
    /// </summary>
    public sealed class Scp0492Ai : ScpRoleAi
    {
        private const string Attack = "ZombieAttackAbility";
        private const string Consume = "ZombieConsumeAbility";

        private Ragdoll _corpse;
        private float _holdUntil;
        private float _retryAt;

        public Scp0492Ai(BotController bot) : base(bot) { }

        public override bool SprintWhileHunting => true;

        public override string IdleReason => _corpse != null ? "comendo corpo" : null;

        public override void Engage(ReferenceHub target, float dist)
        {
            Release(Consume, "Interact");
            _corpse = null;
            Aim(target, 2f);
            if (dist <= 1.7f)
            {
                Bot.Navigator.Stop();
                if (Reacted && Aimed(target, 20f))
                    Press(Attack, "Shoot", 0.3f);
                return;
            }
            ChaseMove(target, true, 1.2f);
        }

        public override bool Idle()
        {
            if (Bot.Player.Health >= Bot.Player.MaxHealth * 0.85f)
            {
                Release(Consume, "Interact");
                _corpse = null;
                return false;
            }
            if (_corpse == null || _corpse.IsDestroyed || _corpse.Base == null || _corpse.IsConsumed)
            {
                Release(Consume, "Interact");
                if (Time.time < _retryAt)
                    return false;
                _corpse = NearestHumanRagdoll(20f, 9999f);
                if (_corpse == null)
                {
                    _retryAt = Time.time + 3f;
                    return false;
                }
            }

            Vector3 at = _corpse.Base.transform.position;
            if (!IsHeld(Consume, "Interact"))
            {
                if (!WalkTo(at, 1.2f, false))
                    return true;
                AimAt(at, 3f);
                if (Hold(Consume, "Interact"))
                    _holdUntil = Time.time + 8f;
                return true;
            }
            AimAt(at, 3f);
            if (Time.time > _holdUntil)
            {
                Release(Consume, "Interact");
                _corpse = null;
                _retryAt = Time.time + 5f;
            }
            return true;
        }
    }
}
