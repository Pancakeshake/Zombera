using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Polygon measurement and 2D line maths used by the city outline builders.
    /// </summary>
    /// <remarks>
    ///     Split out of <see cref="CityNamedAreaOutlineBuilder"/> to keep that file inside the
    ///     project's 500-line limit. These routines are pure geometry with no outline-building state,
    ///     so they are independent of the builder that happens to call them.
    /// </remarks>
    public static class CityPolygonMath
    {
        public static float ComputePolygonArea(IReadOnlyList<Vector2> points)
        {
            if (points == null || points.Count < 3)
                return 0f;

            var area = 0d;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                area += (double)a.x * b.y - (double)b.x * a.y;
            }

            return Mathf.Abs((float)(area * 0.5d));
        }

        public static Vector2 ComputePolygonCentroid(IReadOnlyList<Vector2> points)
        {
            if (points == null || points.Count == 0)
                return Vector2.zero;

            if (points.Count < 3)
            {
                var sum = Vector2.zero;
                for (var i = 0; i < points.Count; i++)
                    sum += points[i];
                return sum / points.Count;
            }

            var area = 0d;
            var cx = 0d;
            var cz = 0d;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                var cross = (double)a.x * b.y - (double)b.x * a.y;
                area += cross;
                cx += (a.x + b.x) * cross;
                cz += (a.y + b.y) * cross;
            }

            area *= 0.5d;
            if (Mathf.Abs((float)area) < 0.0001f)
                return points[0];

            var inv = 1d / (6d * area);
            return new Vector2((float)(cx * inv), (float)(cz * inv));
        }

        /// <summary>True when the point lies inside the polygon and more than inset metres from every edge.</summary>
        public static bool InsideInset(IReadOnlyList<Vector2> polygon, Vector2 point, float inset)
        {
            if (polygon == null || polygon.Count < 3)
                return false;
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[j], b = polygon[i];
                var edge = b - a;
                var t = edge.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, edge) / edge.sqrMagnitude);
                if (Vector2.Distance(point, a + edge * t) <= inset)
                    return false;
                if ((b.y > point.y) != (a.y > point.y) && point.x < (a.x - b.x) * (point.y - b.y) / (a.y - b.y) + b.x)
                    inside = !inside;
            }

            return inside;
        }

        internal static bool LineIntersection2D(
            Vector2 originA,
            Vector2 directionA,
            Vector2 originB,
            Vector2 directionB,
            out Vector2 intersection)
        {
            intersection = Vector2.zero;

            var cross = directionA.x * directionB.y - directionA.y * directionB.x;
            if (Mathf.Abs(cross) < 0.000001f)
                return false;

            var delta = originB - originA;
            var t = (delta.x * directionB.y - delta.y * directionB.x) / cross;
            intersection = originA + directionA * t;
            return true;
        }

        internal static bool TryGetCollinearOverlap(Vector2 start, Vector2 end, Vector2 otherStart,
            Vector2 otherEnd, out float enter, out float exit)
        {
            enter = exit = 0f;
            var length = Vector2.Distance(start, end);
            if (length < 0.001f)
                return false;
            var direction = (end - start) / length;
            var normal = new Vector2(direction.y, -direction.x);
            if (Mathf.Abs(Vector2.Dot(otherStart - start, normal)) > 0.05f ||
                Mathf.Abs(Vector2.Dot(otherEnd - start, normal)) > 0.05f)
                return false;

            var t0 = Vector2.Dot(otherStart - start, direction) / length;
            var t1 = Vector2.Dot(otherEnd - start, direction) / length;
            enter = Mathf.Clamp01(Mathf.Min(t0, t1));
            exit = Mathf.Clamp01(Mathf.Max(t0, t1));
            return (exit - enter) * length > 0.01f;
        }
    }
}
