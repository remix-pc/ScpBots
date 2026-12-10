using System;
using System.Collections.Generic;
using System.Linq;
using Logger = LabApi.Features.Console.Logger;
using LabApi.Features.Wrappers;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using ScpBots.Core;
using UnityEngine;
using Random = UnityEngine.Random;

namespace ScpBots.Ai
{
    public enum BotState
    {
        Idle,
        Roam,
        Loot,
        Engage,
        Chase,
        Heal,
        Flee,
        Evacuate,
        Escape,
        Follow,
        Detain,
        Escort,
        Candy,
        Upgrade914,
    }

    /// <summary>
    /// Cérebro de um bot. Componente no GameObject do dummy: roda todo frame no Update do Unity.
    /// Decide o estado ~10x por segundo e aplica movimento/mira/tiro a cada frame.
    /// </summary>
    public sealed class BotController : MonoBehaviour
    {
        private const float DecideInterval = 0.1f;

        private PlayerRoleBase _lastRole;
        private float _nextDecide;
        private float _nextErrorLog;
        private readonly Queue<Room> _recentRooms = new Queue<Room>();

        // cura
        private ushort _healSerial;
        private float _healStartAt;
        private float _healEndAt;
        private bool _healStarted;
        private float _nextHealAllowed;

        private float _fleeUntil;
        private float _retreatUntil;

        // descontaminação da LCZ
        private bool _avoidLcz;
        private float _nextEvacuatePick;

        // fuga pela Surface
        private float _escapeRetryAt;
        private int _escapeFails;
        private float _nextEscapePick;

        // seguir quem algemou
        private float _nextFollowRepath;

        // escolta
        private float _escortRetryAt;
        private int _escortFails;
        private float _nextEscortPick;

        public ReferenceHub Hub { get; private set; }
        public Player Player { get; private set; }
        public BotDifficulty Difficulty { get; private set; }
        public DifficultyProfile Profile { get; private set; }
        public BotState State { get; private set; } = BotState.Idle;

        public Perception Perception { get; private set; }
        public Navigator Navigator { get; private set; }
        public Combat Combat { get; private set; }
        public Looting Looting { get; private set; }
        public Detaining Detaining { get; private set; }
        public Grenades Grenades { get; private set; }
        public Consumables Consumables { get; private set; }
        public Candy Candy { get; private set; }
        public Scp914Use Scp914 { get; private set; }
        public ScpBrain ScpBrain { get; private set; }

        public FirstPersonMovementModule Fpc => Hub != null && Hub.roleManager.CurrentRole is IFpcRole fpc ? fpc.FpcModule : null;
        public Vector3 Position => Fpc?.Position ?? transform.position;
        public Vector3 EyePosition => Hub.PlayerCameraReference.position;

        public void Init(ReferenceHub hub, BotDifficulty difficulty)
        {
            Hub = hub;
            Player = Player.Get(hub);
            Perception = new Perception(this);
            Navigator = new Navigator(this);
            Combat = new Combat(this);
            Looting = new Looting(this);
            Detaining = new Detaining(this);
            Grenades = new Grenades(this);
            Consumables = new Consumables(this);
            Candy = new Candy(this);
            Scp914 = new Scp914Use(this);
            ScpBrain = new ScpBrain(this);
            SetDifficulty(difficulty);
        }

        public void SetDifficulty(BotDifficulty difficulty)
        {
            Difficulty = difficulty;
            Profile = DifficultyProfile.For(difficulty);
        }

        private void OnDestroy() => BotManager.Unregister(Hub);

        private void Update()
        {
            if (Hub == null)
                return;
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                if (Time.time >= _nextErrorLog)
                {
                    _nextErrorLog = Time.time + 10f;
                    Logger.Error($"ScpBots: erro no bot {Hub.nicknameSync.MyNick}: {e}");
                }
            }
        }

        private void Tick()
        {
            if (Player == null)
                Player = Player.Get(Hub);

            PlayerRoleBase role = Hub.roleManager.CurrentRole;
            if (role != _lastRole)
            {
                _lastRole = role;
                OnRespawned();
            }

            if (!Hub.IsAlive() || Fpc == null || !Teams.IsCombatant(Hub))
            {
                State = BotState.Idle;
                return;
            }

            Perception.Update();

            // Bot SCP: cérebro próprio (caçar, perseguir, habilidades). Nada de loot, cura, fuga ou granadas.
            if (Hub.GetTeam() == Team.SCPs)
            {
                State = BotState.Idle;
                ScpBrain.Tick();
                return;
            }

            if (Time.time >= _nextDecide)
            {
                _nextDecide = Time.time + DecideInterval;
                Decide();
            }

            Act();
        }

