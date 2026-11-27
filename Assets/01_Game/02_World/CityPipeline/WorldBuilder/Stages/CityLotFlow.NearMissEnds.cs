using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: a street end that stops 1-30 m short of another road is extended onto it when the link crosses no lot (P12 R107).
    public static partial class CityLotFlow
    {
        private const float NearMissMinMeters = 1f;
        private const float NearMissMaxMeters = 30f;

        private static void JoinNearMissEnds(List<RoadPolyline> roads, List<Rect> lots)
        {
            if (roads == null || lots == null)
                return;

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road == null || LotlessProtected(road) || road.turnaroundRadiusMeters > 0f) // a cul-de-sac ends short on purpose
                    continue;
                JoinNearMissEnd(roads, road, lots, true);
                JoinNearMissEnd(roads, road, lots, false);
            }
        }

        private static void JoinNearMissEnd(List<RoadPolyline> roads, RoadPolyline road, List<Rect> lots, bool first)
        {
            var points = road.pointsXZ;
            var end = first ? points[0] : points[points.Count - 1];
            if (!TryClosestFoot(roads, road, end, out var foot, out var gap))
                return;
            if (gap <= NearMissMinMeters || gap > NearMissMaxMeters)
                return;
            if (LinkCrossesLot(end, foot, Mathf.Max(3f, 0.5f * road.widthMeters), lots))
                return;
            AddEndPoint(road, foot, first);
        }

        // The nearest foot on any other road wins; the caller applies the 1-30 m window.
        private static bool TryClosestFoot(List<RoadPolyline> roads, RoadPolyline road, Vector2 end,
            out Vector2 foot, out float gap)
        {
            foot = default;
            gap = float.MaxValue;
            for (var i = 0; i < roads.Count; i++)
            {
                var other = roads[i];
                if (other == null || other == road || other.pointsXZ == null || other.pointsXZ.Count < 2)
                    continue;
                if (other.roadClass == RoadClass.Highway || other.isOrganicRiverBridge)
                    continue;
                if (!BoundsContain(Expanded(RoadBounds(other.pointsXZ), NearMissMaxMeters), end))
                    continue;
                ClosestFootOnRoad(other.pointsXZ, end, ref foot, ref gap);
            }

            return gap < float.MaxValue;
        }

        private static void ClosestFootOnRoad(List<Vector2> points, Vector2 end, ref Vector2 foot, ref float gap)
        {
            for (var p = 1; p < points.Count; p++)
            {
                var candidate = ClosestPointOnSegment(end, points[p - 1], points[p]);
                var distance = Vector2.Distance(end, candidate);
                if (distance >= gap)
                    continue;
                gap = distance;
                foot = candidate;
            }
        }

        private static Vector2 ClosestPointOnSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return a + delta * t;
        }

        private static bool LinkCrossesLot(Vector2 end, Vector2 foot, float halfWidth, List<Rect> lots)
        {
            var samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(end, foot) / 2f));
            for (var s = 0; s <= samples; s++)
                if (NearAnyLot(Vector2.Lerp(end, foot, s / (float)samples), lots, halfWidth))
                    return true;
            return false;
        }

        private static bool NearAnyLot(Vector2 point, List<Rect> lots, float reach)
        {
            for (var i = 0; i < lots.Count; i++)
                if (PointRectDistance(point, lots[i]) <= reach)
                    return true;
            return false;
        }

        private static bool BoundsContain(Rect bounds, Vector2 point) =>
            point.x >= bounds.xMin && point.x <= bounds.xMax && point.y >= bounds.yMin && point.y <= bounds.yMax;

        private static void AddEndPoint(RoadPolyline road, Vector2 foot, bool first)
        {
            var profile = road.profileY;
            var index = first ? 0 : road.pointsXZ.Count - 1;
            var y = profile == null ? 0f : profile[index];
            if (first)
            {
                road.pointsXZ.Insert(0, foot);
                profile?.Insert(0, y);
            }
            else
            {
                road.pointsXZ.Add(foot);
                profile?.Add(y);
            }
        }
    }
}
