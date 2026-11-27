// HydrologySolver partial: the low-ground corridor of a drainage course, and the 50 m line laid in it.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class HydrologySolver
    {
        private const float CorridorRadiusMeters = 80f;
        private const float CorridorRiseMeters = 2f;
        private const float CourseStepMeters = 50f;
        private const int CourseRelaxPasses = 20;
        private const float WideCorridorMeters = 80f;
        private const float MeanderAmplitudeLimitMeters = 60f;

        /// <summary>
        ///     The corridor of one river: every cell within 80 m of its walk whose filled ground is at most 2 m
        ///     above the walk's ground at the nearest path cell. Stored as a generation mark per cell, so the
        ///     solver allocates the grid once and a river costs only the cells it visits.
        /// </summary>
        private sealed class CourseCorridor
        {
            private readonly LandformField _field;
            private readonly int _width;
            private readonly int _height;
            private readonly int[] _mark;
            private readonly int[] _visit;
            private readonly int[] _ring;
            private readonly int[] _source;
            private readonly int[] _queue;
            private int _generation;
            private float[] _surface;

            public CourseCorridor(LandformField field)
            {
                _field = field;
                _width = field.Width;
                _height = field.Height;
                var count = _width * _height;
                _mark = new int[count];
                _visit = new int[count];
                _ring = new int[count];
                _source = new int[count];
                _queue = new int[count];
            }

            /// <summary>Marks the corridor of one river on <paramref name="surface" />.</summary>
            public void Begin(
                Vector2[] points, float[] surface, bool[] pads, bool[] lakes, bool[] ocean, int[] owner,
                int river)
            {
                _generation++;
                var g = _generation;
                _surface = surface;
                var radius = Mathf.Max(1, Mathf.CeilToInt(CorridorRadiusMeters / _field.CellSize));
                var head = 0;
                var tail = 0;
                for (var i = 0; i < points.Length; i++)
                {
                    var x = CellX(_field, points[i].x);
                    var z = CellZ(_field, points[i].y);
                    if (x < 0 || z < 0 || x >= _width || z >= _height)
                        continue;
                    var index = z * _width + x;
                    if (_visit[index] == g)
                        continue;
                    _visit[index] = g;
                    _ring[index] = 0;
                    _source[index] = index;
                    _queue[tail++] = index;
                }

                while (head < tail)
                {
                    var index = _queue[head++];
                    if (_ring[index] >= radius)
                        continue;
                    var x = index % _width;
                    var z = index / _width;
                    for (var dz = -1; dz <= 1; dz++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0)
                            continue;
                        var nx = x + dx;
                        var nz = z + dz;
                        if (nx < 0 || nz < 0 || nx >= _width || nz >= _height)
                            continue;
                        var next = nz * _width + nx;
                        if (_visit[next] == g)
                            continue;
                        _visit[next] = g;
                        _ring[next] = _ring[index] + 1;
                        _source[next] = _source[index];
                        _queue[tail++] = next;
                    }
                }

                var limit = CorridorRadiusMeters * CorridorRadiusMeters;
                var cell = _field.CellSize;
                for (var i = 0; i < tail; i++)
                {
                    var index = _queue[i];
                    var x = index % _width;
                    var z = index / _width;
                    var sx = _source[index] % _width;
                    var sz = _source[index] / _width;
                    var dx = x - sx;
                    var dz = z - sz;
                    if ((dx * dx + dz * dz) * cell * cell > limit)
                        continue;
                    if ((pads != null && pads[index]) || (lakes != null && lakes[index]) ||
                        (ocean != null && ocean[index]) ||
                        (owner != null && owner[index] != 0 && owner[index] != river + 1))
                        continue;
                    if (surface[index] > surface[_source[index]] + CorridorRiseMeters)
                        continue;
                    _mark[index] = g;
                }
            }

            public bool Contains(Vector2 point)
            {
                var x = CellX(_field, point.x);
                var z = CellZ(_field, point.y);
                return x >= 0 && z >= 0 && x < _width && z < _height && _mark[z * _width + x] == _generation;
            }

            public float CellSize => _field.CellSize;

            /// <summary>
            ///     The natural ground a candidate would stand over. The corridor is read on the filled surface, but
            ///     a bend is only taken where the natural ground does not rise: a filled hollow is not a bank.
            /// </summary>
            public float Ground(Vector2 point)
            {
                var x = CellX(_field, point.x);
                var z = CellZ(_field, point.y);
                return x >= 0 && z >= 0 && x < _width && z < _height
                    ? _field.WorldHeights[z * _width + x]
                    : 0f;
            }

            /// <summary>How far the corridor reaches from a point along one side of its normal, in metres.</summary>
            public float Extent(Vector2 point, Vector2 normal, float side)
            {
                var allowed = 0f;
                for (var distance = 2f; distance <= CorridorRadiusMeters; distance += 2f)
                {
                    if (!Contains(point + normal * (distance * side)))
                        break;
                    allowed = distance;
                }

                return allowed;
            }
        }

        /// <summary>
        ///     Lays one course in its corridor: resample every 50 m, 20 midpoint relaxations that stay inside
        ///     the corridor, then the seed's meander where the corridor has width, clamped to the corridor.
        ///     Returns the share of the new line whose corridor is at least 80 m wide.
        /// </summary>
        private static Vector2[] ShapeInCorridor(
            Vector2[] points, CourseCorridor corridor, int seed, ulong stableId, out float wideShare)
        {
            wideShare = 0f;
            if (points.Length < 3)
                return points;
            var line = ResampleCourse(points);
            if (line.Length < 3)
                return line;
            // No point may climb more than 0.5 m above the walk's own ground at its station: a course that
            // wanders up a bank would stand above its neighbours and spill over them.
            var stationGround = new float[line.Length];
            for (var i = 0; i < line.Length; i++)
                stationGround[i] = corridor.Ground(line[i]);
            for (var pass = 0; pass < CourseRelaxPasses; pass++)
            {
                var copy = (Vector2[])line.Clone();
                for (var i = 1; i < copy.Length - 1; i++)
                {
                    var candidate = (copy[i - 1] + copy[i] * 2f + copy[i + 1]) * 0.25f;
                    if (corridor.Contains(candidate) && corridor.Ground(candidate) <= stationGround[i] + 0.5f)
                        line[i] = candidate;
                }
            }

            var meandered = LayMeander(line, stationGround, corridor, seed, stableId, out wideShare);
            return FinishCourse(meandered, corridor);
        }

        /// <summary>Puts a control at most one cell apart, then rounds the joins with two smooth passes.</summary>
        private static Vector2[] FinishCourse(Vector2[] line, CourseCorridor corridor)
        {
            if (line.Length < 2)
                return line;
            var step = corridor.CellSize;
            var dense = new List<Vector2>(line.Length * 4);
            dense.Add(line[0]);
            for (var i = 1; i < line.Length; i++)
            {
                var a = line[i - 1];
                var b = line[i];
                var count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / step));
                for (var k = 1; k <= count; k++)
                    dense.Add(Vector2.Lerp(a, b, k / (float)count));
            }

            var result = dense.ToArray();
            var reference = new float[result.Length];
            for (var i = 0; i < result.Length; i++)
                reference[i] = corridor.Ground(result[i]);
            for (var pass = 0; pass < 20 && result.Length > 3; pass++)
            {
                var copy = (Vector2[])result.Clone();
                for (var i = 1; i < copy.Length - 1; i++)
                {
                    var candidate = (copy[i - 1] + copy[i] * 2f + copy[i + 1]) * 0.25f;
                    if (corridor.Contains(candidate) && corridor.Ground(candidate) <= reference[i] + 0.5f)
                        result[i] = candidate;
                }
            }

            return result;
        }

        /// <summary>The walk resampled every 50 m; the first and the last point stay exactly where they were.</summary>
        private static Vector2[] ResampleCourse(Vector2[] points)
        {
            var total = 0f;
            for (var i = 1; i < points.Length; i++)
                total += Vector2.Distance(points[i - 1], points[i]);
            var stations = Mathf.FloorToInt(total / CourseStepMeters);
            if (stations < 1)
                return new[] { points[0], points[points.Length - 1] };
            var result = new Vector2[stations + 2];
            result[0] = points[0];
            var walked = 0f;
            var next = 1;
            for (var i = 1; i < points.Length && next <= stations; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var segment = Vector2.Distance(a, b);
                if (segment < 1E-6f)
                    continue;
                while (next <= stations && walked + segment >= next * CourseStepMeters)
                {
                    var t = (next * CourseStepMeters - walked) / segment;
                    result[next] = Vector2.Lerp(a, b, t);
                    next++;
                }

                walked += segment;
            }

            while (next <= stations)
                result[next++] = points[points.Length - 1];
            // A total that is a whole number of stations would otherwise repeat its last point.
            if (Vector2.Distance(result[stations], points[points.Length - 1]) < 0.01f)
            {
                result[stations] = points[points.Length - 1];
                System.Array.Resize(ref result, stations + 1);
                return result;
            }

            result[stations + 1] = points[points.Length - 1];
            return result;
        }

        /// <summary>
        ///     A sine bend on the relaxed line. Its wavelength is 250 to 450 m from the seed and its amplitude
        ///     is half the corridor width less 10 m, capped; every point it returns is in the corridor, the
        ///     first and last exactly as they came in.
        /// </summary>
        private static Vector2[] LayMeander(
            Vector2[] line, float[] stationGround, CourseCorridor corridor, int seed, ulong stableId,
            out float wideShare)
        {
            var count = line.Length;
            var distance = new float[count];
            for (var i = 1; i < count; i++)
                distance[i] = distance[i - 1] + Vector2.Distance(line[i - 1], line[i]);
            var total = distance[count - 1];
            var thickness = Hash(seed, stableId);
            var wavelength = 250f + (thickness % 201UL);
            var phase = (float)(Hash(seed + 17, stableId ^ 0x9E3779B97F4A7C15UL) % 6283UL) * 0.001f;
            var result = new List<Vector2>(count + 8);
            result.Add(line[0]);
            var wide = 0f;
            for (var i = 1; i < count - 1; i++)
            {
                var tangent = line[i + 1] - line[i - 1];
                tangent = tangent.sqrMagnitude < 1E-6f ? Vector2.right : tangent.normalized;
                var normal = new Vector2(-tangent.y, tangent.x);
                var width = corridor.Extent(line[i], normal, 1f) + corridor.Extent(line[i], normal, -1f);
                if (width >= WideCorridorMeters - 0.01f)
                    wide += distance[i] - distance[i - 1];
                // Half the free width, less a 10 m margin, is all the bend a wide corridor allows; a narrow
                // corridor still gets a share of its width, so a straight run does not stay straight there.
                var amplitude = Mathf.Min(MeanderAmplitudeLimitMeters,
                    Mathf.Max(width * 0.5f - 10f, width * 0.35f));
                var envelope = Mathf.Clamp01(distance[i] / 80f) * Mathf.Clamp01((total - distance[i]) / 80f);
                var offset = amplitude * envelope * Mathf.Sin(2f * Mathf.PI * distance[i] / wavelength + phase);
                var point = line[i];
                for (var attempt = 0; attempt < 6 && Mathf.Abs(offset) > 0.1f; attempt++)
                {
                    var candidate = line[i] + normal * offset;
                    if (corridor.Contains(candidate) &&
                        corridor.Ground(candidate) <= stationGround[i] + 2f)
                    {
                        point = candidate;
                        break;
                    }

                    offset *= 0.6f;
                }

                result.Add(point);
            }

            result.Add(line[count - 1]);
            wideShare = total > 0f ? wide / total : 0f;
            return result.ToArray();
        }

        private static ulong Hash(int seed, ulong stableId)
        {
            var hash = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (stableId + 0x632BE59BD9B4E019UL);
            hash ^= hash >> 29;
            hash *= 0xBF58476D1CE4E5B9UL;
            hash ^= hash >> 32;
            return hash;
        }

        private static int CellX(LandformField field, float worldX) =>
            Mathf.FloorToInt((worldX - field.OriginXZ.x) / field.CellSize);

        private static int CellZ(LandformField field, float worldZ) =>
            Mathf.FloorToInt((worldZ - field.OriginXZ.y) / field.CellSize);
    }
}