        private void OnRespawned()
        {
            Perception.Reset();
            Navigator.Clear();
            Looting.Reset();
            Detaining.Reset();
            Grenades.Abort();
            Combat.StopMicro();
            Consumables.Cancel();
            Combat.StopJailbird();
            Combat.StopDisruptor();
            Candy.Reset();
            Scp914.Reset();
            ScpBrain.Reset();
            _healSerial = 0;
            _recentRooms.Clear();
            State = BotState.Idle;
        }

        // ---------------------------------------------------------------- decisão

        private void Decide()
        {
            // Algemado: só segue quem algemou (o jogo já impede atirar, pegar e usar itens).
            if (Player.IsDisarmed)
            {
                if (State != BotState.Follow)
                    Enter(BotState.Follow);
                return;
            }

            bool armed = Combat.IsArmed;
            bool enemyVisible = Perception.TargetVisible && Perception.Target != null;

            // Descontaminação da LCZ chegando: sair da zona vem antes de quase tudo.
            float untilDecon = LczTimer.SecondsUntilDecontamination();
            _avoidLcz = untilDecon <= Plugin.Instance.Config.LczEvacuateSeconds;
            bool inLcz = _avoidLcz && IsInLcz(Position);
            bool panic = inLcz && untilDecon <= Plugin.Instance.Config.LczPanicSeconds;

            if (State == BotState.Heal && _healSerial != 0)
            {
                if (enemyVisible || panic)
                    CancelHeal();
                else
                    return;
            }

            // Dentro/esperando elevador: só um inimigo à vista interrompe a viagem.
            if (!enemyVisible && Navigator.UsingElevator && (State == BotState.Roam || State == BotState.Chase || State == BotState.Flee
                                                             || State == BotState.Evacuate || State == BotState.Escape || State == BotState.Escort))
                return;

            BotState next;
            if (panic || (inLcz && !(enemyVisible && armed)))
                next = BotState.Evacuate; // em pânico ignora inimigos; antes disso só luta se for atacado/estiver armado
            else if (Time.time < _retreatUntil)
                next = BotState.Flee; // recuo pedido (ex.: depois de jogar o SCP-018)
            else if (enemyVisible)
            {
                if (armed && Detaining.CanDetain(Perception.Target))
                    next = BotState.Detain; // inimigo sem arma na mão: algema em vez de atirar
                else
                    next = armed ? BotState.Engage : BotState.Flee;
                if (!armed)
                    _fleeUntil = Time.time + 4f;
            }
            else if (Perception.HasMemory && armed && Perception.TimeSinceSeen < Profile.ChaseTime
                     && !(_avoidLcz && IsInLcz(Perception.LastSeenPosition)))
                next = BotState.Chase;
            else if ((!armed && Time.time < _fleeUntil) || (Consumables.BusyWithHat && State == BotState.Flee)) // invisível: continua fugindo
                next = BotState.Flee;
            else if (ShouldHeal())
                next = BotState.Heal;
            else if (WantsToEscort())
                next = BotState.Escort;
            else if (Scp914.InProgress)
                next = BotState.Upgrade914; // cartão já largado na máquina: termina o processo antes de lotear
            else if (State == BotState.Loot && Looting.Target != null)
                next = BotState.Loot;
            else
            {
                // Quem pode escapar (Class-D/Cientista) só desvia para itens bem perto; o resto pega tudo que achar.
                bool escape = WantsToEscape();
                bool loot = Looting.FindTarget()
                            && (!escape || Vector3.Distance(Looting.Target.Position, Position) <= Plugin.Instance.Config.EscapeLootDistance
                                || (Navigator.NeedsKeycard && Looting.KeycardRank(Looting.Target.Type) > 0)); // o cartão que falta para passar
                // SCP-330: quem vai fugir só desvia se o pote estiver bem perto.
                bool candy = !loot && Candy.WantsCandy(_avoidLcz, escape ? 25f : 60f);
                bool upgrade = !loot && !candy && Scp914.Wants(_avoidLcz, escape ? 40f : 80f);
                next = loot ? BotState.Loot : candy ? BotState.Candy : upgrade ? BotState.Upgrade914 : escape ? BotState.Escape : BotState.Roam;
            }

            if (next != State)
                Enter(next);
        }

