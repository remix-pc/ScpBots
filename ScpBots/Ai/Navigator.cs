using System.Collections.Generic;
using System.Linq;
using Interactables.Interobjects;
using Interactables.Interobjects.DoorUtils;
using InventorySystem.Items;
using CheckpointDoor = Interactables.Interobjects.CheckpointDoor;
using LabApi.Features.Wrappers;
using MapGeneration;
using PlayerRoles.FirstPersonControl;
using RelativePositioning;
using UnityEngine;

namespace ScpBots.Ai
{
    /// <summary>
    /// Navegação: caminho sala→sala (RoomGraph: salas vizinhas + elevadores), passando pelas portas que ligam as salas
    /// e andando de elevador entre zonas. No trecho entre waypoints: anda reto com desvio por SphereCast,
    /// abre portas e detecta travamento.
    /// O movimento usa o próprio motor FPC do servidor: FpcMotor.ReceivedPosition recebe um ponto ~1 m à frente,
    /// como se fosse o pacote de posição de um cliente; o CharacterController cuida de colisão, degraus e gravidade.
    /// </summary>
    public sealed class Navigator
    {
        private const float WaypointReach = 0.7f;
        private const float StepAhead = 1.0f;
        private const float DoorInteractRange = 2.4f;
        private const float ElevatorTimeout = 45f;

        private sealed class Segment
        {
            public Vector3 Point;
            public Door Door;          // porta normal a abrir antes de passar
            public RoomLink Elevator;  // viagem de elevador
            public Room Via;           // sala atravessada para chegar a este ponto
        }

        private readonly BotController _bot;
        private readonly List<Segment> _segments = new List<Segment>();
        private readonly Dictionary<Door, float> _blockedDoors = new Dictionary<Door, float>();
        private readonly Dictionary<ElevatorChamber, float> _blockedElevators = new Dictionary<ElevatorChamber, float>();
        private int _index;

        private Vector3 _progressAnchor;
        private float _progressCheckAt;
        private int _stuckCount;
        private float _sidestepUntil;
        private Vector3 _sidestepDir;
        private float _nextDoorInteract;
        private Door _doorTrying;
        private int _doorTries;

        private Segment _elevatorSegment;
        private float _elevatorDeadline;
        private float _nextElevatorPress;

        public Navigator(BotController bot) => _bot = bot;

        public bool HasPath => _index < _segments.Count;
        public Vector3 Destination { get; private set; }
        public bool Failed { get; private set; }

        /// <summary>O bot está dentro (ou esperando) um elevador: não deve ser interrompido por loot/roam.</summary>
        public bool UsingElevator => HasPath && _segments[_index].Elevator != null;

        /// <summary>Direção em que o bot andou no último frame (para olhar para onde anda).</summary>
        public Vector3 LastMoveDirection { get; private set; }

        public void Clear()
        {
            _segments.Clear();
            _index = 0;
            Failed = false;
            _stuckCount = 0;
            _elevatorSegment = null;
        }

        public bool SetDestination(Vector3 destination)
        {
            Clear();
            Destination = destination;

            Room start = RoomAt(_bot.Position);
            Room end = RoomAt(destination);
            if (start != null && end != null && start != end)
            {
                List<RoomLink> route = RoomGraph.FindRoute(start, end, WeightFor, ElevatorAllowed);
                if (route.Count == 0)
                {
                    Failed = true;
                    return false;
                }

                foreach (RoomLink link in route)
                {
                    if (link.IsElevator)
                    {
                        _segments.Add(new Segment { Point = link.FromDoor.transform.position, Elevator = link, Via = link.From });
                        _segments.Add(new Segment { Point = link.ToDoor.transform.position });
                    }
                    else
                    {
                        Door door = SharedDoor(link.From, link.To);
                        Vector3 wp = door != null ? door.Position : (link.From.Position + link.To.Position) * 0.5f;
                        _segments.Add(new Segment { Point = wp, Door = door, Via = link.From });
                    }
                }
            }

            _segments.Add(new Segment { Point = destination, Via = end ?? start });
            InsertInRoomElevators();
            InsertRoomCenters();
            ResetProgress();
            return true;
        }

        private static readonly CachedLayerMask WallMask = new CachedLayerMask("Default");

