using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // R143: a river cuts the dry block rows, so the bank the centre stands on is the only one the
    // spread can reach. The far bank grows from its own nearest dry block, and every far group is
    // kept only when a legal bridge joins it to the town; both bridge ends are grid street nodes.
    public static partial class CityStreetFirstLayout
    {
        private const float BridgeSpacingMeters = 150f;

        /// <summary>
        ///     Grow the grid outward from the centre by adjacency until the settlement class has its
        ///     blocks. Water, floodplain and steep cells stop growth in that direction; the other sides
        ///     carry on. Every accepted block shares a street edge with the block it grew from, so a
        ///     settlement is one built-up cluster rather than a scatter of islands.
        /// </summary>
        private static List<(int Ku, int Kv)> SelectBlocks(Surface surface,
            Vector2 center, Vector2 u, Vector2 v, float spacing, float half, int count, int demand,
            int rowMin, int rowMax, int colMin, int colMax, List<(Vector2 A, Vector2 B)> bridges)
        {
            var candidates = new HashSet<long>();
            var seedKu = 0;
            var seedKv = 0;
            var best = float.MaxValue;
            var seeded = false;
            for (var ku = -count; ku < count; ku++)
            for (var kv = -count; kv < count; kv++)
            {
                if (ku < colMin || ku > colMax || kv < rowMin || kv > rowMax)
                    continue;
                var centre = Center(center, u, v, spacing, ku, kv);
                if (!surface.InRegion(centre) || surface.StateAt(centre) != 1 ||
                    !surface.BlockClear(centre, u, v, half))
                    continue;
                candidates.Add(CellKey(ku, kv));
                var distance = (centre - center).sqrMagnitude;
                if (distance >= best || half < 9f ||
                    BlockHasWater(surface, centre, u, v, half) ||
                    BlockFlooded(surface, centre, u, v, half))
                    continue;
                best = distance;
                seedKu = ku;
                seedKv = kv;
                seeded = true;
            }

            var cells = new List<(int Ku, int Kv)>(demand);
            if (!seeded)
                return cells;
            var seen = new HashSet<long> { CellKey(seedKu, seedKv) };
            var queue = new Queue<(int Ku, int Kv)>();
            queue.Enqueue((seedKu, seedKv));
            GrowCells(cells, seen, queue, candidates, surface, center, u, v, spacing, half, demand);
            GrowFarBank(cells, seen, candidates, surface, Center(center, u, v, spacing, seedKu, seedKv),
                center, u, v, spacing, half, demand);
            PruneFarBanks(cells, surface, center, u, v, spacing, (seedKu, seedKv), bridges);
            InfillMissingBlocks(cells, surface, center, u, v, spacing, half);
            OpenUnbuildableHoles(cells, surface, center, u, v, spacing, half);
            TrimStubBlocks(cells, candidates, surface, center, u, v, spacing, half);
            // Infill and trim may re-add a cell the neighbour has already taken; the filler is a
            // convenience, not a claim on another settlement's ground.
            for (var i = cells.Count - 1; i >= 0; i--)
            {
                var at = Center(center, u, v, spacing, cells[i].Ku, cells[i].Kv);
                if (!surface.BlockClear(at, u, v, half))
                    cells.RemoveAt(i);
            }
            // Infill may grow a notch outside the roadside band; a village keeps its two rows.
            for (var i = cells.Count - 1; i >= 0; i--)
                if (cells[i].Ku < colMin || cells[i].Ku > colMax ||
                    cells[i].Kv < rowMin || cells[i].Kv > rowMax)
                    cells.RemoveAt(i);
            return cells;
        }

        private static void GrowCells(List<(int Ku, int Kv)> cells, HashSet<long> seen,
            Queue<(int Ku, int Kv)> queue, HashSet<long> candidates, Surface surface, Vector2 center,
            Vector2 u, Vector2 v, float spacing, float half, int demand)
        {
            while (queue.Count > 0 && cells.Count < demand)
            {
                var cell = queue.Dequeue();
                var centre = Center(center, u, v, spacing, cell.Ku, cell.Kv);
                if (!surface.BlockClear(centre, u, v, half) ||
                    BlockHasWater(surface, centre, u, v, half) ||
                    BlockFlooded(surface, centre, u, v, half))
                    continue;
                cells.Add(cell);
                for (var side = 0; side < 4; side++)
                {
                    var ku = cell.Ku + (side == 0 ? 1 : side == 1 ? -1 : 0);
                    var kv = cell.Kv + (side == 2 ? 1 : side == 3 ? -1 : 0);
                    var key = CellKey(ku, kv);
                    if (candidates.Contains(key) && seen.Add(key))
                        queue.Enqueue((ku, kv));
                }
            }
        }

        /// <summary>
        ///     The belt row between the banks is not a candidate, so adjacency alone never reaches the
        ///     far bank. Start from its nearest dry block and grow that bank in the same way.
        /// </summary>
        private static void GrowFarBank(List<(int Ku, int Kv)> cells, HashSet<long> seen,
            HashSet<long> candidates, Surface surface, Vector2 seedCentre, Vector2 center,
            Vector2 u, Vector2 v, float spacing, float half, int demand)
        {
            while (cells.Count < demand)
            {
                var best = float.MaxValue;
                var bestKey = 0L;
                foreach (var key in candidates)
                {
                    if (seen.Contains(key))
                        continue;
                    var at = Center(center, u, v, spacing, (int)(key >> 32), (int)key);
                    if (!CrossesRiver(surface, seedCentre, at))
                        continue;
                    var distance = (at - center).sqrMagnitude;
                    if (distance < best || (distance == best && key < bestKey))
                    {
                        best = distance;
                        bestKey = key;
                    }
                }

                if (bestKey == 0L)
                    return;
                seen.Add(bestKey);
                var ku = (int)(bestKey >> 32);
                var kv = (int)bestKey;
                if (!Buildable(surface, center, u, v, spacing, half, ku, kv))
                    continue;
                var queue = new Queue<(int Ku, int Kv)>();
                queue.Enqueue((ku, kv));
                GrowCells(cells, seen, queue, candidates, surface, center, u, v, spacing, half, demand);
            }
        }

        private static bool CrossesRiver(Surface surface, Vector2 a, Vector2 b)
        {
            var river = false;
            for (var s = 0; s <= 40; s++)
            {
                var cls = surface.ClassAtPoint(Vector2.Lerp(a, b, s / 40f));
                if (cls == WorldWaterClass.River)
                    river = true;
                else if (cls != WorldWaterClass.None)
                    return false;
            }

            return river;
        }

        /// <summary>
        ///     A block group that only a river separates from the centre bank is built only when a
        ///     legal bridge joins the two. The bridge runs from one grid node to another, crosses the
        ///     river in one run and lands on dry ground at both ends; a group without one goes.
        /// </summary>
        private static void PruneFarBanks(List<(int Ku, int Kv)> cells, Surface surface, Vector2 center,
            Vector2 u, Vector2 v, float spacing, (int Ku, int Kv) seed,
            List<(Vector2 A, Vector2 B)> bridges)
        {
            var group = GroupCells(cells);
            var seedId = group.TryGetValue(CellKey(seed.Ku, seed.Kv), out var id) ? id : -1;
            if (seedId < 0)
                return;
            // Nearest first, and to any group already joined: a second far bank bridges to the
            // first one, not across it to the centre bank.
            var joined = new HashSet<int> { seedId };
            while (NearestBridge(cells, group, joined, surface, center, u, v, spacing, out var groupId,
                       out var from, out var to))
            {
                joined.Add(groupId);
                bridges.Add((from, to));
            }

            for (var i = cells.Count - 1; i >= 0; i--)
                if (!joined.Contains(group[CellKey(cells[i].Ku, cells[i].Kv)]))
                    cells.RemoveAt(i);
        }

        private static bool NearestBridge(List<(int Ku, int Kv)> cells, Dictionary<long, int> group,
            HashSet<int> joined, Surface surface, Vector2 center, Vector2 u, Vector2 v, float spacing,
            out int groupId, out Vector2 from, out Vector2 to)
        {
            groupId = -1;
            from = to = default;
            var best = int.MaxValue;
            for (var i = 0; i < cells.Count; i++)
            {
                var a = cells[i];
                var far = group[CellKey(a.Ku, a.Kv)];
                if (joined.Contains(far))
                    continue;
                for (var j = 0; j < cells.Count; j++)
                {
                    var b = cells[j];
                    var distance = (a.Ku - b.Ku) * (a.Ku - b.Ku) + (a.Kv - b.Kv) * (a.Kv - b.Kv);
                    if (distance >= best || !joined.Contains(group[CellKey(b.Ku, b.Kv)]) ||
                        (a.Ku != b.Ku && a.Kv != b.Kv) ||
                        Mathf.Abs(a.Ku - b.Ku) + Mathf.Abs(a.Kv - b.Kv) < 2 ||
                        !TryBridge(surface, center, u, v, spacing, a, b, out var start, out var end))
                        continue;
                    best = distance;
                    groupId = far;
                    from = start;
                    to = end;
                }
            }

            return groupId >= 0;
        }

        private static Dictionary<long, int> GroupCells(List<(int Ku, int Kv)> cells)
        {
            var set = new HashSet<long>(cells.Count);
            for (var i = 0; i < cells.Count; i++)
                set.Add(CellKey(cells[i].Ku, cells[i].Kv));
            var group = new Dictionary<long, int>(cells.Count);
            var id = 0;
            for (var i = 0; i < cells.Count; i++)
            {
                var key = CellKey(cells[i].Ku, cells[i].Kv);
                if (group.ContainsKey(key))
                    continue;
                var queue = new Queue<(int Ku, int Kv)>();
                queue.Enqueue(cells[i]);
                group[key] = id;
                while (queue.Count > 0)
                {
                    var cell = queue.Dequeue();
                    for (var side = 0; side < 4; side++)
                    {
                        var next = CellKey(cell.Ku + (side == 0 ? 1 : side == 1 ? -1 : 0),
                            cell.Kv + (side == 2 ? 1 : side == 3 ? -1 : 0));
                        if (!set.Contains(next) || group.ContainsKey(next))
                            continue;
                        group[next] = id;
                        queue.Enqueue(((int)(next >> 32), (int)next));
                    }
                }

                id++;
            }

            return group;
        }

        private static bool TryBridge(Surface surface, Vector2 center, Vector2 u, Vector2 v, float spacing,
            (int Ku, int Kv) a, (int Ku, int Kv) b, out Vector2 from, out Vector2 to)
        {
            from = to = Vector2.zero;
            var best = float.MaxValue;
            var found = false;
            var ca = Corners(Center(center, u, v, spacing, a.Ku, a.Kv), u, v, spacing * 0.5f);
            var cb = Corners(Center(center, u, v, spacing, b.Ku, b.Kv), u, v, spacing * 0.5f);
            for (var i = 0; i < 4; i++)
            for (var j = 0; j < 4; j++)
            {
                var distance = Vector2.Distance(ca[i], cb[j]);
                if (distance >= best || !LegalBridge(surface, ca[i], cb[j]))
                    continue;
                best = distance;
                from = ca[i];
                to = cb[j];
                found = true;
            }

            return found;
        }

        /// <summary>
        ///     A wet run that starts after the first sample, ends before the last and is river only:
        ///     the span a bridge can legally carry. The dry gap may be wider than one block.
        /// </summary>
        private static bool LegalBridge(Surface surface, Vector2 a, Vector2 b)
        {
            if (!WetRun(surface, a, b, out var first, out var last, out var steps, out var runs, out var riverOnly))
                return false;
            if (runs != 1 || first == 0 || last == steps || !riverOnly)
                return false;
            return (last - first + 1) * Vector2.Distance(a, b) / steps <= BridgeMaxMeters;
        }

        private static bool WetRun(Surface surface, Vector2 a, Vector2 b, out int first, out int last,
            out int steps, out int runs, out bool riverOnly)
        {
            var run = Vector2.Distance(a, b);
            steps = Mathf.Max(1, Mathf.CeilToInt(run / CellMeters));
            first = -1;
            last = -1;
            runs = 0;
            riverOnly = true;
            var wasWet = false;
            for (var s = 0; s <= steps; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)steps);
                var wet = surface.IsWetAt(point);
                if (wet && !wasWet)
                    runs++;
                wasWet = wet;
                if (!wet)
                    continue;
                if (first < 0)
                    first = s;
                last = s;
                if (surface.ClassAtPoint(point) != WorldWaterClass.River ||
                    surface.HeightAt(point) < surface.SeaLevel)
                    riverOnly = false;
            }

            return first >= 0;
        }

        /// <summary>Emit the bridges PruneFarBanks found: one road per kept far group.</summary>
        private static void EmitRiverBridges(List<RoadPolyline> roads, List<(Vector2 A, Vector2 B)> bridges,
            ref int id)
        {
            for (var i = 0; i < bridges.Count; i++)
            {
                var road = new RoadPolyline
                {
                    id = id++, roadClass = RoadClass.Local, widthMeters = 6f, isOrganicRiverBridge = true
                };
                road.pointsXZ.Add(bridges[i].A);
                road.pointsXZ.Add(bridges[i].B);
                roads.Add(road);
            }
        }

        /// <summary>
        ///     A kit-piece town reaches its far bank the same way: the first piece there is allowed
        ///     only when a legal bridge joins one of its ports to a street node on the near bank.
        /// </summary>
        private static bool TryTownBridge(Surface surface, List<RoadPolyline> roads, Vector2 port,
            out Vector2 target)
        {
            target = port;
            var best = float.MaxValue;
            var found = false;
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                for (var i = 0; i < points.Count; i++)
                {
                    var distance = Vector2.Distance(port, points[i]);
                    if (distance >= best || distance > TownSeedConnectorMeters ||
                        !LegalBridge(surface, port, points[i]))
                        continue;
                    best = distance;
                    target = points[i];
                    found = true;
                }
            }

            return found;
        }

        private sealed partial class Surface
        {
            /// <summary>The river/lake belt, wet cells plus the dry bank setback, as a lot must see it.</summary>
            public bool BeltOverlaps(Rect rect, float margin) => CityRiverBelt.Overlaps(_plan, rect, margin);

            private List<int> Flood(int start, bool[] visited)
            {
                var component = new List<int>(64);
                var queue = new Queue<int>();
                queue.Enqueue(start);
                visited[start] = true;
                while (queue.Count > 0)
                {
                    var index = queue.Dequeue();
                    component.Add(index);
                    var x = index % Width;
                    var z = index / Width;
                    for (var dz = -1; dz <= 1; dz++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (Mathf.Abs(dx) + Mathf.Abs(dz) != 1)
                            continue;
                        var nx = x + dx;
                        var nz = z + dz;
                        if (!InBounds(nx, nz))
                            continue;
                        var next = Index(nx, nz);
                        if (visited[next] || State[next] == 0)
                            continue;
                        visited[next] = true;
                        queue.Enqueue(next);
                    }
                }

                return component;
            }
        }
    }
}
