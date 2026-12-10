using System.Collections.Generic;
using System.Linq;
using LabApi.Features.Wrappers;
using PlayerRoles;
using PlayerRoles.Subroutines;
using UnityEngine;

namespace ScpBots.Ai.Scp
{
    /// <summary>
    /// Base da IA de cada SCP. As habilidades são subrotinas do jogo que leem teclas (KeySubroutine);
    /// para dummies, as teclas vêm do DummyKeyEmulator, acionado por DummyInput.InvokeRoleAction com o nome da
    /// classe da subrotina e "Tecla->Click/Hold/Release". O jogo valida tudo (cooldown, distância, mira, eventos).
    /// </summary>
    public abstract class ScpRoleAi
    {
        protected readonly BotController Bot;
        private readonly HashSet<string> _held = new HashSet<string>();
        private readonly Dictionary<string, float> _nextUse = new Dictionary<string, float>();
        private Vector3 _pathGoal;

        protected ScpRoleAi(BotController bot) => Bot = bot;

        public static ScpRoleAi Create(BotController bot, RoleTypeId role)
        {
            switch (role)
            {
                case RoleTypeId.Scp173: return new Scp173Ai(bot);
                case RoleTypeId.Scp049: return new Scp049Ai(bot);
                case RoleTypeId.Scp0492: return new Scp0492Ai(bot);
                case RoleTypeId.Scp096: return new Scp096Ai(bot);
                case RoleTypeId.Scp106: return new Scp106Ai(bot);
                case RoleTypeId.Scp939: return new Scp939Ai(bot);
                case RoleTypeId.Scp3114: return new Scp3114Ai(bot);
                default: return null;
            }
        }

        // ---------------------------------------------------------------- o que cada SCP pode mudar

        /// <summary>Alvo atual (padrão: o que a visão do bot achou).</summary>
        public virtual ReferenceHub ChooseTarget() => Bot.Perception.Target;

        /// <summary>O bot sabe onde o alvo está agora (padrão: está vendo; o 096 sabe sempre onde estão os alvos dele).</summary>
        public virtual bool Knows(ReferenceHub target) => Bot.Perception.TargetVisible && Bot.Perception.Target == target;

        /// <summary>Procura o alvo na última posição vista depois de perdê-lo.</summary>
        public virtual bool UsesMemory => true;

        public virtual bool SprintWhileHunting => false;

        /// <summary>Sem alvo: algo próprio do SCP (ex.: 049 reanimando). True se fez algo neste frame.</summary>
        public virtual bool Idle() => false;

        public virtual string IdleReason => null;

        /// <summary>Tem alvo conhecido: persegue e usa as habilidades.</summary>
        public abstract void Engage(ReferenceHub target, float dist);

        /// <summary>Chamado todo frame antes da decisão (ex.: soltar teclas seguradas).</summary>
        public virtual void PreTick() { }

        /// <summary>Saiu da perseguição: solta teclas seguradas.</summary>
        public virtual void LeaveChase() => ReleaseAll();

        public virtual void Reset() => ReleaseAll();

        // ---------------------------------------------------------------- utilitários

        protected T Sub<T>() where T : SubroutineBase
        {
            return Bot.Hub.roleManager.CurrentRole is ISubroutinedRole sr && sr.SubroutineModule.TryGetSubroutine(out T s) ? s : null;
        }

        /// <summary>Aciona uma tecla de uma subrotina, no máximo uma vez a cada `cooldown` segundos.</summary>
        protected bool Press(string subroutine, string key, float cooldown = 0.25f)
        {
            string id = subroutine + "|" + key;
            if (_nextUse.TryGetValue(id, out float at) && Time.time < at)
                return false;
            if (!DummyInput.InvokeRoleAction(Bot.Hub, subroutine, key + "->Click"))
                return false;
            _nextUse[id] = Time.time + cooldown;
            return true;
        }

        protected bool Hold(string subroutine, string key)
        {
            string id = subroutine + "|" + key;
            if (_held.Contains(id))
                return true;
            if (!DummyInput.InvokeRoleAction(Bot.Hub, subroutine, key + "->Hold"))
                return false;
            _held.Add(id);
            return true;
        }

        protected void Release(string subroutine, string key)
        {
            string id = subroutine + "|" + key;
            if (_held.Remove(id))
                DummyInput.InvokeRoleAction(Bot.Hub, subroutine, key + "->Release");
        }

