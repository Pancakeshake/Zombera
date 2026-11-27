// Wet street ends: a street whose free end runs out into the sea or a lake stops at the shore, not in the water.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        private const float FreeEndJoinMeters = 3f;
        private const float ShoreSetbackMeters = 2f;
        private const float MaxShorePullbackMeters = 15f;

        /// <summary>Cuts each free street end in a sea or lake cell back to its last dry metre; drops a street left with no length.</summary>
        public static void TrimWetEnds(List<RoadPolyline> roads, HydrologyPlan water)
        {
            if (water?.WaterClass == null || roads == null)
                return;
            for (var r = roads.Count - 1; r >= 0; r--)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2 || road.isOrganicRiverBridge || road.roadClass == RoadClass.Highway)
                    continue;
                TrimEnd(roads, r, water, false);
                TrimEnd(roads, r, water, true);
                PullBackFromShore(roads, r, water, false);
                PullBackFromShore(roads, r, water, true);
                if (road.pointsXZ.Count < 2)
                    roads.RemoveAt(r);
            }
        }

        private static void TrimEnd(List<RoadPolyline> roads, int index, HydrologyPlan water, bool head)
        {
            var road = roads[index];
            var points = road.pointsXZ;
            if (points.Count < 2 || !IsSeaOrLake(water, head ? points[0] : points[^1]) || !IsFreeEnd(roads, index, head ? points[0] : points[^1]))
                return;
            var synced = road.profileY != null && road.profileY.Count == points.Count;
            Vector2 wet = default;
            var wetY = 0f;
            while (points.Count > 0 && IsSeaOrLake(water, head ? points[0] : points[^1]))
            {
                var at = head ? 0 : points.Count - 1;
                wet = points[at];
                if (synced)
                    wetY = road.profileY[at];
                points.RemoveAt(at);
                if (synced)
                    road.profileY.RemoveAt(at);
            }
            if (points.Count == 0)
                return;
            var dry = head ? points[0] : points[^1];
            var dryY = synced ? (head ? road.profileY[0] : road.profileY[^1]) : 0f;
            var step = Vector2.ClampMagnitude(wet - dry, 1f);
            var shore = dry;
            while (step.sqrMagnitude > 0f && Vector2.Distance(shore + step, dry) < Vector2.Distance(wet, dry) && !IsSeaOrLake(water, shore + step))
                shore += step;
            if (Vector2.Distance(shore, dry) < 0.5f)
                return;
            points.Insert(head ? 0 : points.Count, shore);
            if (synced)
            {
                var span = Vector2.Distance(dry, wet);
                road.profileY.Insert(head ? 0 : road.profileY.Count,
                    span > 1e-4f ? Mathf.Lerp(dryY, wetY, Vector2.Distance(dry, shore) / span) : dryY);
            }
        }

        // P9 (review Q1): a free street end at the sea or a lake stands back its half width plus 2 m.
        private static void PullBackFromShore(List<RoadPolyline> roads, int index, HydrologyPlan water, bool head)
        {
            var road = roads[index];
            var points = road.pointsXZ;
            if (points.Count < 2)
                return;
            var clear = road.widthMeters * 0.5f + ShoreSetbackMeters;
            var end = head ? points[0] : points[^1];
            if (!IsNearSeaOrLake(water, end, clear) || !IsFreeEnd(roads, index, end))
                return;
            var synced = road.profileY != null && road.profileY.Count == points.Count;
            var inward = head ? 1 : -1;
            var walked = 0f;
            for (var seg = head ? 0 : points.Count - 1; seg + inward >= 0 && seg + inward < points.Count && walked < MaxShorePullbackMeters; seg += inward)
            {
                var length = Vector2.Distance(points[seg], points[seg + inward]);
                var reach = Mathf.Min(walked + length, MaxShorePullbackMeters);
                for (var at = Mathf.Floor(walked) + 1f; at <= reach; at += 1f)
                {
                    var t = (at - walked) / length;
                    if (IsNearSeaOrLake(water, Vector2.Lerp(points[seg], points[seg + inward], t), clear))
                        continue;
                    CutShoreEnd(road, head, seg, inward, t, synced);
                    return;
                }
                walked += length;
            }
        }

        private static void CutShoreEnd(RoadPolyline road, bool head, int seg, int inward, float t, bool synced)
        {
            var points = road.pointsXZ;
            var profile = synced ? road.profileY : null;
            var cut = Vector2.Lerp(points[seg], points[seg + inward], t);
            var cutY = synced ? Mathf.Lerp(profile[seg], profile[seg + inward], t) : 0f;
            var atVertex = t >= 1f - 1e-4f;
            if (head)
            {
                var count = atVertex ? seg + 1 : seg;
                if (count > 0)
                {
                    points.RemoveRange(1, count);
                    if (synced)
                        profile.RemoveRange(1, count);
                }
                points[0] = cut;
                if (synced)
                    profile[0] = cutY;
                return;
            }
            var start = atVertex ? seg - 1 : seg;
            var removed = points.Count - 1 - start;
            if (removed > 0)
            {
                points.RemoveRange(start, removed);
                if (synced)
                    profile.RemoveRange(start, removed);
            }
            points[^1] = cut;
            if (synced)
                profile[^1] = cutY;
        }

        private static bool IsNearSeaOrLake(HydrologyPlan water, Vector2 point, float clear)
        {
            if (IsSeaOrLake(water, point))
                return true;
            for (var i = 0; i < 8; i++)
            {
                var angle = i * Mathf.PI * 0.25f;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                if (IsSeaOrLake(water, point + dir * clear) || IsSeaOrLake(water, point + dir * clear * 0.5f))
                    return true;
            }
            return false;
        }

        private static bool IsSeaOrLake(HydrologyPlan water, Vector2 point)
        {
            var waterClass = water.WaterClass[IndexAt(water, point)];
            return waterClass == WorldWaterClass.Ocean || waterClass == WorldWaterClass.Lake;
        }

        private static bool IsFreeEnd(List<RoadPolyline> roads, int index, Vector2 end)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == index || roads[r]?.pointsXZ == null)
                    continue;
                foreach (var p in roads[r].pointsXZ)
                    if ((p - end).sqrMagnitude < FreeEndJoinMeters * FreeEndJoinMeters)
                        return false;
            }
            return true;
        }
    }
}