        /// <summary>Motivo resumido de uma troca decidida no Decide (só para o log de debug).</summary>
        private string DecideWhy(BotState next)
        {
            switch (next)
            {
                case BotState.Engage:
                case BotState.Detain:
                case BotState.Flee when Perception.TargetVisible:
                    return Perception.Target != null ? $" (alvo: {Perception.Target.nicknameSync.MyNick})" : "";
                case BotState.Loot:
                    return Looting.Target != null ? $" (item: {Looting.Target.Type}, {Vector3.Distance(Looting.Target.Position, Position):0} m)" : "";
                case BotState.Roam when State == BotState.Escape || Time.time < _escapeRetryAt:
                    return Time.time < _escapeRetryAt ? $" (fuga em espera {(_escapeRetryAt - Time.time):0} s)" : "";
                case BotState.Evacuate:
                    return $" (descontaminação em {LczTimer.SecondsUntilDecontamination():0} s)";
                default:
                    return "";
            }
        }

        /// <summary>Log de debug com o nome do bot (só com debug: true).</summary>
        public void DebugLog(string message)
        {
            if (Plugin.Instance.Config.Debug)
                Logger.Debug($"ScpBots: {Hub.nicknameSync.MyNick} {message}", true);
        }

        private void Enter(BotState next, string why = null)
        {
            if (Consumables.BusyWithGramophone)
                Consumables.Cancel(); // o gramofone é só para momentos calmos
            if (State == BotState.Loot && next != BotState.Loot)
                Looting.Abort();
            if (State == BotState.Heal && next != BotState.Heal)
                CancelHeal();
            if (next != BotState.Engage)
            {
                Combat.StopMicro();
                Combat.StopJailbird();
                Combat.StopDisruptor();
            }
            if (next != BotState.Engage && next != BotState.Chase && next != BotState.Flee)
                Grenades.Abort();
            if (next != BotState.Engage && next != BotState.Flee && next != BotState.Escape && next != BotState.Evacuate && next != BotState.Roam)
                Consumables.Cancel();

            switch (next)
            {
                case BotState.Chase:
                    Navigator.SetDestination(Perception.LastSeenPosition);
                    break;
                case BotState.Flee:
                    PickFleeDestination();
                    break;
                case BotState.Evacuate:
                    _nextEvacuatePick = 0f;
                    Navigator.Clear();
                    break;
                case BotState.Escape:
                case BotState.Escort:
                case BotState.Candy:
                case BotState.Upgrade914:
                    Navigator.Clear();
                    break;
                case BotState.Detain:
                    Navigator.Clear();
                    Detaining.Reset();
                    break;
                case BotState.Roam:
                    Navigator.Clear();
                    break;
            }

            if (Plugin.Instance.Config.Debug)
                Logger.Debug($"ScpBots: {Hub.nicknameSync.MyNick} {State} -> {next}{(why != null ? " (" + why + ")" : DecideWhy(next))}", true);
            State = next;
        }

        // ---------------------------------------------------------------- ações por frame

