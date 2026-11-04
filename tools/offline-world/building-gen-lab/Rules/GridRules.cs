using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>Room ownership grid rules.</summary>
    public static class GridRules
    {
        public static IEnumerable<IPlanRule> All()
        {
            yield return new Rule("grid_fully_owned",
                "Every RoomAt cell holds a valid room index, and the grid is exactly Width x Depth.",
                CheckFullyOwned);
            yield return new Rule("room_has_cells",
                "Every room owns at least one cell; a room with no cells is not a room.", CheckRoomHasCells);
            yield return new Rule("room_contiguous",
                "Each room's owned cells form one 4-connected group.", CheckContiguous);
            yield return new Rule("room_min_size",
                "Non-Stairwell rooms meet the configured MinTiles and MinTileSide; unknown configs are reported.",
                CheckMinSize);
            yield return new Rule("required_rooms_present",
                "Each template RequiredRooms type reaches MinCount rooms across the whole building.",
                CheckRequiredRooms);
            yield return new Rule("required_adjacency_honoured",
                "Every Required adjacency rule between types present on a level has a shared cell edge there.",
                CheckRequiredAdjacency);
            yield return new Rule("forbidden_adjacency_honoured",
                "An Avoid adjacency rule flags any shared cell edge between the two declared types.",
                CheckForbiddenAdjacency);
        }

        private static void CheckFullyOwned(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;
                if (level.RoomAt.GetLength(0) != level.Width || level.RoomAt.GetLength(1) != level.Depth)
                {
                    Report.Add(plan, into, "grid_fully_owned", level.Level,
                        "grid=" + level.RoomAt.GetLength(0) + "x" + level.RoomAt.GetLength(1) +
                        " expected=" + level.Width + "x" + level.Depth);
                    continue;
                }

                var bad = new List<(int ix, int iz)>();
                for (var ix = 0; ix < level.Width; ix++)
                for (var iz = 0; iz < level.Depth; iz++)
                {
                    var owner = level.RoomAt[ix, iz];
                    if (owner < 0 || owner >= level.Rooms.Count)
                        bad.Add((ix, iz));
                }

                if (bad.Count > 0)
                    Report.Add(plan, into, "grid_fully_owned", level.Level,
                        bad.Count + "/" + (level.Width * level.Depth) + " cells are not owned by a valid room",
                        bad);
            }
        }

        private static void CheckRoomHasCells(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;
                for (var i = 0; i < level.Rooms.Count; i++)
                {
                    var owned = PlanQuery.OwnedCells(level, i);
                    if (owned.Count == 0)
                        Report.Add(plan, into, "room_has_cells", level.Level,
                            "room " + i + " (" + level.Rooms[i].Type + ") owns no cells");
                }
            }
        }

        private static void CheckContiguous(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;
                for (var i = 0; i < level.Rooms.Count; i++)
                {
                    var owned = PlanQuery.OwnedCells(level, i);
                    if (owned.Count <= 1)
                        continue;

                    var reached = Flood(owned);
                    if (reached.Count == owned.Count)
                        continue;

                    var missed = new List<(int ix, int iz)>();
                    foreach (var cell in owned)
                        if (!reached.Contains(cell))
                            missed.Add(cell);
                    Report.Add(plan, into, "room_contiguous", level.Level,
                        "room " + i + " (" + level.Rooms[i].Type + ") owns " + owned.Count +
                        " cells in more than one group; unreached from its first cell: " + missed.Count,
                        missed);
                }
            }
        }

        private static HashSet<(int ix, int iz)> Flood(List<(int ix, int iz)> cells)
        {
            var inRoom = new HashSet<(int ix, int iz)>(cells);
            var reached = new HashSet<(int ix, int iz)> { cells[0] };
            var queue = new Queue<(int ix, int iz)>();
            queue.Enqueue(cells[0]);
            while (queue.Count > 0)
            {
                var (ix, iz) = queue.Dequeue();
                foreach (var (nx, nz) in PlanQuery.Neighbours(ix, iz))
                {
                    if (!inRoom.Contains((nx, nz)) || !reached.Add((nx, nz)))
                        continue;
                    queue.Enqueue((nx, nz));
                }
            }

            return reached;
        }

        private static void CheckMinSize(PlanView plan, List<Violation> into)
        {
            foreach (var level in plan.Levels)
            {
                if (!PlanQuery.HasInterior(level))
                    continue;
                for (var i = 0; i < level.Rooms.Count; i++)
                {
                    var room = level.Rooms[i];
                    if (string.Equals(room.Type, "Stairwell", StringComparison.Ordinal))
                        continue;
                    if (!plan.RoomConfigs.TryGetValue(room.Type, out var config))
                    {
                        Report.Add(plan, into, "room_min_size", level.Level,
                            "room " + i + " type " + room.Type + " has no config entry");
                        continue;
                    }

                    var owned = PlanQuery.OwnedCells(level, i);
                    if (config.MinTiles > 0 && owned.Count < config.MinTiles)
                        Report.Add(plan, into, "room_min_size", level.Level,
                            "room " + i + " (" + room.Type + ") owns " + owned.Count +
                            " cells < configured MinTiles=" + config.MinTiles, owned);

                    var (minX, minZ, maxX, maxZ) = Bounds(owned);
                    var side = Math.Min(maxX - minX + 1, maxZ - minZ + 1);
                    if (config.MinTileSide > 0 && side < config.MinTileSide)
                        Report.Add(plan, into, "room_min_size", level.Level,
                            "room " + i + " (" + room.Type + ") owned bbox short side " + side +
                            " < configured MinTileSide=" + config.MinTileSide, owned);
                }
            }
        }

        private static void CheckRequiredRooms(PlanView plan, List<Violation> into)
        {
            if (plan.RequiredRooms.Count == 0)
                return;

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var level in plan.Levels)
            foreach (var room in level.Rooms)
            {
                counts.TryGetValue(room.Type, out var count);
                counts[room.Type] = count + 1;
            }

            foreach (var required in plan.RequiredRooms)
            {
                counts.TryGetValue(required.Type, out var found);
                if (found >= required.MinCount)
                    continue;
                Report.Add(plan, into, "required_rooms_present", -1,
                    "required " + required.Type + " x" + required.MinCount + " but building has " + found);
            }
        }

        private static void CheckRequiredAdjacency(PlanView plan, List<Violation> into)
        {
            foreach (var entry in Adjacency(plan, "Required"))
            {
                foreach (var level in plan.Levels)
                {
                    if (!PlanQuery.HasInterior(level))
                        continue;
                    var a = PlanQuery.RoomsOfType(level, entry.a);
                    var b = PlanQuery.RoomsOfType(level, entry.b);
                    if (a.Count == 0 || b.Count == 0)
                        continue;
                    if (AnyPairSharesEdge(level, a, b, out _))
                        continue;
                    Report.Add(plan, into, "required_adjacency_honoured", level.Level,
                        entry.a + "|" + entry.b + " Required: both types exist but no shared cell edge");
                }
            }
        }

        private static void CheckForbiddenAdjacency(PlanView plan, List<Violation> into)
        {
            foreach (var entry in Adjacency(plan, "Avoid"))
            {
                foreach (var level in plan.Levels)
                {
                    if (!PlanQuery.HasInterior(level))
                        continue;
                    var a = PlanQuery.RoomsOfType(level, entry.a);
                    var b = PlanQuery.RoomsOfType(level, entry.b);
                    foreach (var roomA in a)
                    foreach (var roomB in b)
                    {
                        if (!PlanQuery.RoomsShareEdge(level, roomA, roomB, out var edge))
                            continue;
                        Report.AddEdge(plan, into, "forbidden_adjacency_honoured", level.Level,
                            entry.a + "|" + entry.b + " Avoid: room " + roomA + " touches room " + roomB,
                            edge, new[] { (edge.Ax, edge.Az), (edge.Bx, edge.Bz) });
                    }
                }
            }
        }

        private static (int minX, int minZ, int maxX, int maxZ) Bounds(List<(int ix, int iz)> cells)
        {
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = int.MinValue;
            var maxZ = int.MinValue;
            foreach (var (ix, iz) in cells)
            {
                if (ix < minX) minX = ix;
                if (ix > maxX) maxX = ix;
                if (iz < minZ) minZ = iz;
                if (iz > maxZ) maxZ = iz;
            }

            return (minX, minZ, maxX, maxZ);
        }

        private static bool AnyPairSharesEdge(LevelView level, List<int> a, List<int> b, out Edge found)
        {
            foreach (var roomA in a)
            foreach (var roomB in b)
                if (PlanQuery.RoomsShareEdge(level, roomA, roomB, out found))
                    return true;
            found = default;
            return false;
        }

        private static List<(string a, string b)> Adjacency(PlanView plan, string kind)
        {
            var list = new List<(string a, string b)>();
            foreach (var raw in plan.AdjacencyRules)
            {
                var parts = raw.Split('|');
                if (parts.Length != 3)
                    continue;
                if (!string.Equals(parts[2], kind, StringComparison.OrdinalIgnoreCase))
                    continue;
                list.Add((parts[0], parts[1]));
            }

            return list;
        }
    }
}
