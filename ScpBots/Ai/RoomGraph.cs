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