        private void Act()
        {
            switch (State)
            {
                case BotState.Engage:
                    if (Consumables.BusyWithHat)
                        Consumables.Cancel(); // vai lutar: tira o SCP-268 (atirar acabaria com a invisibilidade de qualquer jeito)
                    if (Consumables.Busy || Consumables.ConsiderCombat())
                    {
                        // SCP-500/Adrenalina na mão: recua de lado olhando o inimigo enquanto usa.
                        Consumables.Tick();
                        if (Perception.Target != null)
                        {
                            Vector3 away = Navigator.Flat(Position - ChestOf(Perception.Target)).normalized;
                            Navigator.MoveDirection(away + Vector3.Cross(Vector3.up, away) * 0.5f, false);
                            LookAt(ChestOf(Perception.Target), Profile.TurnSpeed);
                        }
                    }
                    else if (Grenades.Busy)
                        Grenades.Tick();
                    else if (Perception.Target != null && !Grenades.Consider(Perception.Target, visible: true))
                        Combat.Engage(Perception.Target);
                    break;

                case BotState.Chase:
                    // Inimigo sumiu atrás de cobertura: boa hora para uma HE na última posição vista.
                    if (Grenades.Busy || Grenades.Consider(Perception.Target, visible: false))
                    {
                        Grenades.Tick();
                        break;
                    }
                    Combat.EnsureWeaponEquipped();
                    if (!Navigator.Tick(true) || Navigator.Arrived())
                    {
                        Perception.Forget();
                        Navigator.Clear();
                    }
                    LookAt(Perception.LastSeenPosition, Profile.TurnSpeed * 0.7f);
                    break;

                case BotState.Flee:
                    if (Grenades.Busy || Grenades.ConsiderFleeThrow(Perception.Target))
                    {
                        Grenades.Tick(); // SCP-2176 no perseguidor (para por ~1 s para jogar)
                        break;
                    }
                    if (Consumables.Busy || Consumables.ConsiderFog() || Consumables.ConsiderStealth() || Consumables.ConsiderFlee())
                        Consumables.Tick(); // usa correndo
                    if (!Navigator.Tick(true))
                        PickFleeDestination();
                    LookAlongMovement();
                    break;

                case BotState.Evacuate:
                    if (Consumables.Busy || Consumables.ConsiderTravel())
                        Consumables.Tick(); // SCP-207 correndo para o checkpoint
                    else
                        Combat.EnsureWeaponEquipped();
                    if ((!Navigator.HasPath || Navigator.Failed) && Time.time >= _nextEvacuatePick)
                    {
                        _nextEvacuatePick = Time.time + 1f;
                        PickEvacuationDestination();
                    }
                    Navigator.Tick(true);
                    LookAlongMovement();
                    break;

                case BotState.Escape:
                    TickEscape();
                    break;

                case BotState.Follow:
                    TickFollow();
                    break;

                case BotState.Detain:
                    if (Perception.Target != null && !Detaining.Tick(Perception.Target))
                        Enter(BotState.Engage); // fugiu ou o jogo recusou: volta a atirar
                    break;

                case BotState.Escort:
                    TickEscort();
                    break;

                case BotState.Candy:
                    Combat.EnsureWeaponEquipped();
                    if (!Candy.Tick())
                        Enter(BotState.Roam, "SCP-330: " + Candy.LastResult);
                    break;

                case BotState.Upgrade914:
                    Combat.EnsureWeaponEquipped();
                    if (!Scp914.Tick())
                        Enter(BotState.Roam, "SCP-914: " + Scp914.LastResult);
                    break;

                case BotState.Loot:
                    if (!Looting.Tick())
                        Enter(BotState.Roam);
                    break;

                case BotState.Heal:
                    TickHeal();
                    break;

                case BotState.Roam:
                    if (Consumables.Busy || Consumables.ConsiderIdle() || Consumables.ConsiderGramophone())
                        Consumables.Tick(); // SCP-1853 ou gramofone (SCP-1576) patrulhando
                    else
                    {
                        Combat.EnsureWeaponEquipped();
                        Combat.IdleReload();
                    }
                    if (!Navigator.HasPath || Navigator.Failed)
                        PickRoamDestination();
                    Navigator.Tick(false);
                    LookAlongMovement();
                    break;

                default:
                    Navigator.Stop();
                    break;
            }
        }

        public void PickRoamDestination()
        {
            Room here = Navigator.RoomAt(Position);
            if (here != null)
            {
                _recentRooms.Enqueue(here);
                while (_recentRooms.Count > 5)
                    _recentRooms.Dequeue();
            }

            // Na maioria das vezes patrulha a zona atual; às vezes troca de zona (de elevador ou checkpoint).
            MapGeneration.FacilityZone zone = here != null ? here.Zone : MapGeneration.FacilityZone.None;
            bool sameZone = zone != MapGeneration.FacilityZone.None && Random.value < 0.7f;
            List<Room> candidates = Room.List
                .Where(r => Navigator.IsRoamable(r) && r != here && !_recentRooms.Contains(r) && (!sameZone || r.Zone == zone)
                            && !(_avoidLcz && r.Zone == MapGeneration.FacilityZone.LightContainment))
                .ToList();

            for (int attempt = 0; attempt < 6 && candidates.Count > 0; attempt++)
            {
                Room room = candidates[Random.Range(0, candidates.Count)];
                candidates.Remove(room);
                if (Navigator.SetDestination(room.Position))
                    return;
            }

            // Nada alcançável: anda um pouco numa direção aleatória.
            Vector3 dir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
            Navigator.SetDestination(Position + dir * 6f);
        }

