using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Stage 28's defensive ring clip. If a world-planned highway still ends inside a city's arterial
    ///     ring (anchor drift, a hand-built artifact, a moved site), the polyline is truncated where it
    ///     crosses that ring's edge and the T point is welded into the nearest non-highway polyline.
    /// </summary>
    /// <remarks>
    ///     The clip is end-anchored on purpose: only an END that lies inside a ring is trimmed. A highway
    ///     that passes through a third city mid-route keeps its routed interior, so an A→B highway can
    ///     never be cut in half by C's ring. The operation is idempotent — the clipped terminal lies
    ///     exactly on the boundary, which the strict-inside test reports as outside.
    /// </remarks>
    public static class InterCityHighwayRingClip
    {
        /// <summary>How far the T point may be from a city polyline and still be welded into it.</summary>
        public const float TJoinToleranceMeters = 1f;

        /// <summary>
        ///     Clips one polyline at the ring its <paramref name="fromEnd"/> terminal lies inside.
        ///     Returns true when a clip happened; <paramref name="tPoint"/> is then on the ring boundary.
        /// </summary>
        public static bool TryClipTerminal(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<Rect> ringRects,
            bool fromEnd,
            out List<Vector2> clipped,
            out Vector2 tPoint,
            out int ringIndex)
        {
            clipped = null;
            tPoint = default;
            ringIndex = -1;
            if (points == null || points.Count < 2 || ringRects == null || ringRects.Count == 0)
                return false;

            var terminal = fromEnd ? points[points.Count - 1] : points[0];
            if (!TryFindRingContaining(ringRects, terminal, out ringIndex))
                return false;

            var ring = ringRects[ringIndex];
            return fromEnd
                ? TryClipFromEnd(points, ring, out clipped, out tPoint)
                : TryClipFromStart(points, ring, out clipped, out tPoint);
        }

        /// <summary>
        ///     Clips every highway in <paramref name="network"/> at the first ring it ends inside. Returns
        ///     the number of clipped highways; <paramref name="tJunctions"/> counts the T points that found
        ///     a city polyline within <see cref="TJoinToleranceMeters"/> and were welded into it.
        /// </summary>
        public static int Apply(
            RoadNetworkRuntime network,
            IReadOnlyList<Rect> ringRects,
            out int tJunctions)
        {
            tJunctions = 0;
            if (network?.Roads == null || ringRects == null || ringRects.Count == 0)
                return 0;

            var clipped = 0;
            for (var r = 0; r < network.Roads.Count; r++)
            {
                var road = network.Roads[r];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var points = road.pointsXZ;
                var changed = false;
                if (TryClipTerminal(points, ringRects, fromEnd: true, out var tail, out var tailT, out _))
                {
                    points = tail;
                    changed = true;
                    if (TryWeldTJunction(network, road, tailT, out var glued))
                    {
                        ReplaceTerminal(points, fromEnd: true, glued);
                        tJunctions++;
                    }
                }

                if (TryClipTerminal(points, ringRects, fromEnd: false, out var head, out var headT, out _))
                {
                    points = head;
                    changed = true;
                    if (TryWeldTJunction(network, road, headT, out var glued))
                    {
                        ReplaceTerminal(points, fromEnd: false, glued);
                        tJunctions++;
                    }
                }

                if (!changed)
                    continue;
                road.pointsXZ = points;
                clipped++;
            }

            return clipped;
        }

        private static bool TryClipFromEnd(
            IReadOnlyList<Vector2> points,
            Rect ring,
            out List<Vector2> clipped,
            out Vector2 tPoint)
        {
            clipped = null;
            tPoint = default;
            // The terminal is inside. Travelling from the other end toward it, the first ENTRY is the
            // first outside->inside crossing, so scan forward and keep everything before it.
            for (var i = 0; i < points.Count - 1; i++)
            {
                if (IsInsideStrict(ring, points[i]) || !IsInsideStrict(ring, points[i + 1]))
                    continue;
                if (!TryExitPoint(ring, points[i + 1], points[i], out tPoint))
                    return false;
                clipped = new List<Vector2>(i + 2);
                for (var p = 0; p <= i; p++)
                    clipped.Add(points[p]);
                clipped.Add(tPoint);
                return true;
            }

            return false;
        }

        private static bool TryClipFromStart(
            IReadOnlyList<Vector2> points,
            Rect ring,
            out List<Vector2> clipped,
            out Vector2 tPoint)
        {
            clipped = null;
            tPoint = default;
            // The terminal is inside. Travelling from the far end toward it (backwards), the first ENTRY
            // is the last outside->inside crossing, so scan backward and keep everything after it.
            for (var i = points.Count - 1; i > 0; i--)
            {
                if (IsInsideStrict(ring, points[i]) || !IsInsideStrict(ring, points[i - 1]))
                    continue;
                if (!TryExitPoint(ring, points[i - 1], points[i], out tPoint))
                    return false;
                clipped = new List<Vector2>(points.Count - i + 1);
                clipped.Add(tPoint);
                for (var p = i; p < points.Count; p++)
                    clipped.Add(points[p]);
                return true;
            }

            return false;
        }

        /// <summary>First crossing of the segment <paramref name="inside"/>→<paramref name="outside"/>.</summary>
        private static bool TryExitPoint(Rect ring, Vector2 inside, Vector2 outside, out Vector2 point)
        {
            point = default;
            var t = 1f;
            var found = false;
            if (outside.x < ring.xMin || outside.x > ring.xMax)
            {
                var edge = outside.x < ring.xMin ? ring.xMin : ring.xMax;
                var dx = outside.x - inside.x;
                if (Mathf.Abs(dx) < 1e-6f)
                    return false;
                t = (edge - inside.x) / dx;
                found = t >= 0f && t <= 1f;
            }

            if (outside.y < ring.yMin || outside.y > ring.yMax)
            {
                var edge = outside.y < ring.yMin ? ring.yMin : ring.yMax;
                var dy = outside.y - inside.y;
                if (Mathf.Abs(dy) < 1e-6f)
                    return false;
                var ty = (edge - inside.y) / dy;
                if (ty >= 0f && ty <= 1f && (!found || ty < t))
                {
                    t = ty;
                    found = true;
                }
            }

            if (!found)
                return false;

            // Build the point from the boundary coordinate so it is exactly on the ring.
            var p = new Vector2(
                Mathf.Lerp(inside.x, outside.x, t),
                Mathf.Lerp(inside.y, outside.y, t));
            if (outside.x < ring.xMin || outside.x > ring.xMax)
                p.x = outside.x < ring.xMin ? ring.xMin : ring.xMax;
            if (outside.y < ring.yMin || outside.y > ring.yMax)
                p.y = outside.y < ring.yMin ? ring.yMin : ring.yMax;
            point = p;
            return true;
        }

        private static bool TryWeldTJunction(
            RoadNetworkRuntime network,
            RoadPolyline highway,
            Vector2 tPoint,
            out Vector2 welded)
        {
            welded = tPoint;
            var best = TJoinToleranceMeters;
            RoadPolyline bestRoad = null;
            var bestIndex = -1;
            for (var r = 0; r < network.Roads.Count; r++)
            {
                var road = network.Roads[r];
                if (road == null || ReferenceEquals(road, highway) || road.roadClass == RoadClass.Highway ||
                    road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                for (var i = 0; i < road.pointsXZ.Count - 1; i++)
                {
                    var candidate = ClosestPointOnSegment(tPoint, road.pointsXZ[i], road.pointsXZ[i + 1]);
                    var distance = Vector2.Distance(candidate, tPoint);
                    if (distance > best)
                        continue;
                    best = distance;
                    bestRoad = road;
                    bestIndex = i;
                }
            }

            if (bestRoad == null)
                return false;

            welded = ClosestPointOnSegment(tPoint, bestRoad.pointsXZ[bestIndex], bestRoad.pointsXZ[bestIndex + 1]);
            InsertVertex(bestRoad.pointsXZ, bestIndex + 1, welded);
            return true;
        }

        private static void ReplaceTerminal(List<Vector2> points, bool fromEnd, Vector2 value)
        {
            if (points == null || points.Count == 0)
                return;
            points[fromEnd ? points.Count - 1 : 0] = value;
        }

        private static void InsertVertex(List<Vector2> points, int index, Vector2 value)
        {
            if (points == null || index <= 0 || index >= points.Count)
                return;
            if (Vector2.Distance(points[index - 1], value) < 1e-4f ||
                Vector2.Distance(points[index], value) < 1e-4f)
                return;
            points.Insert(index, value);
        }

        private static Vector2 ClosestPointOnSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 0.0001f)
                return a;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return a + ab * t;
        }

        private static bool TryFindRingContaining(
            IReadOnlyList<Rect> rings,
            Vector2 point,
            out int index)
        {
            for (var i = 0; i < rings.Count; i++)
            {
                if (!IsInsideStrict(rings[i], point))
                    continue;
                index = i;
                return true;
            }

            index = -1;
            return false;
        }

        private static bool IsInsideStrict(Rect rect, Vector2 point) =>
            rect.width > 0f && rect.height > 0f &&
            point.x > rect.xMin && point.x < rect.xMax &&
            point.y > rect.yMin && point.y < rect.yMax;
    }
}
