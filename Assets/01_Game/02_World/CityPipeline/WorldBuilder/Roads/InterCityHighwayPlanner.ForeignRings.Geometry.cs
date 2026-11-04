using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Foreign-ring geometry for <see cref="InterCityHighwayPlanner"/>: segment/rectangle clipping,
    ///     the shortest corner bypass around a blocked ring rect, and path length. Split out of
    ///     InterCityHighwayPlanner.ForeignRings.cs (brief 90); the methods are moved unchanged.
    /// </summary>
    public sealed partial class InterCityHighwayPlanner
    {
        private static bool SegmentIntersectsRect(Vector2 a, Vector2 b, Rect rect)
        {
            if (rect.width <= 0f || rect.height <= 0f)
                return false;

            // Treat the rect boundary as clear: a corner bypass runs along the blocked rect's edge, which is
            // already `clearance` metres outside the city ring. Only a real entry (more than 0.5 m) counts.
            var inset = Mathf.Min(0.5f, Mathf.Min(rect.width, rect.height) * 0.25f);
            rect = Rect.MinMaxRect(
                rect.xMin + inset, rect.yMin + inset, rect.xMax - inset, rect.yMax - inset);

            if (rect.Contains(a) || rect.Contains(b))
                return true;

            var t0 = 0f;
            var t1 = 1f;
            var d = b - a;
            if (!ClipSlab(a.x, d.x, rect.xMin, rect.xMax, ref t0, ref t1))
                return false;
            if (!ClipSlab(a.y, d.y, rect.yMin, rect.yMax, ref t0, ref t1))
                return false;
            return t1 >= 0f && t0 <= 1f;
        }

        private static bool ClipSlab(
            float origin, float direction, float min, float max, ref float t0, ref float t1)
        {
            if (Mathf.Abs(direction) < 1e-6f)
                return origin >= min && origin <= max;

            var inv = 1f / direction;
            var near = (min - origin) * inv;
            var far = (max - origin) * inv;
            if (near > far)
                (near, far) = (far, near);
            t0 = Mathf.Max(t0, near);
            t1 = Mathf.Min(t1, far);
            return t0 <= t1;
        }

        private static bool TryFindCrossedRing(
            Vector2 from, Vector2 to, IReadOnlyList<Rect> rings, out Rect ring)
        {
            for (var i = 0; i < rings.Count; i++)
            {
                if (!SegmentIntersectsRect(from, to, rings[i]))
                    continue;
                ring = rings[i];
                return true;
            }

            ring = default;
            return false;
        }

        /// <summary>
        ///     Appends the shortest corner sequence around one rect. Corners sit on the blocked rect's own
        ///     boundary, which is already clear of the city ring by the configured clearance.
        /// </summary>
        private static bool TryAppendCornerBypass(
            List<Vector2> points, Rect ring, Vector2 target)
        {
            var from = points[points.Count - 1];
            var corners = new[]
            {
                new Vector2(ring.xMin, ring.yMin),
                new Vector2(ring.xMax, ring.yMin),
                new Vector2(ring.xMax, ring.yMax),
                new Vector2(ring.xMin, ring.yMax)
            };
            var inset = InsetRect(ring);

            var bestLength = float.MaxValue;
            Vector2[] best = null;
            for (var dir = -1; dir <= 1; dir += 2)
            {
                for (var startIndex = 0; startIndex < 4; startIndex++)
                {
                    for (var count = 1; count <= 3; count++)
                    {
                        var candidate = new Vector2[count];
                        var ok = true;
                        for (var k = 0; k < count && ok; k++)
                        {
                            candidate[k] = corners[WrapCorner(startIndex + dir * k)];
                            var segStart = k == 0 ? from : candidate[k - 1];
                            ok = !SegmentIntersectsRect(segStart, candidate[k], inset);
                        }

                        if (ok && !SegmentIntersectsRect(candidate[count - 1], target, inset))
                        {
                            var length = PathLength(from, candidate, count) + Vector2.Distance(
                                candidate[count - 1], target);
                            if (length >= bestLength)
                                continue;
                            bestLength = length;
                            best = candidate;
                        }
                    }
                }
            }

            if (best == null)
                return false;
            points.AddRange(best);
            return true;
        }

        private static Rect InsetRect(Rect rect)
        {
            var inset = Mathf.Min(0.25f, Mathf.Min(rect.width, rect.height) * 0.1f);
            return Rect.MinMaxRect(
                rect.xMin + inset, rect.yMin + inset, rect.xMax - inset, rect.yMax - inset);
        }

        private static int WrapCorner(int index) => ((index % 4) + 4) % 4;

        private static float PathLength(Vector2 from, Vector2[] corners, int count)
        {
            var length = 0f;
            var previous = from;
            for (var i = 0; i < count; i++)
            {
                length += Vector2.Distance(previous, corners[i]);
                previous = corners[i];
            }

            return length;
        }
    }
}