        // ---------------------------------------------------------------- algemado

        /// <summary>
        /// Segue quem algemou (Player.DisarmedBy), como um jogador cooperando: fica a ~2 m, corre se ficar para trás,
        /// usa o caminho por salas/elevadores quando perde a pessoa de vista. Se quem algemou levar o bot até a zona
        /// de fuga, o próprio jogo faz a troca (Class-D algemado vira MTF, Cientista algemado vira Chaos).
        /// Algemado pelo admin (sem dono) ou dono morto/sumido: fica parado.
        /// </summary>
        private void TickFollow()
        {
            Player captor = Player.DisarmedBy;
            if (captor == null || captor.IsDestroyed || !captor.IsAlive || !(captor.ReferenceHub.roleManager.CurrentRole is IFpcRole))
            {
                Navigator.Stop();
                return;
            }

            ReferenceHub hub = captor.ReferenceHub;
            Vector3 target = ChestOf(hub);
            float dist = Navigator.Flat(target - Position).magnitude;
            LookAt(hub.PlayerCameraReference.position, Profile.TurnSpeed * 0.6f);

            if (dist <= 2f && Mathf.Abs(target.y - Position.y) < 2f)
            {
                Navigator.Clear();
                Navigator.Stop();
                return;
            }

            bool sprint = dist > 5f;
            bool sameRoom = Navigator.RoomAt(Position) == Navigator.RoomAt(target);
            if (dist < 10f && sameRoom && Perception.HasLineOfSight(EyePosition, hub.PlayerCameraReference.position))
            {
                // Perto e à vista: anda direto (também entra junto no elevador).
                Navigator.Clear();
                Navigator.MoveTowards(target, sprint);
                return;
            }

            // Longe ou fora de vista: caminho por salas, recalculado quando a pessoa se afasta do destino.
            if (Time.time >= _nextFollowRepath && (!Navigator.HasPath || Navigator.Failed || Navigator.Flat(Navigator.Destination - target).magnitude > 3f))
            {
                _nextFollowRepath = Time.time + 1f;
                Navigator.SetDestination(target);
            }
            Navigator.Tick(sprint);
        }

        // ---------------------------------------------------------------- fuga pela Surface

        /// <summary>Class-D e Cientista sem algemas fogem (viram Chaos/MTF), como um jogador faria.</summary>
        private bool WantsToEscape()
        {
            if (!Plugin.Instance.Config.TryEscape || Time.time < _escapeRetryAt || Player.IsDisarmed)
                return false;
            RoleTypeId role = Hub.GetRoleId();
            return role == RoleTypeId.ClassD || role == RoleTypeId.Scientist;
        }

        /// <summary>
        /// O jogo checa a fuga de todo jogador a cada frame (Escape.EscapeZones, na Surface); basta o bot entrar na zona.
        /// Fora da Surface: vai até a porta de elevador de portão mais perto da zona de fuga (o RoomGraph monta a rota).
        /// Na Surface: anda direto até o centro da zona. Depois de 3 falhas (portão trancado, sem cartão...) desiste por 60 s.
        /// </summary>
        private void TickEscape()
        {
            if (Consumables.Busy || Consumables.ConsiderTravel())
                Consumables.Tick(); // SCP-207 para chegar mais rápido ao portão
            else
                Combat.EnsureWeaponEquipped();
            if (!Navigator.HasPath || Navigator.Failed)
            {
                if (Navigator.Failed)
                {
                    string reason = Navigator.FailReason ?? "caminho falhou";
                    bool keycard = Navigator.FailedForKeycard;
                    Navigator.Clear();
                    if (keycard)
                    {
                        // Sem cartão para o checkpoint/portão: refazer a rota só bate na mesma porta.
                        // Sai para procurar cartão (o loot busca cartões a até 45 m) e tenta a fuga de novo logo.
                        _escapeFails = 0;
                        _escapeRetryAt = Time.time + 20f;
                        Enter(BotState.Roam, reason + "; procurando cartão");
                        return;
                    }
                    if (++_escapeFails >= 5)
                    {
                        _escapeFails = 0;
                        _escapeRetryAt = Time.time + Random.Range(40f, 70f);
                        Enter(BotState.Roam, reason + "; 5 falhas");
                        return;
                    }
                    _nextEscapePick = Time.time + Random.Range(0.5f, 2f); // bots em bando não recalculam juntos
                }
                if (Time.time >= _nextEscapePick)
                {
                    _nextEscapePick = Time.time + 1f;
                    if (!PickEscapeDestination())
                    {
                        _escapeRetryAt = Time.time + Random.Range(40f, 70f);
                        Enter(BotState.Roam, "sem rota até o portão (" + (Navigator.FailReason ?? "elevador/porta bloqueada") + ")");
                        return;
                    }
                }
            }
            Navigator.Tick(true);
            LookAlongMovement();
        }

