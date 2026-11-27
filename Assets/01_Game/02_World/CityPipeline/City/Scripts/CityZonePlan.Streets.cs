using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public enum OrganicStreetKind
    {
        Arterial,
        Ring,
        Coast,
        Link,
        Major,
        Minor
    }

    public sealed class OrganicStreet
    {
        public Vector2[] Points;
        public OrganicStreetKind Kind;
        public bool Bridge;
    }

    public sealed class OrganicBlock
    {
        public Vector2[] Outline;
        public Vector2 Center;
        public CityZoneKind Zone;
        public float AreaHectares;
    }

    public sealed class OrganicStreetNet
    {
        public List<OrganicStreet> Streets = new();
        public List<OrganicBlock> Blocks = new();
    }

    public sealed partial class CityZonePlan
    {
        private const float MinStreetMeters = 60f;
        private const float UnitStep = 1.41421356f;

        /// <summary>Organic street network of the plan: arterials, rings, a coast road, locals and blocks.</summary>
        public OrganicStreetNet BuildStreets(int seed)
        {
            var net = new OrganicStreetNet();
            if (_zone == null || _shaped == null)
                return net;
            var rng = new System.Random(seed);
            var arterials = ArterialRoads();
            var coast = CoastalRoads();
            var rings = RingRoads();
            var field = DirectionField(rng);
            var majorsFrom = new List<List<Vector2>>(arterials);
            majorsFrom.AddRange(coast);
            majorsFrom.AddRange(rings);
            LocalStreets(field, majorsFrom, rng, out var majors, out var minors);
            var links = TieIn(coast, Join(arterials, rings));
            for (var pass = 0; pass < 2; pass++)
            {
                var street = RasterLines(Join(Join(majors, minors), Join(Join(rings, coast),
                    Join(arterials, links))), 1);
                majors = ConnectEnds(majors, street);
                minors = ConnectEnds(minors, street);
            }

            var everything = Join(Join(majors, minors), Join(Join(rings, coast), Join(arterials, links)));
            for (var i = 0; i < majors.Count; i++)
                net.Streets.Add(Street(majors[i], OrganicStreetKind.Major));
            for (var i = 0; i < minors.Count; i++)
                net.Streets.Add(Street(minors[i], OrganicStreetKind.Minor));
            AddKind(net, rings, OrganicStreetKind.Ring);
            AddKind(net, coast, OrganicStreetKind.Coast);
            AddKind(net, links, OrganicStreetKind.Link);
            AddKind(net, arterials, OrganicStreetKind.Arterial);
            BuildBlocks(net, everything);
            net.Streets = DropDoubledRuns(net.Streets);
            SnapEnds(net.Streets);
            net.Streets = SplitBridges(net.Streets);
            return net;
        }

        private static OrganicStreet Street(List<Vector2> points, OrganicStreetKind kind) =>
            new() { Points = points.ToArray(), Kind = kind };

        private static void AddKind(OrganicStreetNet net, List<List<Vector2>> lines, OrganicStreetKind kind)
        {
            for (var i = 0; i < lines.Count; i++)
                net.Streets.Add(Street(lines[i], kind));
        }

        private static List<List<Vector2>> Join(List<List<Vector2>> a, List<List<Vector2>> b)
        {
            var joined = new List<List<Vector2>>(a.Count + b.Count);
            joined.AddRange(a);
            joined.AddRange(b);
            return joined;
        }

        private List<List<Vector2>> ArterialRoads()
        {
            var core = LocalCell(_ground.CellCenterXZ(_coreX, _coreZ));
            var tree = LeastCostTree(core, null);
            var goals = new List<int> { LocalCell(_highway) };
            var inside = 0;
            for (var i = 0; i < _inside.Length; i++)
                if (_inside[i] && !_water[i])
                    inside++;
            if (inside == 0)
                return new List<List<Vector2>>();
            var coreWorld = CellWorld(core % _cols, core / _cols);
            for (var a = 1; a < _arterials.Length; a++)
                goals.Add(FarthestOnBearing(coreWorld, _arterials[a]));
            goals.AddRange(BridgeGoals(core, tree.Dist));
            var roads = new List<List<Vector2>>();
            var used = new bool[_inside.Length];
            for (var g = 0; g < goals.Count; g++)
            {
                var points = BranchTo(tree.Prev, goals[g], used);
                if (points.Count > 1)
                    roads.Add(Curve(points, 3));
            }

            return roads;
        }

        private int FarthestOnBearing(Vector2 core, float angle)
        {
            var best = -1;
            var bestReach = -1f;
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (!_inside[i] || _water[i])
                    continue;
                var point = CellWorld(lx, lz);
                var dx = point.x - core.x;
                var dz = point.y - core.y;
                if (Mathf.Abs(Mathf.Repeat(Mathf.Atan2(dz, dx) - angle + Mathf.PI, TwoPi) - Mathf.PI) >= 0.08f)
                    continue;
                var reach = dx * dx + dz * dz;
                if (reach <= bestReach)
                    continue;
                bestReach = reach;
                best = i;
            }

            return best < 0 ? LocalCell(core) : best;
        }

        /// <summary>Shore road: least-cost path along the dry band 20-70 m from the sea, through reserve too.</summary>
        private List<List<Vector2>> CoastalRoads()
        {
            var sea = new bool[_inside.Length];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
                sea[lz * _cols + lx] = IsSeaLocal(lx, lz);
            var seaDistance = DistanceTo(sea);
            var townDistance = DistanceTo(_inside);
            var band = new bool[_inside.Length];
            var bandCells = 0;
            for (var i = 0; i < band.Length; i++)
            {
                band[i] = townDistance[i] < 150f && !_water[i] &&
                          seaDistance[i] > 20f && seaDistance[i] < 70f;
                if (band[i])
                    bandCells++;
            }

            var roads = new List<List<Vector2>>();
            if (bandCells * _cell < 200f)
                return roads;
            var left = (bool[])band.Clone();
            for (var stretch = 0; stretch < 12; stretch++)
            {
                var start = First(left);
                if (start < 0 || Count(left) * _cell < 200f)
                    break;
                var ends = new List<int>();
                var tree = default((float[] Dist, int[] Prev));
                for (var sweep = 0; sweep < 2; sweep++)
                {
                    tree = LeastCostTree(start, left);
                    var far = FarthestReachable(tree.Dist, start);
                    ends.Add(start);
                    start = far;
                }

                var cells = PathTo(tree.Prev, start);
                if (ends.Count != 2 || cells.Count < 2 || cells.Count * _cell < 200f)
                {
                    for (var i = 0; i < left.Length; i++)
                        left[i] &= !(tree.Dist[i] < float.PositiveInfinity);
                    continue;
                }

                // R184n: a shore road frees only its corridor, so the bays and headlands off it get their own stretch.
                ClearCorridor(left, cells, 60f);
                roads.Add(Curve(cells, 3));
            }

            return roads;
        }

        private int FarthestReachable(float[] distance, int fromCell)
        {
            var from = CellWorld(fromCell % _cols, fromCell / _cols);
            var best = fromCell;
            var reach = -1f;
            for (var i = 0; i < distance.Length; i++)
            {
                if (float.IsPositiveInfinity(distance[i]))
                    continue;
                var point = CellWorld(i % _cols, i / _cols);
                var d = (point - from).sqrMagnitude;
                if (d <= reach)
                    continue;
                reach = d;
                best = i;
            }

            return best;
        }

        private static int First(bool[] mask)
        {
            for (var i = 0; i < mask.Length; i++)
                if (mask[i])
                    return i;
            return -1;
        }

        private static int Count(bool[] mask)
        {
            var count = 0;
            for (var i = 0; i < mask.Length; i++)
                if (mask[i])
                    count++;
            return count;
        }

        private (float[] Dist, int[] Prev) LeastCostTree(int start, bool[] allow)
        {
            var count = _inside.Length;
            var dist = new float[count];
            var prev = new int[count];
            for (var i = 0; i < count; i++)
            {
                dist[i] = float.PositiveInfinity;
                prev[i] = -1;
            }

            dist[start] = 0f;
            var queue = new MinHeap(count);
            queue.Push(start, 0f);
            while (queue.TryPop(out var cell, out var d))
            {
                if (d > dist[cell])
                    continue;
                var lz = cell / _cols;
                var lx = cell - lz * _cols;
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;
                    var nx = lx + dx;
                    var nz = lz + dz;
                    if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows)
                        continue;
                    var next = nz * _cols + nx;
                    if (allow != null && !allow[next])
                        continue;
                    var nd = d + StepCost(cell, next, dx == 0 || dz == 0 ? 1f : UnitStep);
                    if (nd >= dist[next])
                        continue;
                    dist[next] = nd;
                    prev[next] = cell;
                    queue.Push(next, nd);
                }
            }

            return (dist, prev);
        }

        /// <summary>Unity's mscorlib has no PriorityQueue; a plain binary heap is all Dijkstra needs.</summary>
        private sealed class MinHeap
        {
            private readonly int[] _cells;
            private readonly float[] _keys;
            private int _count;

            public MinHeap(int capacity)
            {
                _cells = new int[capacity + 1];
                _keys = new float[capacity + 1];
            }

            public void Push(int cell, float key)
            {
                var at = _count++;
                while (at > 0)
                {
                    var parent = (at - 1) / 2;
                    if (_keys[parent] <= key)
                        break;
                    _cells[at] = _cells[parent];
                    _keys[at] = _keys[parent];
                    at = parent;
                }

                _cells[at] = cell;
                _keys[at] = key;
            }

            public bool TryPop(out int cell, out float key)
            {
                cell = 0;
                key = 0f;
                if (_count == 0)
                    return false;
                cell = _cells[0];
                key = _keys[0];
                var lastCell = _cells[--_count];
                var lastKey = _keys[_count];
                var at = 0;
                while (true)
                {
                    var child = at * 2 + 1;
                    if (child >= _count)
                        break;
                    if (child + 1 < _count && _keys[child + 1] < _keys[child])
                        child++;
                    if (_keys[child] >= lastKey)
                        break;
                    _cells[at] = _cells[child];
                    _keys[at] = _keys[child];
                    at = child;
                }

                _cells[at] = lastCell;
                _keys[at] = lastKey;
                return true;
            }
        }

        private float StepCost(int from, int to, float length)
        {
            var nz = to / _cols;
            var nx = to - nz * _cols;
            if (IsSeaLocal(nx, nz) && !IsBridgeCell(nx, nz))
                return float.PositiveInfinity;
            var fz = from / _cols;
            var fx = from - fz * _cols;
            var rise = Mathf.Abs(ShapedAt(nx, nz) - ShapedAt(fx, fz)) / (length * _cell);
            var cost = length * (1f + Mathf.Pow(rise / 0.07f, 4f));
            if (_water[to])
                return cost * 25f;
            if (_zone[to] == CityZoneKind.Outside)
                return cost * 4f;
            if (_zone[to] == CityZoneKind.Reserve)
                return cost * 2f;
            return cost;
        }

        private List<Vector2> PathTo(int[] prev, int goal)
        {
            var cells = new List<int>();
            for (var i = goal; i >= 0; i = prev[i])
                cells.Add(i);
            var points = new List<Vector2>(cells.Count);
            for (var i = cells.Count - 1; i >= 0; i--)
                points.Add(CellWorld(cells[i] % _cols, cells[i] / _cols));
            return points;
        }

        /// <summary>Douglas-Peucker at one plan cell, then Chaikin passes; keeps the staircase out.</summary>
        private List<Vector2> Curve(List<Vector2> points, int passes)
        {
            var curve = Smooth(Simplify(points, 1.2f * _cell), passes);
            if (SmoothWetTrace != null)
                TraceSmoothWet(points, curve, "curve");
            return curve;
        }

        // P9 R73 probe (off when null): wet metres of each wet street, grid path vs smoothed line.
        public static List<string> SmoothWetTrace;

        private void TraceSmoothWet(List<Vector2> raw, List<Vector2> smooth, string source)
        {
            float before = WetMeters(raw, out var rawAt), after = WetMeters(smooth, out var at);
            if (after == 0f)
                at = rawAt;
            if (after > 0f || before > 0f)
                SmoothWetTrace.Add(FormattableString.Invariant($"{source} at={at.x:F0},{at.y:F0} raw={before:F0} smooth={after:F0}"));
        }

        private float WetMeters(List<Vector2> line, out Vector2 firstWet)
        {
            var wet = 0f;
            firstWet = default;
            for (var i = 1; i < line.Count; i++)
            {
                if (!SegmentWet(line[i - 1], line[i]))
                    continue;
                if (wet == 0f)
                    firstWet = (line[i - 1] + line[i]) * 0.5f;
                wet += Vector2.Distance(line[i - 1], line[i]);
            }
            return wet;
        }

        private static List<Vector2> Simplify(List<Vector2> points, float tolerance)
        {
            if (points.Count < 3)
                return new List<Vector2>(points);
            var keep = new bool[points.Count];
            keep[0] = true;
            keep[^1] = true;
            var ranges = new Stack<(int First, int Last)>();
            ranges.Push((0, points.Count - 1));
            while (ranges.Count > 0)
            {
                var (first, last) = ranges.Pop();
                var a = points[first];
                var b = points[last];
                var length = Mathf.Max(Vector2.Distance(a, b), 1e-4f);
                var far = -1;
                var reach = tolerance;
                for (var i = first + 1; i < last; i++)
                {
                    var p = points[i];
                    var d = Mathf.Abs((b.x - a.x) * (a.y - p.y) - (a.x - p.x) * (b.y - a.y)) / length;
                    if (d <= reach)
                        continue;
                    reach = d;
                    far = i;
                }

                if (far < 0)
                    continue;
                keep[far] = true;
                ranges.Push((first, far));
                ranges.Push((far, last));
            }

            var result = new List<Vector2>();
            for (var i = 0; i < points.Count; i++)
                if (keep[i])
                    result.Add(points[i]);
            return result;
        }

        private static List<Vector2> Smooth(List<Vector2> points, int passes)
        {
            for (var pass = 0; pass < passes; pass++)
            {
                if (points.Count < 3)
                    return points;
                var smooth = new List<Vector2>(points.Count * 2) { points[0] };
                for (var i = 1; i < points.Count; i++)
                {
                    var a = points[i - 1];
                    var b = points[i];
                    smooth.Add(a * 0.75f + b * 0.25f);
                    smooth.Add(a * 0.25f + b * 0.75f);
                }

                smooth.Add(points[^1]);
                points = smooth;
            }

            return points;
        }

        /// <summary>Cells under the streets, sampled every half cell, diagonals closed.</summary>
        private bool[] RasterLines(List<List<Vector2>> lines, int scale)
        {
            var width = _cols * scale;
            var mask = new bool[width * _rows * scale];
            for (var l = 0; l < lines.Count; l++)
            {
                var line = lines[l];
                var lastX = -1;
                var lastZ = -1;
                for (var s = 1; s < line.Count; s++)
                {
                    var a = line[s - 1];
                    var b = line[s];
                    var steps = Mathf.Max(1, (int)(2f * scale * Vector2.Distance(a, b) / _cell));
                    for (var k = 0; k <= steps; k++)
                    {
                        var p = Vector2.Lerp(a, b, k / (float)steps);
                        CellOfFine(p, scale, out var z, out var x);
                        if (lastX >= 0 && lastZ != z && lastX != x)
                            mask[lastZ * width + x] = true;
                        mask[z * width + x] = true;
                        lastX = x;
                        lastZ = z;
                    }
                }
            }

            return mask;
        }

        private void CellOfFine(Vector2 point, int scale, out int z, out int x)
        {
            var fx = Mathf.FloorToInt(((point.x - _ground.OriginXZ.x) / _cell - _x0) * scale);
            var fz = Mathf.FloorToInt(((point.y - _ground.OriginXZ.y) / _cell - _z0) * scale);
            x = Mathf.Clamp(fx, 0, _cols * scale - 1);
            z = Mathf.Clamp(fz, 0, _rows * scale - 1);
        }

        private int LocalCell(Vector2 point)
        {
            var lx = Mathf.Clamp(Mathf.FloorToInt((point.x - _ground.OriginXZ.x) / _cell) - _x0, 0, _cols - 1);
            var lz = Mathf.Clamp(Mathf.FloorToInt((point.y - _ground.OriginXZ.y) / _cell) - _z0, 0, _rows - 1);
            return lz * _cols + lx;
        }

        private Vector2 CellWorld(int lx, int lz) => _ground.CellCenterXZ(_x0 + lx, _z0 + lz);

        private float ShapedAt(int lx, int lz) => _shaped.WorldHeights[WorldIndex(lz * _cols + lx)];

        private bool IsSeaLocal(int lx, int lz) => IsSeaWater(_x0 + lx, _z0 + lz);
    }
}
