using System.Collections.Generic;
using System.Linq;
using Interactables.Interobjects;
using LabApi.Features.Wrappers;
using UnityEngine;
using ElevatorDoor = Interactables.Interobjects.ElevatorDoor;

namespace ScpBots.Ai
{
    /// <summary>Uma ligação entre duas salas: porta/passagem comum ou viagem de elevador.</summary>
    public sealed class RoomLink
    {
        public Room From;
        public Room To;
        public ElevatorChamber Chamber;     // null = ligação normal
        public ElevatorDoor FromDoor;
        public ElevatorDoor ToDoor;
        public int FromLevel;
        public int ToLevel;

        public bool IsElevator => Chamber != null;
    }

    /// <summary>
    /// Grafo de salas para o caminho dos bots: as salas vizinhas do LabAPI (Room.AdjacentRooms)
    /// mais as ligações por elevador (cada andar de um ElevatorChamber liga as salas das portas de andar).
    /// O A* de salas do LabAPI não conhece elevadores, por isso o Dijkstra é feito aqui.
    /// </summary>
    public static class RoomGraph
    {
        private const int ElevatorCost = 4;

        public static List<RoomLink> FindRoute(Room start, Room end, System.Func<Room, int> roomWeight, System.Func<ElevatorChamber, bool> elevatorAllowed)
        {
            var route = new List<RoomLink>();
            if (start == null || end == null || start == end)
                return route;

            Dictionary<Room, List<RoomLink>> elevators = BuildElevatorLinks(elevatorAllowed);

            var dist = new Dictionary<Room, int> { [start] = 0 };
            var prev = new Dictionary<Room, RoomLink>();
            var done = new HashSet<Room>();
            var open = new List<Room> { start };

            while (open.Count > 0)
            {
                // Lista linear: são poucas centenas de salas e isso só roda ao recalcular o caminho.
                int bi = 0;
                for (int i = 1; i < open.Count; i++)
                {
                    if (dist[open[i]] < dist[open[bi]])
                        bi = i;
                }
                Room room = open[bi];
                open.RemoveAt(bi);
                if (!done.Add(room))
                    continue;
                if (room == end)
                    break;

                int baseCost = dist[room];
                foreach (Room adj in room.AdjacentRooms)
                    Relax(room, new RoomLink { From = room, To = adj }, baseCost + roomWeight(adj));

                if (elevators.TryGetValue(room, out List<RoomLink> links))
                {
                    foreach (RoomLink link in links)
                        Relax(room, link, baseCost + ElevatorCost + roomWeight(link.To));
                }
            }

            if (!prev.ContainsKey(end))
                return route;
            for (Room r = end; r != start; r = prev[r].From)
                route.Insert(0, prev[r]);
            return route;

            void Relax(Room from, RoomLink link, int cost)
            {
                Room to = link.To;
                if (to == null || done.Contains(to))
                    return;
                if (!dist.TryGetValue(to, out int old) || cost < old)
                {
                    dist[to] = cost;
                    prev[to] = link;
                    open.Add(to);
                }
            }
        }

        private static Dictionary<Room, List<RoomLink>> BuildElevatorLinks(System.Func<ElevatorChamber, bool> allowed)
        {
            var map = new Dictionary<Room, List<RoomLink>>();
            foreach (ElevatorChamber chamber in ElevatorChamber.AllChambers)
            {
                if (chamber == null || !allowed(chamber))
                    continue;
                List<ElevatorDoor> doors = chamber.FloorDoors.ToList();
                for (int i = 0; i < doors.Count; i++)
                {
                    Room a = RoomOf(doors[i]);
                    if (a == null)
                        continue;
                    for (int j = 0; j < doors.Count; j++)
                    {
                        if (i == j)
                            continue;
                        Room b = RoomOf(doors[j]);
                        if (b == null || b == a)
                            continue;
                        if (!map.TryGetValue(a, out List<RoomLink> list))
                            map[a] = list = new List<RoomLink>();
                        list.Add(new RoomLink
                        {
                            From = a,
                            To = b,
                            Chamber = chamber,
                            FromDoor = doors[i],
                            ToDoor = doors[j],
                            FromLevel = i,
                            ToLevel = j,
                        });
                    }
                }
            }
            return map;
        }

        /// <summary>
        /// Elevador com os dois andares na MESMA sala (contenção do SCP-049/173, Nuke, sala de servidores): o grafo de
        /// salas não o enxerga como ligação, então o caminho pede o elevador quando precisa trocar de altura dentro da sala.
        /// Retorna a viagem do andar na altura fromY para o andar na altura toY, ou null.
        /// </summary>
        public static RoomLink InRoomElevator(Room room, Vector3 near, float toY, System.Func<ElevatorChamber, bool> allowed)
        {
            float fromY = near.y;
            foreach (ElevatorChamber chamber in ElevatorChamber.AllChambers)
            {
                if (chamber == null || !allowed(chamber))
                    continue;
                List<ElevatorDoor> doors = chamber.FloorDoors.ToList();
                int from = -1, to = -1;
                float bestFrom = 2.5f, bestTo = 2.5f;
                for (int i = 0; i < doors.Count; i++)
                {
                    // Sem sala conhecida (andar que o mapa não marca como sala): aceita elevador a até 30 m.
                    if (doors[i] == null || (room != null ? RoomOf(doors[i]) != room : Vector3.Distance(doors[i].transform.position, near) > 30f))
                        continue;
                    float y = doors[i].transform.position.y;
                    if (Mathf.Abs(y - fromY) < bestFrom)
                    {
                        bestFrom = Mathf.Abs(y - fromY);
                        from = i;
                    }
                    if (Mathf.Abs(y - toY) < bestTo)
                    {
                        bestTo = Mathf.Abs(y - toY);
                        to = i;
                    }
                }
                if (from >= 0 && to >= 0 && from != to)
                {
                    return new RoomLink
                    {
                        From = room, To = room, Chamber = chamber,
                        FromDoor = doors[from], ToDoor = doors[to], FromLevel = from, ToLevel = to,
                    };
                }
            }
            return null;
        }

        public static Room RoomOf(ElevatorDoor door)
        {
            if (door == null)
                return null;
            if (door.Rooms != null)
            {
                foreach (var id in door.Rooms)
                {
                    if (id != null)
                        return Room.Get(id);
                }
            }
            return Room.TryGetRoomAtPosition(door.transform.position, out Room room) ? room : null;
        }
    }
}