        // ---------------------------------------------------------------- escolta de prisioneiros

        private bool WantsToEscort()
        {
            return Plugin.Instance.Config.EscortPrisoners && Time.time >= _escortRetryAt && Detaining.Prisoners().Count > 0;
        }

        /// <summary>
        /// Leva os prisioneiros até a zona de fuga (mesma rota da fuga: portão → Surface → zona).
        /// Lá, o jogo troca o prisioneiro de time (Class-D algemado → MTF, Cientista algemado → Chaos).
        /// Anda em vez de correr e espera quando o prisioneiro mais perto fica a mais de 8 m.
        /// </summary>
        private void TickEscort()
        {
            List<Player> prisoners = Detaining.Prisoners();
            if (prisoners.Count == 0)
            {
                Enter(BotState.Roam);
                return;
            }
            Combat.EnsureWeaponEquipped();
            Combat.IdleReload();

            Player closest = prisoners.OrderBy(p => Vector3.Distance(p.Position, Position)).First();
            if (Vector3.Distance(closest.Position, Position) > 8f)
            {
                Navigator.Stop();
                LookAt(closest.Camera.position, Profile.TurnSpeed * 0.6f);
                return;
            }

            if (!Navigator.HasPath || Navigator.Failed)
            {
                if (Navigator.Failed)
                {
                    Navigator.Clear();
                    if (++_escortFails >= 3)
                    {
                        _escortFails = 0;
                        _escortRetryAt = Time.time + 60f;
                        Enter(BotState.Roam);
                        return;
                    }
                }
                if (Time.time >= _nextEscortPick)
                {
                    _nextEscortPick = Time.time + 1f;
                    if (!PickEscapeDestination())
                    {
                        _escortRetryAt = Time.time + 60f;
                        Enter(BotState.Roam);
                        return;
                    }
                }
            }
            Navigator.Tick(false);
            LookAlongMovement();
        }

        private bool PickEscapeDestination()
        {
            Vector3 pos = Position;
            if (Escape.EscapeZones.Count == 0)
                return false;
            Bounds zone = Escape.EscapeZones.OrderBy(z => Vector3.Distance(z.center, pos)).First();

            Room here = Navigator.RoomAt(pos);
            if (here != null && here.Zone == MapGeneration.FacilityZone.Surface)
            {
                Vector3 target = zone.center;
                target.y = pos.y;
                return Navigator.SetDestination(target);
            }

            // Portas de andar na Surface (elevadores dos portões A/B), da mais perto da zona de fuga para a mais longe.
            var gates = new List<Vector3>();
            foreach (Interactables.Interobjects.ElevatorChamber chamber in Interactables.Interobjects.ElevatorChamber.AllChambers)
            {
                if (chamber == null)
                    continue;
                foreach (Interactables.Interobjects.ElevatorDoor door in chamber.FloorDoors)
                {
                    Room r = RoomGraph.RoomOf(door);
                    if (r != null && r.Zone == MapGeneration.FacilityZone.Surface)
                        gates.Add(door.transform.position);
                }
            }
            foreach (Vector3 gate in gates.OrderBy(g => Vector3.Distance(g, zone.center)))
            {
                if (Navigator.SetDestination(gate))
                    return true;
            }
            return false;
        }

