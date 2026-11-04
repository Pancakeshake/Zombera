using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Weld classification for <see cref="HighwayCityJoinBuilder"/>: through chain joins are left
    ///     alone, and an all-END/all-START weld is a city join only when the two centrelines actually run
    ///     together (the shallow-angle stack). Split out to keep the builder under the file-length budget.
    /// </summary>
    public static partial class HighwayCityJoinBuilder
    {
        private static WeldKind ClassifyWeld(List<HighwayEnd> ends, int index)
        {
            var point = ends[index].Point;
            var sawStart = ends[index].IsStart;
            var sawEnd = !ends[index].IsStart;
            var neighbours = 0;
            for (var i = 0; i < ends.Count; i++)
            {
                if (i == index)
                    continue;
                if ((ends[i].Point - point).sqrMagnitude > WeldRadiusMeters * WeldRadiusMeters)
                    continue;

                neighbours++;
                if (ends[i].IsStart)
                    sawStart = true;
                else
                    sawEnd = true;
            }

            if (neighbours == 0)
                return WeldKind.None;

            // One END + one START is the route continuing through the point. All-END or all-START is
            // only a city join when the two centrelines actually run together: a blunt stop that overlaps
            // for several combined carriageway widths. A normal highway-highway corner (both segments end
            // at the point but leave in opposite directions) is still a chain join, not a city dead end,
            // and is left alone - that is the population the count reports as `other`.
            if (sawStart && sawEnd)
                return WeldKind.Through;
            return IsStackedDeadEnd(ends, index) ? WeldKind.DeadEnd : WeldKind.Through;
        }

        /// <summary>
        ///     True when this welded dead end's centreline stays inside the two roads' combined half-width
        ///     for at least two combined widths back from the shared point. That is the shallow-angle
        ///     stack: the surfaces lie on top of each other instead of meeting at a corner.
        /// </summary>
        private static bool IsStackedDeadEnd(List<HighwayEnd> ends, int index)
        {
            var self = ends[index];
            var selfHalf = Mathf.Max(1f, ResolveWidth(self.Road)) * 0.5f;
            for (var i = 0; i < ends.Count; i++)
            {
                if (i == index)
                    continue;
                if ((ends[i].Point - self.Point).sqrMagnitude > WeldRadiusMeters * WeldRadiusMeters)
                    continue;

                var combinedHalf = selfHalf + Mathf.Max(1f, ResolveWidth(ends[i].Road)) * 0.5f;
                if (OverlapAtEnd(self, ends[i], combinedHalf) >= 2f * combinedHalf)
                    return true;
            }

            return false;
        }

        private static float OverlapAtEnd(HighwayEnd self, HighwayEnd other, float combinedHalf)
        {
            var points = self.Road.pointsXZ;
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);

            var maxBack = Mathf.Min(80f, length);
            const float step = 0.5f;
            var overlap = 0f;
            for (var s = 0f; s <= maxBack; s += step)
            {
                var sample = PointAtEnd(points, length, s, self.IsStart);
                if (DistanceToPolyline(sample, other.Road.pointsXZ) <= combinedHalf)
                    overlap += step;
            }

            return overlap;
        }

        private static Vector2 PointAtEnd(
            IReadOnlyList<Vector2> points,
            float length,
            float back,
            bool atStart)
        {
            var target = atStart ? back : length - back;
            var travelled = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var segment = Vector2.Distance(points[i - 1], points[i]);
                if (travelled + segment >= target)
                {
                    var t = segment <= 1e-9f ? 0f : (target - travelled) / segment;
                    return Vector2.Lerp(points[i - 1], points[i], t);
                }

                travelled += segment;
            }

            return points[^1];
        }

        private static float DistanceToPolyline(Vector2 point, IReadOnlyList<Vector2> points)
        {
            var best = float.MaxValue;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var projection = ProjectPointOnSegment(point, points[i], points[i + 1], out var distance);
                _ = projection;
                if (distance < best)
                    best = distance;
            }

            return best;
        }
    }
}
