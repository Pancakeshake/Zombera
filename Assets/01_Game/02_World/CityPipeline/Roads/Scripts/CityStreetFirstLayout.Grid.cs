using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Shared geometry for the street-first pass. Streets are block edges; the only lines built
    // independently are the shore street and its short connectors to the grid.
    public static partial class CityStreetFirstLayout
    {
        private static float Length(List<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        private static Vector2 ClosestOnSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return a + delta * t;
        }

        private static float DistanceToPolyline(Vector2 point, List<Vector2> points)
        {
            var best = float.MaxValue;
            for (var i = 1; i < points.Count; i++)
                best = Mathf.Min(best, Vector2.Distance(point, ClosestOnSegment(point, points[i - 1], points[i])));
            return best;
        }
    }
}