        private static bool IsInLcz(Vector3 pos)
        {
            Room room = Navigator.RoomAt(pos);
            return room != null && room.Zone == MapGeneration.FacilityZone.LightContainment;
        }

        /// <summary>
        /// Sai da LCZ: tenta as salas de fora da LCZ ligadas a elevadores que partem da LCZ (os checkpoints A/B),
        /// a partir da mais próxima. O RoomGraph monta o caminho até o elevador e a viagem.
        /// </summary>
        private void PickEvacuationDestination()
        {
            Vector3 pos = Position;
            var exits = new List<KeyValuePair<float, Room>>();
            foreach (Interactables.Interobjects.ElevatorChamber chamber in Interactables.Interobjects.ElevatorChamber.AllChambers)
            {
                if (chamber == null)
                    continue;
                Room lczSide = null;
                Vector3 lczDoor = Vector3.zero;
                Room outside = null;
                foreach (Interactables.Interobjects.ElevatorDoor door in chamber.FloorDoors)
                {
                    Room r = RoomGraph.RoomOf(door);
                    if (r == null)
                        continue;
                    if (r.Zone == MapGeneration.FacilityZone.LightContainment)
                    {
                        lczSide = r;
                        lczDoor = door.transform.position;
                    }
                    else
                    {
                        outside = r;
                    }
                }
                if (lczSide != null && outside != null)
                    exits.Add(new KeyValuePair<float, Room>(Vector3.Distance(pos, lczDoor), outside));
            }

            foreach (KeyValuePair<float, Room> exit in exits.OrderBy(e => e.Key))
            {
                if (Navigator.SetDestination(exit.Value.Position))
                    return;
            }

            // Sem elevador conhecido/alcançável: qualquer sala fora da LCZ.
            foreach (Room room in Room.List.Where(r => Navigator.IsRoamable(r) && r.Zone != MapGeneration.FacilityZone.LightContainment)
                                           .OrderBy(r => Vector3.Distance(pos, r.Position)).Take(8))
            {
                if (Navigator.SetDestination(room.Position))
                    return;
            }
        }

        /// <summary>Foge por alguns segundos para longe da última posição do inimigo, mesmo armado.</summary>
        public void Retreat(float seconds)
        {
            _retreatUntil = Time.time + seconds;
            Enter(BotState.Flee);
        }

        private void PickFleeDestination()
        {
            Vector3 threat = Perception.LastSeenPosition;
            Room here = Navigator.RoomAt(Position);
            Room best = null;
            float bestDist = 0f;
            if (here != null)
            {
                foreach (Room r in here.AdjacentRooms)
                {
                    if (!Navigator.IsRoamable(r))
                        continue;
                    if (_avoidLcz && r.Zone == MapGeneration.FacilityZone.LightContainment && here.Zone != MapGeneration.FacilityZone.LightContainment)
                        continue;
                    float d = Vector3.Distance(r.Position, threat);
                    if (d > bestDist)
                    {
                        bestDist = d;
                        best = r;
                    }
                }
            }

            if (best == null || !Navigator.SetDestination(best.Position))
            {
                Vector3 away = Navigator.Flat(Position - threat).normalized;
                Navigator.SetDestination(Position + away * 8f);
            }
        }

        // ---------------------------------------------------------------- cura

        public static bool IsMedical(ItemType t) => t == ItemType.Medkit || t == ItemType.Painkillers || t == ItemType.SCP500 || t == ItemType.Adrenaline;

        /// <summary>Itens para a cura parada (fora de combate). Adrenalina não cura: fica para combate/fuga.</summary>
        private static bool IsHealing(ItemType t) => t == ItemType.Medkit || t == ItemType.Painkillers || t == ItemType.SCP500;

        private bool ShouldHeal()
        {
            if (Time.time < _nextHealAllowed)
                return false;
            // Efeito grave (veneno, hemorragia, parada cardíaca...): SCP-500 na hora, com qualquer vida.
            if (Consumables.HasSeriousEffect(Player) && Player.Items.Any(i => i.Type == ItemType.SCP500 && i is UsableItem))
                return true;
            if (Player.Health >= Player.MaxHealth * Plugin.Instance.Config.HealBelowFraction)
                return false;
            return Player.Items.Any(i => IsHealing(i.Type) && i is UsableItem);
        }

