using CustomPlayerEffects;
using InventorySystem.Disarming;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using ScpBots.Core;
using UnityEngine;

namespace ScpBots.Ai
{
    /// <summary>
    /// Visão do bot: campo de visão + alcance + linha de visada (paredes e portas bloqueiam),
    /// "audição" a curta distância e memória da última posição vista. Só considera inimigos (Teams.IsEnemy).
    /// </summary>
    public sealed class Perception
    {
        private static readonly CachedLayerMask VisionMask = new CachedLayerMask("Default", "Door");
        private const float ScanInterval = 0.15f;

        private readonly BotController _bot;
        private float _nextScan;
        private ReferenceHub _attackedBy;
        private float _attackedAt = -999f;

        public ReferenceHub Target { get; private set; }
        public bool TargetVisible { get; private set; }
        public float TargetAcquiredAt { get; private set; }
        public Vector3 LastSeenPosition { get; private set; }
        public float LastSeenTime { get; private set; } = -999f;

        public Perception(BotController bot) => _bot = bot;

        public float TimeSinceSeen => Time.time - LastSeenTime;

        public bool HasMemory => Target != null && LastSeenTime > 0f;

        public void Reset()
        {
            Target = null;
            TargetVisible = false;
            LastSeenTime = -999f;
            _attackedBy = null;
        }

        public void Forget() => Reset();

        /// <summary>Bot jogando de SCP: algemados também são alvo.</summary>
        private bool IsScpBot => _bot.Hub.GetTeam() == PlayerRoles.Team.SCPs;

        public void NotifyAttacked(ReferenceHub attacker)
        {
            if (!Teams.IsEnemy(_bot.Hub, attacker))
                return;
            _attackedBy = attacker;
            _attackedAt = Time.time;
            if (!TargetVisible)
            {
                if (Target != attacker)
                    TargetAcquiredAt = Time.time;
                Target = attacker;
                LastSeenPosition = BotController.ChestOf(attacker);
                LastSeenTime = Time.time;
            }
        }

        public void Update()
        {
            if (Target != null && (!Target.IsAlive() || !Teams.IsEnemy(_bot.Hub, Target) || (Target.inventory.IsDisarmed() && !IsScpBot)))
                Reset();

            if (Time.time < _nextScan)
                return;
            _nextScan = Time.time + ScanInterval;

            DifficultyProfile p = _bot.Profile;
            Vector3 eye = _bot.EyePosition;
            Vector3 forward = _bot.Hub.PlayerCameraReference.forward;
            bool recentlyHit = Time.time - _attackedAt < 3f;

            ReferenceHub best = null;
            float bestScore = float.MaxValue;
            foreach (ReferenceHub other in ReferenceHub.AllHubs)
            {
                if (!Teams.IsEnemy(_bot.Hub, other) || (other.inventory.IsDisarmed() && !IsScpBot)) // prisioneiro não é alvo (para SCP, é)
                    continue;
                if (!(other.roleManager.CurrentRole is IFpcRole))
                    continue;
                if (IsInvisible(other))
                    continue;

                Vector3 chest = BotController.ChestOf(other);
                Vector3 toTarget = chest - eye;
                float dist = toTarget.magnitude;
                if (dist > p.ViewRange)
                    continue;

                bool inFov = Vector3.Angle(forward, toTarget) <= p.Fov * 0.5f;
                bool heard = dist <= p.HearingRange || (recentlyHit && other == _attackedBy);
                if (!inFov && !heard)
                    continue;

                if (!HasLineOfSight(eye, chest) && !HasLineOfSight(eye, other.PlayerCameraReference.position))
                    continue;

                // Prefere o alvo atual (não fica trocando) e o mais perto.
                float score = dist - (other == Target ? 6f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = other;
                }
            }

            if (best != null)
            {
                if (best != Target || !TargetVisible)
                    TargetAcquiredAt = Time.time;
                Target = best;
                TargetVisible = true;
                LastSeenPosition = BotController.ChestOf(best);
                LastSeenTime = Time.time;
            }
            else
            {
                TargetVisible = false;
            }
        }

        public static bool HasLineOfSight(Vector3 from, Vector3 to)
        {
            return !Physics.Linecast(from, to, VisionMask, QueryTriggerInteraction.Ignore);
        }

        private static bool IsInvisible(ReferenceHub hub)
        {
            return hub.playerEffectsController.TryGetEffect(out Invisible invisible) && invisible.IsEnabled;
        }
    }
}
