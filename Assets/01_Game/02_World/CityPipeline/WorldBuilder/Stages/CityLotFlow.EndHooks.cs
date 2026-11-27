using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: a street end that folds back onto its own last segment (a hook) loses the tip vertex,
    // so the end keeps its junction and roadZigzag sees no U-turn (P9 R76k).
    public static partial class CityLotFlow
    {
        private const float EndHookTurnDegrees = 150f;
        private const float EndHookOnSegmentMeters = 1f;
        public static int LateEndHooksDropped;

        public static void DropLateEndHooks(List<RoadPolyline> roads, List<Vector2[]> lotOutlines = null)
        {
            LateEndHooksDropped = 0;
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || LateEndLocked(road))
                    continue;
                DropLateEndHook(roads, road, true, lotOutlines);
                DropLateEndHook(roads, road, false, lotOutlines);
            }
        }

        private static void DropLateEndHook(List<RoadPolyline> roads, RoadPolyline road, bool first, List<Vector2[]> lotOutlines)
        {
            var points = road.pointsXZ;
            if (points.Count < 3)
                return;
            var tip = first ? 1 : points.Count - 2;
            var a = points[first ? 2 : points.Count - 3];
            var c = points[first ? 0 : points.Count - 1];
            if (Vector2.Angle(points[tip] - a, c - points[tip]) < EndHookTurnDegrees ||
                DistanceToSegment(c, a, points[tip]) > EndHookOnSegmentMeters ||
                HookFrontsLot(points[tip], c, lotOutlines))
                return;
            LateEndHooksDropped++;
            // the tip is the junction when only it meets another road: the fold back is the stray part
            if (LateMeetsRoad(roads, road, points[tip]) && !LateMeetsRoad(roads, road, c))
            {
                RemoveLatePoint(road, first ? 0 : points.Count - 1);
                return;
            }
            RemoveLatePoint(road, tip);
            // an exact out-and-back leaves the end on its own previous vertex: keep the end, drop the duplicate
            if (points.Count > 2 && Vector2.Distance(a, c) < EndHookOnSegmentMeters)
                RemoveLatePoint(road, first ? 1 : points.Count - 2);
        }

        // TryLateNearestFoot answers false for a gap under 1 m, so read its foot instead of its result
        private static bool LateMeetsRoad(List<RoadPolyline> roads, RoadPolyline road, Vector2 point)
        {
            TryLateNearestFoot(roads, road, point, out var foot, out var target, out _);
            return target != null && Vector2.Distance(point, foot) <= LateTrimJunctionMeters;
        }

        // a lot whose only street edge is the hook keeps it (lotFrontage reads 4 m)
        private static bool HookFrontsLot(Vector2 tip, Vector2 end, List<Vector2[]> lotOutlines)
        {
            if (lotOutlines == null)
                return false;
            foreach (var outline in lotOutlines)
                if (LatePointNearLot(tip, outline, LateTrimJunctionMeters) || LatePointNearLot(end, outline, LateTrimJunctionMeters))
                    return true;
            return false;
        }

        private static void RemoveLatePoint(RoadPolyline road, int index)
        {
            if (road.profileY != null && road.profileY.Count == road.pointsXZ.Count)
                road.profileY.RemoveAt(index);
            road.pointsXZ.RemoveAt(index);
        }
    }
}