        /// <summary>
        /// O caminho liga porta a porta em linha reta. Em sala de curva, T ou com obstáculo, essa reta atravessa a
        /// parede e o bot ficava empurrando a quina até desistir ("não sabem andar"). Quando a reta até o próximo
        /// ponto bate em parede, passa pelo centro da sala antes.
        /// </summary>
        private void InsertRoomCenters()
        {
            Vector3 prev = _bot.Position;
            for (int i = 0; i < _segments.Count; i++)
            {
                Segment seg = _segments[i];
                Room via = seg.Via;
                if (seg.Elevator == null && via != null && !via.IsDestroyed && Mathf.Abs(seg.Point.y - prev.y) < 2.5f
                    && WallBetween(prev, seg.Point))
                {
                    Vector3 center = via.Position;
                    center.y = prev.y;
                    if (Flat(center - prev).magnitude > 1f && Flat(center - seg.Point).magnitude > 1f)
                    {
                        _segments.Insert(i, new Segment { Point = center, Via = via });
                        prev = center;
                        i++;
                    }
                }
                prev = seg.Elevator != null ? seg.Elevator.ToDoor.transform.position : seg.Point;
                if (seg.Elevator != null)
                    i++; // o ponto seguinte é a saída do elevador
            }
        }

        private static bool WallBetween(Vector3 a, Vector3 b)
        {
            Vector3 up = Vector3.up * 0.6f;
            return Physics.Linecast(a + up, b + up, WallMask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// Onde o próximo ponto fica em outra altura dentro da mesma sala (ex.: contenção do 049/173, que tem um
        /// elevador interno), põe a viagem desse elevador antes. Sem isso o bot andava reto contra a parede.
        /// </summary>
        private void InsertInRoomElevators()
        {
            Vector3 prev = _bot.Position;
            for (int i = 0; i < _segments.Count; i++)
            {
                Segment seg = _segments[i];
                if (seg.Elevator != null)
                {
                    prev = seg.Elevator.ToDoor.transform.position;
                    i++; // o ponto seguinte é a saída do elevador
                    continue;
                }
                if (Mathf.Abs(seg.Point.y - prev.y) > 2.5f)
                {
                    RoomLink lift = RoomGraph.InRoomElevator(RoomAt(prev), prev, seg.Point.y, ElevatorAllowed);
                    if (lift != null)
                    {
                        _segments.Insert(i, new Segment { Point = lift.FromDoor.transform.position, Elevator = lift });
                        _segments.Insert(i + 1, new Segment { Point = lift.ToDoor.transform.position });
                        prev = lift.ToDoor.transform.position;
                        i++;
                        continue;
                    }
                }
                prev = seg.Point;
            }
        }

        public bool Arrived(float tolerance = 1.2f) => !HasPath || Flat(Destination - _bot.Position).magnitude <= tolerance;

        /// <summary>Segue o caminho. Retorna false quando não há caminho ou ele falhou.</summary>
        public bool Tick(bool sprint)
        {
            if (!HasPath)
            {
                Stop();
                return false;
            }

            Segment seg = _segments[_index];
            if (seg.Elevator != null)
                return TickElevator(seg, sprint);

            Vector3 pos = _bot.Position;
            if (Flat(seg.Point - pos).magnitude <= WaypointReach)
            {
                Advance();
                if (!HasPath)
                {
                    Stop();
                    return false;
                }
                seg = _segments[_index];
                if (seg.Elevator != null)
                    return TickElevator(seg, sprint);
            }

            // Porta fechada no caminho: tenta abrir (o jogo checa o cartão e os locks).
            // Além da porta entre as salas do trecho, vale qualquer porta fechada logo à frente: checkpoints e portões
            // ficam DENTRO de uma sala (não ligam duas salas), então nunca entravam no trecho e o bot travava neles.
            Door door = seg.Door;
            if (door == null || door.IsDestroyed || door.IsOpened || Flat(door.Position - pos).magnitude > DoorInteractRange)
                door = DoorAhead(pos, seg.Point) ?? door;
            if (door != null && !door.IsDestroyed && Flat(door.Position - pos).magnitude <= DoorInteractRange)
            {
                if (!door.IsOpened && !HandleClosedDoor(door))
                    return Fail(null); // HandleClosedDoor já deixou o motivo
                if (door.ExactState < 0.6f)
                {
                    // Espera a porta abrir; se nunca abrir, o detector de travamento desiste do caminho.
                    _bot.LookAt(door.Position + Vector3.up, _bot.Profile.TurnSpeed);
                    Stop();
                    CheckStuck();
                    return !Failed;
                }
            }

            MoveTowards(seg.Point, sprint);
            CheckStuck();
            return !Failed;
        }

        // ---------------------------------------------------------------- elevador

        /// <summary>
        /// Chega na porta do andar, chama o elevador, entra até o meio da cabine, aperta o painel e espera chegar.
        /// O jogo move os jogadores que estão dentro (OnWaypointMoved), então o bot só fica parado durante a viagem.
        /// Desiste (e evita esse elevador por 60 s) se travado, se as portas estiverem trancadas ou após 45 s.
        /// </summary>
        private bool TickElevator(Segment seg, bool sprint)
        {
            RoomLink link = seg.Elevator;
            ElevatorChamber chamber = link.Chamber;
            if (chamber == null || link.FromDoor == null || link.ToDoor == null)
                return Fail("elevador sumiu");

            if (_elevatorSegment != seg)
            {
                _elevatorSegment = seg;
                _elevatorDeadline = Time.time + ElevatorTimeout;
            }
            if (Time.time > _elevatorDeadline)
                return FailElevator(chamber, "elevador demorou demais");

            Vector3 pos = _bot.Position;
            Utils.RelativeBounds bounds = chamber.WorldspaceBounds;
            Vector3 center = bounds.Origin;

            if (bounds.Contains(pos))
            {
                // Chegou no andar de destino: sai em direção à porta do andar.
                if (chamber.IsReady && chamber.DestinationLevel == link.ToLevel)
                {
                    Advance();
                    return Tick(sprint);
                }

                if (chamber.IsReady && Flat(center - pos).magnitude > 0.5f)
                {
                    MoveTowards(center, false); // entra até o meio para a porta não fechar no bot
                    return true;
                }

                Stop();
                if (chamber.IsReadyForUserInput && chamber.DestinationLevel != link.ToLevel)
                    Press(chamber, link.ToLevel);
                return true;
            }

            // Fora da cabine: vai até a porta do andar.
            Vector3 doorPos = link.FromDoor.transform.position;
            if (Flat(doorPos - pos).magnitude > 2.5f)
            {
                MoveTowards(doorPos, sprint);
                CheckStuck();
                return !Failed;
            }

            if (link.FromDoor.ActiveLocks != 0 && !(chamber.IsReady && chamber.DestinationLevel == link.FromLevel))
                return FailElevator(chamber, "elevador trancado"); // trancado (descontaminação, nuke, admin...)

            if (chamber.IsReady && chamber.DestinationLevel == link.FromLevel)
            {
                MoveTowards(center, false);
                CheckStuck();
                return !Failed;
            }

            // Elevador em outro andar ou em movimento: chama e espera.
            Stop();
            _bot.LookAt(doorPos + Vector3.up, _bot.Profile.TurnSpeed);
            if (chamber.IsReadyForUserInput && chamber.DestinationLevel != link.FromLevel)
                Press(chamber, link.FromLevel);
            ResetProgress();
            return true;
        }

        private void Press(ElevatorChamber chamber, int level)
        {
            if (Time.time < _nextElevatorPress)
                return;
            _nextElevatorPress = Time.time + 1.5f;

            if (chamber.NextLevel == level)
            {
                ElevatorPanel panel = ElevatorPanel.AllPanels.FirstOrDefault(p => p != null && p.AssignedChamber == chamber);
                if (panel != null)
                {
                    // Mesmo caminho de um jogador apertando o botão: respeita locks e eventos do LabAPI.
                    chamber.ServerInteract(_bot.Hub, panel.ColliderId);
                    return;
                }
            }
            if (chamber.DestinationDoor != null && chamber.DestinationDoor.ActiveLocks == 0)
                chamber.ServerSetDestination(level, false);
        }

        private bool FailElevator(ElevatorChamber chamber, string reason)
        {
            if (chamber != null)
                _blockedElevators[chamber] = Time.time + 60f;
            return Fail(reason);
        }

        private bool ElevatorAllowed(ElevatorChamber chamber)
        {
            if (_blockedElevators.TryGetValue(chamber, out float until) && Time.time < until)
                return false;
            return chamber.ActiveLocksAllDoors == 0;
        }

        // ---------------------------------------------------------------- movimento

        /// <summary>Anda numa direção (combate: strafe, recuo, aproximação) sem caminho.</summary>
        public void MoveDirection(Vector3 direction, bool sprint)
        {
            direction = Flat(direction);
            if (direction.sqrMagnitude < 0.0001f)
            {
                Stop();
                return;
            }
            Apply(Avoid(direction.normalized), sprint, 0f);
        }

        public void MoveTowards(Vector3 target, bool sprint)
        {
            Vector3 dir = Flat(target - _bot.Position);
            if (dir.sqrMagnitude < 0.0004f)
            {
                Stop();
                return;
            }
            if (Time.time < _sidestepUntil)
                dir = _sidestepDir;
            Apply(Avoid(dir.normalized), sprint, target.y - _bot.Position.y);
        }

        public void Stop()
        {
            FirstPersonMovementModule fpc = _bot.Fpc;
            if (fpc == null)
                return;
            fpc.Motor.ReceivedPosition = new RelativePosition(fpc.Position);
            LastMoveDirection = Vector3.zero;
        }

        private void Apply(Vector3 dir, bool sprint, float dy)
        {
            FirstPersonMovementModule fpc = _bot.Fpc;
            if (fpc == null)
                return;
            fpc.CurrentMovementState = sprint ? PlayerMovementState.Sprinting : PlayerMovementState.Walking;
            Vector3 pos = fpc.Position;
            Vector3 goal = pos + dir * StepAhead;
            goal.y = pos.y + Mathf.Clamp(dy, -0.5f, 0.5f);
            fpc.Motor.ReceivedPosition = new RelativePosition(goal);
            LastMoveDirection = dir;
        }

        private Vector3 Avoid(Vector3 dir)
        {
            if (IsFree(dir))
                return dir;
            float[] angles = { 35f, -35f, 70f, -70f, 110f, -110f };
            foreach (float a in angles)
            {
                Vector3 d = Quaternion.Euler(0f, a, 0f) * dir;
                if (IsFree(d))
                    return d;
            }
            return dir;
        }

        private bool IsFree(Vector3 dir)
        {
            Vector3 origin = _bot.Position + Vector3.up * 0.2f;
            return !Physics.SphereCast(origin, 0.3f, dir, out RaycastHit hit, 0.7f, FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore)
                   || Mathf.Abs(hit.normal.y) > 0.6f; // chão/rampa não conta como obstáculo
        }

        // ---------------------------------------------------------------- portas, travamento

        private bool HandleClosedDoor(Door door)
        {
            if (_blockedDoors.TryGetValue(door, out float until) && Time.time < until)
            {
                // Bloqueada por falta de cartão, mas o bot pegou um que abre: tenta de novo.
                bool cardDoor = door.Base != null && door.Base.RequiredPermissions.RequiredPermissions != DoorPermissionFlags.None;
                if (!cardDoor || FindOpener(door.Base) == null)
                {
                    SetDoorFail(door, cardDoor && !CanPassNow(door.Base));
                    return false;
                }
                _blockedDoors.Remove(door);
            }
            if (!Plugin.Instance.Config.OpenDoors)
            {
                FailReason = "open_doors desligado";
                FailedForKeycard = false;
                return false;
            }

            if (_doorTrying != door)
            {
                _doorTrying = door;
                _doorTries = 0;
            }

            // O jogo só confere o cartão que está NA MÃO (DoorPermissionsPolicy usa inventory.CurInstance).
            // O bot anda com a arma na mão, então saca o cartão certo antes de interagir.
            DoorVariant dv = door.Base;
            if (dv.RequiredPermissions.RequiredPermissions != DoorPermissionFlags.None
                && !dv.RequiredPermissions.CheckPermissions(_bot.Hub, dv, out _))
            {
                ItemBase opener = FindOpener(dv);
                if (opener == null)
                {
                    // Sem cartão que abra: não adianta insistir. Avisa o loot para procurar um cartão melhor.
                    _blockedDoors[door] = Time.time + 45f;
                    NeedKeycardUntil = Time.time + 90f;
                    SetDoorFail(door, true);
                    return false;
                }
                _bot.Combat.HoldCurrentItem(2f);
                if (_bot.Hub.inventory.CurItem.SerialNumber != opener.ItemSerial)
                {
                    _bot.Hub.inventory.ServerSelectItem(opener.ItemSerial);
                    _nextDoorInteract = Mathf.Max(_nextDoorInteract, Time.time + 0.35f);
                    return true;
                }
            }

            if (Time.time >= _nextDoorInteract)
            {
                _nextDoorInteract = Time.time + 1.2f;
                _doorTries++;
                if (_doorTries > 3)
                {
                    _blockedDoors[door] = Time.time + 45f;
                    SetDoorFail(door, false);
                    return false;
                }
                door.Base.ServerInteract(_bot.Hub, 0);
            }
            return true;
        }

        /// <summary>Até quando o bot sabe que precisa de um cartão melhor (achou uma porta que nenhum cartão dele abre).</summary>
        public float NeedKeycardUntil { get; private set; }

        public bool NeedsKeycard => Time.time < NeedKeycardUntil;

        /// <summary>Item do inventário (cartão) que dá a permissão que a porta pede, ou null.</summary>
        private ItemBase FindOpener(DoorVariant dv)
        {
            foreach (ItemBase item in _bot.Hub.inventory.UserInventory.Items.Values)
            {
                if (item is IDoorPermissionProvider provider && dv.RequiredPermissions.CheckPermissions(provider, dv, out _))
                    return item;
            }
            return null;
        }

        private static readonly Dictionary<DoorVariant, CheckpointDoor> _subDoors = new Dictionary<DoorVariant, CheckpointDoor>();
        private static int _subDoorsSource = -1;

        /// <summary>
        /// Portas internas de um checkpoint (as folhas que o CheckpointDoor controla). Interagir com elas não abre o
        /// checkpoint: o certo é o próprio CheckpointDoor.
        /// </summary>
        private static bool IsCheckpointSubDoor(DoorVariant dv)
        {
            if (_subDoorsSource != DoorVariant.AllDoors.Count)
            {
                _subDoors.Clear();
                foreach (DoorVariant d in DoorVariant.AllDoors)
                {
                    if (d is CheckpointDoor cp && cp.SubDoors != null)
                        foreach (DoorVariant sub in cp.SubDoors)
                            if (sub != null)
                                _subDoors[sub] = cp;
                }
                _subDoorsSource = DoorVariant.AllDoors.Count;
            }
            return _subDoors.ContainsKey(dv);
        }

        /// <summary>
        /// Porta fechada logo à frente do bot (até DoorInteractRange, na direção do próximo ponto), de qualquer tipo
        /// menos elevador. Folha de checkpoint vira o próprio checkpoint.
        /// </summary>
        private Door DoorAhead(Vector3 pos, Vector3 toward)
        {
            Vector3 dir = Flat(toward - pos);
            if (dir.sqrMagnitude < 0.01f)
                return null;
            dir.Normalize();
            Room here = RoomAt(pos);
            IEnumerable<Door> doors = here != null ? here.Doors : Door.List;

            Door best = null;
            float bestDist = DoorInteractRange;
            foreach (Door d in doors)
            {
                if (d == null || d.Base == null || d.IsDestroyed || d is LabApi.Features.Wrappers.ElevatorDoor)
                    continue;
                Door target = d;
                IsCheckpointSubDoor(d.Base); // garante o cache
                if (_subDoors.TryGetValue(d.Base, out CheckpointDoor parent))
                    target = Door.Get(parent) ?? d;
                if (target.IsOpened)
                    continue;
                Vector3 to = Flat(d.Position - pos);
                float dist = to.magnitude;
                if (dist > bestDist || Mathf.Abs(d.Position.y - pos.y) > 2.5f)
                    continue;
                float along = Vector3.Dot(to, dir);
                float lateral = (to - dir * along).magnitude;
                if (dist > 1.2f && (along < 0.3f || lateral > 1.3f))
                    continue; // não está na linha do caminho (porta lateral por onde só passa)
                best = target;
                bestDist = dist;
            }
            return best;
        }

        private void Advance()
        {
            _index++;
            _doorTrying = null;
            _doorTries = 0;
            _elevatorSegment = null;
            ResetProgress();
        }

        /// <summary>Por que o último caminho falhou (para o log de debug e para a IA decidir o que fazer).</summary>
        public string FailReason { get; private set; }

        /// <summary>O último caminho falhou numa porta que nenhum cartão do bot abre.</summary>
        public bool FailedForKeycard { get; private set; }

        private bool CanPassNow(DoorVariant dv) => dv.RequiredPermissions.CheckPermissions(_bot.Hub, dv, out _);

        private void SetDoorFail(Door door, bool keycard)
        {
            string name = door.Base != null ? door.Base.name : "porta";
            FailReason = keycard ? $"sem cartão para {name}" : $"porta não abre: {name}";
            FailedForKeycard = keycard;
        }

        private bool Fail(string reason = null)
        {
            if (reason != null)
            {
                FailReason = reason;
                FailedForKeycard = false;
            }
            Failed = true;
            _segments.Clear();
            _index = 0;
            _elevatorSegment = null;
            Stop();
            return false;
        }

        private int _crowdCount;

        private void CheckStuck()
        {
            if (Time.time < _progressCheckAt)
                return;

            float moved = Flat(_bot.Position - _progressAnchor).magnitude;
            if (moved < 0.35f && BlockedByPlayer())
            {
                // Fila atrás de outro jogador (bots em bando numa porta ou corredor): desvia um pouco,
                // mas não conta como travado. Antes, o bando inteiro desistia do caminho junto.
                _sidestepDir = Quaternion.Euler(0f, Random.value < 0.5f ? 70f : -70f, 0f) * Flat(_bot.transform.forward);
                _sidestepUntil = Time.time + 0.4f;
                if (++_crowdCount >= 7)
                {
                    _crowdCount = 0;
                    Fail("bloqueado por outro jogador");
                }
            }
            else if (moved < 0.35f)
            {
                _stuckCount++;
                _bot.Jump();
                Vector3 toward = HasPath ? Flat(_segments[_index].Point - _bot.Position).normalized : _bot.transform.forward;
                _sidestepDir = Quaternion.Euler(0f, Random.value < 0.5f ? 90f : -90f, 0f) * toward;
                _sidestepUntil = Time.time + 0.5f;
                if (_stuckCount >= 4)
                {
                    _stuckCount = 0;
                    Fail("travado");
                }
            }
            else
            {
                _stuckCount = 0;
                _crowdCount = 0;
            }
            ResetProgress();
        }

        private void ResetProgress()
        {
            _progressAnchor = _bot.Position;
            _progressCheckAt = Time.time + Random.Range(1.1f, 1.6f); // aleatório: bots em bando não falham todos juntos
        }

        /// <summary>Outro jogador vivo colado na frente do bot (até 1,3 m, na direção do caminho).</summary>
        private bool BlockedByPlayer()
        {
            Vector3 pos = _bot.Position;
            Vector3 ahead = HasPath ? Flat(_segments[_index].Point - pos).normalized : Flat(_bot.transform.forward).normalized;
            foreach (Player p in Player.List)
            {
                if (p == null || p.ReferenceHub == _bot.Hub || !p.IsAlive)
                    continue;
                Vector3 to = Flat(p.Position - pos);
                if (to.magnitude < 1.3f && Mathf.Abs(p.Position.y - pos.y) < 1.5f && Vector3.Dot(to.normalized, ahead) > 0.3f)
                    return true;
            }
            return false;
        }

        private int WeightFor(Room room)
        {
            foreach (KeyValuePair<Door, float> kv in _blockedDoors)
            {
                if (Time.time < kv.Value && kv.Key.Rooms.Contains(room))
                    return 50;
            }
            return 1;
        }

        private static Door SharedDoor(Room a, Room b)
        {
            Door best = null;
            foreach (Door door in a.Doors)
            {
                if (door.IsDestroyed || door.Base == null || IsCheckpointSubDoor(door.Base))
                    continue;
                Room[] rooms = door.Rooms;
                if (rooms != null && rooms.Contains(b))
                {
                    if (!(door is LabApi.Features.Wrappers.ElevatorDoor))
                        return door;
                    best = door;
                }
            }
            return best;
        }

        public static Room RoomAt(Vector3 pos)
        {
            return Room.TryGetRoomAtPosition(pos, out Room room) ? room : null;
        }

        public static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        public static bool IsRoamable(Room room)
        {
            if (room == null || room.IsDestroyed)
                return false;
            FacilityZone z = room.Zone;
            return z == FacilityZone.LightContainment || z == FacilityZone.HeavyContainment
                || z == FacilityZone.Entrance || z == FacilityZone.Surface;
        }
    }
}
