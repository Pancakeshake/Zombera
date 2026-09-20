using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Turns a grid path into a river course: simplify, smooth, resample at no more than one hydrology cell,
    ///     revalidate the swept ribbon after smoothing, and resolve the mouth at the sub-cell land/ocean crossing.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     SIMPLIFY THEN SMOOTH, AND REVALIDATE AFTER. Smoothing is what removes the grid's 8-direction staircase,
    ///     and it is also the only step that can push the course INTO an obstacle, because a smoothed sample cuts
    ///     the corner the search deliberately walked around. Every span is therefore revalidated against the swept
    ///     ribbon - the wet half-width plus the bank shoulder, which is the ground the course is about to disturb -
    ///     and a span whose smoothing fails is emitted UNSMOOTHED rather than accepted.
    ///     </para>
    ///     <para>
    ///     RESAMPLING IS NOT COSMETIC. The carver stamps a disc at each control, so controls further apart than the
    ///     disc radius leave the course undug between them and the river renders as a string of beads. One cell of
    ///     spacing is the guarantee that consecutive discs overlap.
    ///     </para>
    /// </remarks>
    internal static class HydrologyRiverPath
    {
        /// <summary>Douglas-Peucker deviation allowed when reducing the grid path, as a multiple of one cell.</summary>
        private const float SimplifyToleranceCells = 0.75f;

        /// <summary>
        ///     Per-cell distance to the authored course, in metres, or null when nothing was authored.
        /// </summary>
        /// <remarks>
        ///     A field rather than a per-expansion point-to-polyline query: the search touches tens of thousands of
        ///     cells and the authored course has hundreds of segments, so the query would dominate the whole solve.
        ///     A chamfer transform costs one linear pass instead and is smooth enough for a cost penalty.
        /// </remarks>
        public static float[] BuildLateralField(LandformField field, Vector2[] authoredCourse)
        {
            if (field == null || authoredCourse == null || authoredCourse.Length < 2)
                return null;

            var count = field.Width * field.Height;
            var distance = new float[count];
            const float Unreached = 1e9f;
            for (var i = 0; i < count; i++)
                distance[i] = Unreached;
            RasterizeCourse(field, authoredCourse, distance);
            Chamfer(field, distance);
            for (var i = 0; i < count; i++)
                distance[i] *= field.CellSize;
            return distance;
        }

        private static void RasterizeCourse(LandformField field, Vector2[] course, float[] distance)
        {
            var radiusMeters = field.CellSize;
            for (var s = 0; s < course.Length - 1; s++)
            {
                var a = course[s];
                var b = course[s + 1];
                var minX = Mathf.FloorToInt((Mathf.Min(a.x, b.x) - radiusMeters - field.OriginXZ.x) / field.CellSize);
                var maxX = Mathf.CeilToInt((Mathf.Max(a.x, b.x) + radiusMeters - field.OriginXZ.x) / field.CellSize);
                var minZ = Mathf.FloorToInt((Mathf.Min(a.y, b.y) - radiusMeters - field.OriginXZ.y) / field.CellSize);
                var maxZ = Mathf.CeilToInt((Mathf.Max(a.y, b.y) + radiusMeters - field.OriginXZ.y) / field.CellSize);

                for (var z = minZ; z <= maxZ; z++)
                {
                    if (z < 0 || z >= field.Height)
                        continue;
                    for (var x = minX; x <= maxX; x++)
                    {
                        if (x < 0 || x >= field.Width)
                            continue;
                        if (DistanceToSegment(field.CellCenterXZ(x, z), a, b) <= radiusMeters)
                            distance[field.Index(x, z)] = 0f;
                    }
                }
            }
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var segment = b - a;
            var lengthSq = segment.sqrMagnitude;
            if (lengthSq <= 0.0001f)
                return Vector2.Distance(point, a);
            var t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / lengthSq);
            return Vector2.Distance(point, a + t * segment);
        }

        /// <summary>Two-pass chamfer distance transform, weights 1 and sqrt(2) in cell units.</summary>
        private static void Chamfer(LandformField field, float[] distance)
        {
            var w = field.Width;
            var h = field.Height;
            const float Diagonal = 1.4142136f;

            for (var z = 0; z < h; z++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = z * w + x;
                    Relax(distance, i, x > 0 ? i - 1 : -1, 1f);
                    Relax(distance, i, z > 0 ? i - w : -1, 1f);
                    Relax(distance, i, x > 0 && z > 0 ? i - w - 1 : -1, Diagonal);
                    Relax(distance, i, x < w - 1 && z > 0 ? i - w + 1 : -1, Diagonal);
                }
            }

            for (var z = h - 1; z >= 0; z--)
            {
                for (var x = w - 1; x >= 0; x--)
                {
                    var i = z * w + x;
                    Relax(distance, i, x < w - 1 ? i + 1 : -1, 1f);
                    Relax(distance, i, z < h - 1 ? i + w : -1, 1f);
                    Relax(distance, i, x < w - 1 && z < h - 1 ? i + w + 1 : -1, Diagonal);
                    Relax(distance, i, x > 0 && z < h - 1 ? i + w - 1 : -1, Diagonal);
                }
            }
        }

        private static void Relax(float[] distance, int index, int neighbour, float weight)
        {
            if (neighbour < 0)
                return;
            var candidate = distance[neighbour] + weight;
            if (candidate < distance[index])
                distance[index] = candidate;
        }

        /// <summary>Iterative Douglas-Peucker, so a long course cannot overflow the stack.</summary>
        public static List<int> Simplify(IReadOnlyList<Vector2> points, float toleranceMeters)
        {
            var keep = new bool[points.Count];
            keep[0] = true;
            keep[points.Count - 1] = true;
            var stack = new Stack<Vector2Int>();
            stack.Push(new Vector2Int(0, points.Count - 1));

            while (stack.Count > 0)
            {
                var range = stack.Pop();
                var worst = -1;
                var worstDistance = toleranceMeters;
                for (var i = range.x + 1; i < range.y; i++)
                {
                    var distance = DistanceToSegment(points[i], points[range.x], points[range.y]);
                    if (distance <= worstDistance)
                        continue;
                    worstDistance = distance;
                    worst = i;
                }

                if (worst < 0)
                    continue;
                keep[worst] = true;
                stack.Push(new Vector2Int(range.x, worst));
                stack.Push(new Vector2Int(worst, range.y));
            }

            var indices = new List<int>();
            for (var i = 0; i < keep.Length; i++)
            {
                if (keep[i])
                    indices.Add(i);
            }

            return indices;
        }

        /// <summary>
        ///     Smooths and resamples a simplified course, keeping unsmoothed controls wherever smoothing would
        ///     enter the swept ribbon's obstacle envelope.
        /// </summary>
        public static List<Vector2> SmoothAndResample(
            IReadOnlyList<Vector2> simplified,
            float maxSpacingMeters,
            RiverRouteContext context,
            out int retainedUnsmoothed)
        {
            retainedUnsmoothed = 0;
            var samples = new List<Vector2>(simplified.Count * 4);
            var spacing = Mathf.Max(1f, maxSpacingMeters);
            var validator = new SweptRibbonValidator(context);

            samples.Add(simplified[0]);
            for (var i = 1; i < simplified.Count; i++)
            {
                var p0 = simplified[Mathf.Max(0, i - 2)];
                var p1 = simplified[i - 1];
                var p2 = simplified[i];
                var p3 = simplified[Mathf.Min(simplified.Count - 1, i + 1)];

                if (TryAppendSmoothed(samples, p0, p1, p2, p3, spacing, validator))
                    continue;

                retainedUnsmoothed++;
                AppendStraight(samples, p1, p2, spacing);
            }

            return samples;
        }

        private static bool TryAppendSmoothed(
            List<Vector2> samples,
            Vector2 p0,
            Vector2 p1,
            Vector2 p2,
            Vector2 p3,
            float spacing,
            SweptRibbonValidator validator)
        {
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(p1, p2) / spacing));
            var staged = new List<Vector2>(steps);
            for (var s = 1; s <= steps; s++)
            {
                var point = CatmullRom(p0, p1, p2, p3, s / (float)steps);
                if (!validator.IsClear(point))
                    return false;
                staged.Add(point);
            }

            samples.AddRange(staged);
            return true;
        }

        private static void AppendStraight(List<Vector2> samples, Vector2 from, Vector2 to, float spacing)
        {
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(from, to) / spacing));
            for (var s = 1; s <= steps; s++)
                samples.Add(Vector2.Lerp(from, to, s / (float)steps));
        }

        /// <summary>Centripetal-free Catmull-Rom on four control points; t in (0, 1].</summary>
        private static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
        {
            var t2 = t * t;
            var t3 = t2 * t;
            return 0.5f * (
                2f * p1 +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        /// <summary>
        ///     True when a control's whole swept ribbon clears every hard obstacle cell.
        /// </summary>
        /// <remarks>
        ///     Tested against the UN-inflated pad core and the un-inflated terrain barrier, at the ribbon's own
        ///     radius. Testing the search's combined wall instead would double-count the pad clearance - that wall
        ///     is already the pad grown by this very radius - and reject smoothing several cells further out than
        ///     the ribbon actually reaches.
        /// </remarks>
        private sealed class SweptRibbonValidator
        {
            private readonly RiverRouteContext _context;
            private readonly int _radiusCells;
            private readonly int _radiusSq;

            public SweptRibbonValidator(RiverRouteContext context)
            {
                _context = context;
                _radiusCells = Mathf.Max(1, context.SweptRadiusCells);
                _radiusSq = _radiusCells * _radiusCells;
            }

            public bool IsClear(Vector2 worldXZ)
            {
                var field = _context.Field;
                var cx = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize);
                var cz = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize);
                for (var dz = -_radiusCells; dz <= _radiusCells; dz++)
                {
                    for (var dx = -_radiusCells; dx <= _radiusCells; dx++)
                    {
                        if (dx * dx + dz * dz > _radiusSq)
                            continue;
                        var x = cx + dx;
                        var z = cz + dz;
                        if (!_context.InField(x, z))
                            return false;
                        var index = _context.Index(x, z);
                        if (_context.IsPadCore(index) || _context.IsBarrier(index))
                            return false;
                    }
                }

                return true;
            }
        }
    }
}
