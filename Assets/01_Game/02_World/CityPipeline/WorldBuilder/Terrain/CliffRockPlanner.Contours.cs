// CliffRockPlanner contours: the steep/water grid and marching-squares contour chains on cell centres near steep ground.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CliffRockPlanner
    {
        private const int NearCells = 3;
        // Square corners counter-clockwise: a(x,z) b(x+1,z) c(x+1,z+1) d(x,z+1); edge e runs corner e to e+1.
        private static readonly int[] CornerX = { 0, 1, 1, 0 };
        private static readonly int[] CornerZ = { 0, 0, 1, 1 };

        private readonly struct Segment
        {
            public readonly int Level, From, To;
            public readonly Vector2 A, B;

            public Segment(int level, int from, int to, Vector2 a, Vector2 b)
            {
                Level = level;
                From = from;
                To = to;
                A = a;
                B = b;
            }
        }

        private sealed class Ground
        {
            public readonly LandformField Field;
            public readonly bool[] Steep, Water;

            public Ground(LandformField field, HydrologyPlan hydrology)
            {
                Field = field;
                Steep = new bool[field.WorldHeights.Length];
                Water = new bool[Steep.Length];
                for (var z = 0; z < field.Height; z++)
                    for (var x = 0; x < field.Width; x++)
                    {
                        var i = field.Index(x, z);
                        Water[i] = IsWater(hydrology, x, z);
                        Steep[i] = !Water[i] && Interior(field, x, z) &&
                                   Mathf.Atan(Gradient(field, x, z).magnitude) * Mathf.Rad2Deg >= MinCliffSlopeDegrees;
                    }
            }

            public int CellAt(Vector2 p)
            {
                var fx = (p.x - Field.OriginXZ.x) / Field.CellSize;
                var fz = (p.y - Field.OriginXZ.y) / Field.CellSize;
                if (!(fx >= 0f && fz >= 0f && fx < Field.Width && fz < Field.Height))
                    return -1;
                return Field.Index((int)fx, (int)fz);
            }

            public Vector2 Uphill(int cell)
            {
                int x = cell % Field.Width, z = cell / Field.Width;
                return Interior(Field, x, z) ? Gradient(Field, x, z).normalized : Vector2.zero;
            }
        }

        private static List<(int Level, List<Vector2> Points)> TraceContours(Ground ground)
        {
            var field = ground.Field;
            var near = NearSteep(ground);
            var segments = new List<Segment>();
            for (var z = 0; z < field.Height - 1; z++)
                for (var x = 0; x < field.Width - 1; x++)
                    if (near[field.Index(x, z)])
                        AddSquare(field, x, z, segments);
            return Chains(segments);
        }

        private static bool[] NearSteep(Ground ground)
        {
            var field = ground.Field;
            var near = new bool[ground.Steep.Length];
            for (var i = 0; i < near.Length; i++)
                if (ground.Steep[i])
                    MarkAround(field, i % field.Width, i / field.Width, near);
            return near;
        }

        private static void MarkAround(LandformField field, int cx, int cz, bool[] near)
        {
            for (var z = Mathf.Max(0, cz - NearCells); z <= Mathf.Min(field.Height - 1, cz + NearCells); z++)
                for (var x = Mathf.Max(0, cx - NearCells); x <= Mathf.Min(field.Width - 1, cx + NearCells); x++)
                    near[field.Index(x, z)] = true;
        }

        private static void AddSquare(LandformField field, int x, int z, List<Segment> segments)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (var c = 0; c < 4; c++)
            {
                var y = Corner(field, x, z, c);
                lo = Mathf.Min(lo, y);
                hi = Mathf.Max(hi, y);
            }
            if (!(lo <= hi && hi - lo < 1e5f))
                return;
            for (var level = Mathf.CeilToInt(lo / RowRise); level * RowRise <= hi; level++)
                AddLevel(field, x, z, level, segments);
        }

        // Each contour piece runs from an edge where the corners go high to low (counter-clockwise) to one where they
        // go low to high, which keeps the high side on the left and downhill on the right of travel.
        private static void AddLevel(LandformField field, int x, int z, int level, List<Segment> segments)
        {
            var y = level * RowRise;
            int first = -1, second = -1, crossings = 0;
            for (var e = 0; e < 4; e++)
            {
                var fromHigh = Corner(field, x, z, e) >= y;
                if (fromHigh == Corner(field, x, z, (e + 1) & 3) >= y)
                    continue;
                crossings++;
                if (fromHigh && first < 0)
                    first = e;
                else if (fromHigh)
                    second = e;
            }
            if (first < 0)
                return;
            var centreHigh = CentreHeight(field, x, z) >= y;
            AddSegment(field, x, z, level, first, EndEdge(field, x, z, y, first, crossings, centreHigh), segments);
            if (second >= 0)
                AddSegment(field, x, z, level, second, EndEdge(field, x, z, y, second, crossings, centreHigh), segments);
        }

        // A saddle (four crossings) pairs by the centre: high centre cuts off the low corners, low cuts off the high.
        private static int EndEdge(LandformField field, int x, int z, float y, int start, int crossings, bool centreHigh)
        {
            if (crossings == 4)
                return centreHigh ? (start + 1) & 3 : (start + 3) & 3;
            for (var e = 0; e < 4; e++)
                if (Corner(field, x, z, e) < y && Corner(field, x, z, (e + 1) & 3) >= y)
                    return e;
            return start;
        }

        private static void AddSegment(LandformField field, int x, int z, int level, int from, int to, List<Segment> segments)
        {
            var y = level * RowRise;
            segments.Add(new Segment(level, EdgeId(field, x, z, from), EdgeId(field, x, z, to),
                Crossing(field, x, z, from, y), Crossing(field, x, z, to, y)));
        }

        // An edge is named by its lower corner and axis, so both squares sharing it get the same id and point.
        private static int EdgeId(LandformField field, int x, int z, int e) => e switch
        {
            0 => field.Index(x, z) * 2,
            1 => field.Index(x + 1, z) * 2 + 1,
            2 => field.Index(x, z + 1) * 2,
            _ => field.Index(x, z) * 2 + 1,
        };

        private static Vector2 Crossing(LandformField field, int x, int z, int e, float y)
        {
            int low = e == 2 ? 3 : e == 3 ? 0 : e, high = e == 2 ? 2 : e == 3 ? 3 : e + 1;
            float h0 = Corner(field, x, z, low), h1 = Corner(field, x, z, high);
            return Vector2.Lerp(field.CellCenterXZ(x + CornerX[low], z + CornerZ[low]),
                field.CellCenterXZ(x + CornerX[high], z + CornerZ[high]), (y - h0) / (h1 - h0));
        }

        private static List<(int Level, List<Vector2> Points)> Chains(List<Segment> segments)
        {
            var byStart = new Dictionary<long, int>(segments.Count);
            var ends = new HashSet<long>();
            for (var i = 0; i < segments.Count; i++)
            {
                var key = Key(segments[i].Level, segments[i].From);
                if (!byStart.ContainsKey(key))
                    byStart.Add(key, i);
                ends.Add(Key(segments[i].Level, segments[i].To));
            }
            var used = new bool[segments.Count];
            var chains = new List<(int, List<Vector2>)>();
            for (var pass = 0; pass < 2; pass++) // open chains from their start first, then the closed loops
                for (var i = 0; i < segments.Count; i++)
                    if (!used[i] && (pass == 1 || !ends.Contains(Key(segments[i].Level, segments[i].From))))
                        chains.Add((segments[i].Level, Walk(segments, byStart, used, i)));
            return chains;
        }

        private static List<Vector2> Walk(List<Segment> segments, Dictionary<long, int> byStart, bool[] used, int i)
        {
            var points = new List<Vector2> { segments[i].A };
            while (true)
            {
                used[i] = true;
                points.Add(segments[i].B);
                if (!byStart.TryGetValue(Key(segments[i].Level, segments[i].To), out var next) || used[next])
                    return points;
                i = next;
            }
        }

        private static long Key(int level, int edge) => ((long)level << 32) | (uint)edge;

        private static float Corner(LandformField field, int x, int z, int c) =>
            field.WorldHeights[field.Index(x + CornerX[c], z + CornerZ[c])];

        private static float CentreHeight(LandformField field, int x, int z)
        {
            var sum = 0f;
            for (var c = 0; c < 4; c++)
                sum += Corner(field, x, z, c);
            return sum * 0.25f;
        }

        private static bool Interior(LandformField field, int x, int z) =>
            x >= 1 && z >= 1 && x <= field.Width - 2 && z <= field.Height - 2;

        private static Vector2 Gradient(LandformField field, int x, int z)
        {
            var h = field.WorldHeights;
            var span = 2f * field.CellSize;
            return new Vector2(
                (h[field.Index(x + 1, z)] - h[field.Index(x - 1, z)]) / span,
                (h[field.Index(x, z + 1)] - h[field.Index(x, z - 1)]) / span);
        }

        private static bool IsWater(HydrologyPlan hydrology, int x, int z)
        {
            if (hydrology?.WaterClass == null || x >= hydrology.Width || z >= hydrology.Height)
                return false;
            return hydrology.WaterClass[hydrology.Index(x, z)] != WorldWaterClass.None;
        }
    }
}