        /// <summary>
        /// Medkit/Analgésicos primeiro; o SCP-500 é guardado para vida bem baixa, efeito grave ou quando é o único.
        /// </summary>
        private Item ChooseHealItem()
        {
            var items = Player.Items.Where(i => IsHealing(i.Type) && i is UsableItem).ToList();
            Item scp500 = items.FirstOrDefault(i => i.Type == ItemType.SCP500);
            bool critical = Player.Health < Player.MaxHealth * 0.35f || Consumables.HasSeriousEffect(Player);
            if (scp500 != null && (critical || items.Count == 1))
                return scp500;
            return items.Where(i => i.Type != ItemType.SCP500)
                        .OrderBy(i => i.Type == ItemType.Medkit ? 0 : 1)
                        .FirstOrDefault() ?? scp500;
        }

        private void TickHeal()
        {
            Navigator.Stop();

            if (_healSerial == 0)
            {
                Item item = ChooseHealItem();
                if (item == null)
                {
                    Enter(BotState.Roam);
                    return;
                }
                _healSerial = item.Serial;
                _healStarted = false;
                _healStartAt = Time.time + 0.6f; // tempo de sacar o item
                Hub.inventory.ServerSelectItem(item.Serial);
                return;
            }

            UsableItem usable = Player.Items.FirstOrDefault(i => i.Serial == _healSerial) as UsableItem;
            if (usable == null)
            {
                // Consumido (ou sumiu): terminou.
                _healSerial = 0;
                Combat.EnsureWeaponEquipped();
                if (!ShouldHeal())
                    Enter(BotState.Roam);
                return;
            }

            if (!_healStarted)
            {
                if (Time.time < _healStartAt)
                    return;
                if (Player.CurrentItem == null || Player.CurrentItem.Serial != _healSerial)
                    Hub.inventory.ServerSelectItem(_healSerial);
                usable.IsUsing = true;
                _healStarted = true;
                _healEndAt = Time.time + Mathf.Max(1f, usable.UseDuration) + 2f;
                return;
            }

            if (Time.time > _healEndAt)
            {
                // Não completou (cooldown, item bloqueado...): desiste por um tempo.
                _healSerial = 0;
                _nextHealAllowed = Time.time + 10f;
                Combat.EnsureWeaponEquipped();
                Enter(BotState.Roam);
            }
        }

        private void CancelHeal()
        {
            if (_healSerial != 0 && _healStarted && Player.Items.FirstOrDefault(i => i.Serial == _healSerial) is UsableItem usable && usable.IsUsing)
                usable.IsUsing = false;
            _healSerial = 0;
            _healStarted = false;
        }

        // ---------------------------------------------------------------- mira / movimento

        public void LookAt(Vector3 point, float degreesPerSecond)
        {
            FirstPersonMovementModule fpc = Fpc;
            if (fpc == null)
                return;
            Vector3 d = point - EyePosition;
            float flat = new Vector2(d.x, d.z).magnitude;
            if (flat < 0.01f && Mathf.Abs(d.y) < 0.01f)
                return;

            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Atan2(d.y, flat) * Mathf.Rad2Deg;
            float step = degreesPerSecond * Time.deltaTime;

            FpcMouseLook ml = fpc.MouseLook;
            ml.CurrentHorizontal = Mathf.MoveTowardsAngle(ml.CurrentHorizontal, yaw, step);
            ml.CurrentVertical = Mathf.MoveTowards(ml.CurrentVertical, pitch, step);
        }

        public void LookAlongMovement()
        {
            Vector3 dir = Navigator.LastMoveDirection;
            if (dir.sqrMagnitude < 0.01f)
                return;
            LookAt(EyePosition + dir * 5f, Profile.TurnSpeed * 0.5f);
        }

        public void Jump()
        {
            FirstPersonMovementModule fpc = Fpc;
            if (fpc != null && fpc.IsGrounded)
                fpc.Motor.JumpController.ForceJump(fpc.JumpSpeed);
        }

        public static Vector3 ChestOf(ReferenceHub hub)
        {
            if (hub.roleManager.CurrentRole is IFpcRole fpc)
                return fpc.FpcModule.Position + Vector3.up * 0.25f;
            return hub.transform.position;
        }
    }
}
