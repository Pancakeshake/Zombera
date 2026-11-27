using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Bounded lake-ring helpers for the river corridor. Most corridor cells are nowhere near a lake,
    /// and rejecting them by a bounds test is exact: a point outside the bounds cannot be inside the
    /// polygon, and one outside the bounds plus the guard band cannot be within that band either.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>One authored lake outline with its XZ bounds.</summary>
        private readonly struct LakeRing
        {
            public readonly Vector2[] Points;
            private readonly float _minX;
            private readonly float _minY;
            private readonly float _maxX;
            private readonly float _maxY;

            public LakeRing(Vector2[] points)
            {
                Points = points;
                var minX = float.MaxValue;
                var minY = float.MaxValue;
                var maxX = float.MinValue;
                var maxY = float.MinValue;
                for (var i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }

                _minX = minX;
                _minY = minY;
                _maxX = maxX;
                _maxY = maxY;
            }

            public bool MayContain(Vector2 point) =>
                point.x >= _minX && point.x <= _maxX && point.y >= _minY && point.y <= _maxY;

            public bool MayBeWithinGuard(Vector2 point) =>
                point.x >= _minX - LakeJoinGuardMeters && point.x <= _maxX + LakeJoinGuardMeters &&
                point.y >= _minY - LakeJoinGuardMeters && point.y <= _maxY + LakeJoinGuardMeters;
        }

        private static List<LakeRing> CollectLakeRingsWithBounds(HydrologyPlan plan)
        {
            var rings = new List<LakeRing>(4);
            if (plan?.Lakes == null)
                return rings;

            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var outline = plan.Lakes[i]?.OutlineXZ;
                if (outline != null && outline.Length >= 3)
                    rings.Add(new LakeRing(outline));
            }

            return rings;
        }

        private static bool IsWithinLakeGuardWithBounds(List<LakeRing> rings, Vector2 point)
        {
            if (rings == null)
                return false;

            for (var r = 0; r < rings.Count; r++)
            {
                var ring = rings[r];
                if (ring.Points != null && ring.Points.Length >= 3 && ring.MayBeWithinGuard(point) &&
                    DistanceToRing(ring.Points, point) <= LakeJoinGuardMeters)
                    return true;
            }

            return false;
        }

        private static bool IsInsideAnyLakeWithBounds(List<LakeRing> rings, Vector2 point)
        {
            if (rings == null)
                return false;

            for (var r = 0; r < rings.Count; r++)
            {
                var ring = rings[r];
                if (ring.Points == null || ring.Points.Length < 3 || !ring.MayContain(point))
                    continue;

                var points = ring.Points;
                var inside = false;
                for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
                {
                    if ((points[i].y > point.y) == (points[j].y > point.y))
                        continue;
                    var x = (points[j].x - points[i].x) * (point.y - points[i].y) / (points[j].y - points[i].y) + points[i].x;
                    if (point.x < x)
                        inside = !inside;
                }

                if (inside)
                    return true;
            }

            return false;
        }
    }
}