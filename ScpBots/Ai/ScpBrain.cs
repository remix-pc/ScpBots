using PlayerRoles;
using ScpBots.Ai.Scp;
using UnityEngine;

namespace ScpBots.Ai
{
    /// <summary>
    /// Cérebro do bot que joga de SCP. Três modos:
    /// - Hunt: patrulha salas atrás de humanos (mesmo Navigator e mesma visão dos bots humanos);
    /// - Chase: viu (ou sabe onde está) um humano: corre atrás, e a IA do SCP decide quando usar cada habilidade;
    /// - Search: perdeu o alvo de vista: vai até a última posição vista, por mais tempo que um humano.
    /// As habilidades são acionadas pelo emulador de teclas dos dummies, como um jogador apertando as teclas
    /// (ver ScpRoleAi e DummyInput.InvokeRoleAction).
    /// </summary>
    public sealed class ScpBrain
    {
        private readonly BotController _bot;
        private ScpRoleAi _ai;
        private RoleTypeId _aiRole = RoleTypeId.None;
        private string _mode = "";
        private Vector3 _searchGoal;
        private float _nextFailLog;

        public ScpBrain(BotController bot) => _bot = bot;

        public string Mode => _mode;

        public void Reset()
        {
            _ai?.Reset();
            _ai = null;
            _aiRole = RoleTypeId.None;
            _mode = "";
        }

        public void Tick()
        {
            RoleTypeId role = _bot.Hub.GetRoleId();
            if (_ai == null || role != _aiRole)
            {
                _ai?.Reset();
                _ai = ScpRoleAi.Create(_bot, role);
                _aiRole = role;
                _mode = "";
            }
            if (_ai == null)
            {
                _bot.Navigator.Stop(); // SCP sem IA (ex.: SCP-079): fica parado
                return;
            }

            _ai.PreTick();

            ReferenceHub target = _ai.ChooseTarget();
            if (target != null && _ai.Knows(target))
            {
                float dist = Vector3.Distance(target.transform.position, _bot.Position);
                SetMode("Chase", $"alvo: {target.nicknameSync.MyNick}, {dist:0} m");
                _ai.Engage(target, dist);
                return;
            }

            Perception per = _bot.Perception;
            if (_ai.UsesMemory && per.HasMemory && per.TimeSinceSeen < _bot.Profile.ChaseTime * 2f + 4f)
            {
                SetMode("Search", "última posição vista");
                if (!_bot.Navigator.HasPath || Vector3.Distance(_searchGoal, per.LastSeenPosition) > 3f)
                {
                    _searchGoal = per.LastSeenPosition;
                    if (!_bot.Navigator.SetDestination(_searchGoal))
                        per.Forget();
                }
                if (_bot.Navigator.Arrived(1.5f) || _bot.Navigator.Failed)
                    per.Forget(); // chegou e não achou: volta a caçar
                else
                {
                    _bot.Navigator.Tick(true);
                    _bot.LookAlongMovement();
                }
                return;
            }

            if (_ai.Idle())
            {
                SetMode("Special", _ai.IdleReason);
                return;
            }

            SetMode("Hunt", null);
            if (!_bot.Navigator.HasPath || _bot.Navigator.Failed)
            {
                if (_bot.Navigator.Failed && Time.time >= _nextFailLog)
                {
                    _nextFailLog = Time.time + 5f;
                    _bot.DebugLog($"[{_aiRole}] caminho falhou: {_bot.Navigator.FailReason ?? "sem rota"} (sala: {Navigator.RoomAt(_bot.Position)?.Name.ToString() ?? "nenhuma"})");
                }
                _bot.PickRoamDestination();
            }
            _bot.Navigator.Tick(_ai.SprintWhileHunting);
            _bot.LookAlongMovement();
        }

        private void SetMode(string mode, string why)
        {
            if (mode == _mode)
                return;
            if (mode != "Chase")
                _ai.LeaveChase();
            if (mode == "Chase" || _mode == "Chase")
                _bot.Navigator.Clear();
            _bot.DebugLog($"[{_aiRole}] {(_mode == "" ? "-" : _mode)} -> {mode}{(why != null ? " (" + why + ")" : "")}");
            _mode = mode;
        }
    }
}