        protected bool IsHeld(string subroutine, string key) => _held.Contains(subroutine + "|" + key);

        protected void ReleaseAll()
        {
            foreach (string id in _held.ToList())
            {
                string[] parts = id.Split('|');
                DummyInput.InvokeRoleAction(Bot.Hub, parts[0], parts[1] + "->Release");
            }
            _held.Clear();
        }

        /// <summary>Gira a câmera para o peito do alvo (mais rápido que um humano mirando arma).</summary>
        protected void Aim(ReferenceHub target, float speedMultiplier = 1.6f)
        {
            Bot.LookAt(BotController.ChestOf(target), Bot.Profile.TurnSpeed * speedMultiplier);
        }

        protected void AimAt(Vector3 point, float speedMultiplier = 1.6f)
        {
            Bot.LookAt(point, Bot.Profile.TurnSpeed * speedMultiplier);
        }

        /// <summary>A câmera aponta para o alvo com erro de até `maxAngle` graus.</summary>
        protected bool Aimed(ReferenceHub target, float maxAngle)
        {
            Transform cam = Bot.Hub.PlayerCameraReference;
            return Vector3.Angle(cam.forward, BotController.ChestOf(target) - cam.position) <= maxAngle;
        }

        /// <summary>Já passou o tempo de reação da dificuldade desde que viu o alvo.</summary>
        protected bool Reacted => Time.time - Bot.Perception.TargetAcquiredAt >= Bot.Profile.ReactionTime;

        /// <summary>Corre até o alvo: reto se o vê; senão pelo caminho de salas.</summary>
        protected void ChaseMove(ReferenceHub target, bool sprint, float stopAt = 1.1f)
        {
            Vector3 pos = target.transform.position;
            float flat = Navigator.Flat(pos - Bot.Position).magnitude;
            if (flat <= stopAt)
            {
                Bot.Navigator.Stop();
                return;
            }
            bool seen = Perception.HasLineOfSight(Bot.EyePosition, BotController.ChestOf(target));
            if (seen && flat < 25f)
            {
                Bot.Navigator.Clear();
                Bot.Navigator.MoveTowards(pos, sprint);
                return;
            }
            if (!Bot.Navigator.HasPath || Bot.Navigator.Failed || Vector3.Distance(_pathGoal, pos) > 3f)
            {
                _pathGoal = pos;
                Bot.Navigator.SetDestination(pos);
            }
            Bot.Navigator.Tick(sprint);
        }

        /// <summary>Humanos vivos e inimigos (para o SCP) a até `radius` metros de um ponto.</summary>
        protected int HumansNear(Vector3 point, float radius, ReferenceHub except = null)
        {
            int n = 0;
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub != except && Core.Teams.IsEnemy(Bot.Hub, hub) && Vector3.Distance(hub.transform.position, point) <= radius)
                    n++;
            }
            return n;
        }

        /// <summary>Corpo humano recente mais perto (para reanimar/comer), ou null.</summary>
        protected Ragdoll NearestHumanRagdoll(float radius, float maxAge)
        {
            Ragdoll best = null;
            float bestDist = radius;
            foreach (Ragdoll r in Ragdoll.List)
            {
                if (r == null || r.Base == null || r.IsConsumed || !r.Role.IsHuman())
                    continue;
                if (r.Base.Info.ExistenceTime > maxAge)
                    continue;
                float d = Vector3.Distance(r.Base.transform.position, Bot.Position);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = r;
                }
            }
            return best;
        }

        /// <summary>Anda até um ponto (rota por salas). True quando chegou a `radius`.</summary>
        protected bool WalkTo(Vector3 point, float radius, bool sprint)
        {
            float flat = Navigator.Flat(point - Bot.Position).magnitude;
            if (flat <= radius)
            {
                Bot.Navigator.Stop();
                return true;
            }
            if (flat < 4f)
            {
                Bot.Navigator.Clear();
                Bot.Navigator.MoveTowards(point, sprint);
                return false;
            }
            if (!Bot.Navigator.HasPath || Bot.Navigator.Failed || Vector3.Distance(_pathGoal, point) > 2f)
            {
                _pathGoal = point;
                Bot.Navigator.SetDestination(point);
            }
            Bot.Navigator.Tick(sprint);
            Bot.LookAlongMovement();
            return false;
        }
    }
}
