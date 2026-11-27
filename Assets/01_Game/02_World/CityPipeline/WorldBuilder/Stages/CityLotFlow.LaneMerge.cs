// P9 R75: service lanes that continue each other in a straight line are one lane
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        private const float LaneJoinMeters = 0.5f;
        private const float LaneTurnDegrees = 10f;
        private const float LaneClearMeters = 1.5f;

        public static int MergeCollinearLanes(List<RoadPolyline> roads)
        {
            if (roads == null) return 0;
            var merges = 0;
            while (true)
            {
                var merged = false;
                for (var a = 0; a < roads.Count && !merged; a++)
                for (var b = a + 1; b < roads.Count && !merged; b++)
                    if (TryMerge(roads, a, b))
                    {
                        merges++;
                        merged = true;
                    }
                if (!merged) return merges;
            }
        }

        private static bool TryMerge(List<RoadPolyline> roads, int a, int b)
        {
            var laneA = roads[a];
            var laneB = roads[b];
            if (!IsLane(laneA) || !IsLane(laneB)) return false;
            if (!SharedEnd(laneA, laneB, out var endA, out var endB)) return false;
            var shared = laneA.pointsXZ[endA];
            if (!LeavesOpposite(laneA, endA, laneB, endB) || NearThirdRoad(roads, a, b, shared)) return false;
            Merge(laneA, laneB, endA, endB);
            roads.RemoveAt(b);
            return true;
        }

        private static bool IsLane(RoadPolyline road) =>
            road != null && road.isServiceLane && road.pointsXZ != null && road.pointsXZ.Count >= 2;

        // The end indices of A and B that meet within LaneJoinMeters.
        private static bool SharedEnd(RoadPolyline a, RoadPolyline b, out int endA, out int endB)
        {
            foreach (var ea in new[] { 0, a.pointsXZ.Count - 1 })
            foreach (var eb in new[] { 0, b.pointsXZ.Count - 1 })
                if (Vector2.Distance(a.pointsXZ[ea], b.pointsXZ[eb]) <= LaneJoinMeters)
                {
                    endA = ea;
                    endB = eb;
                    return true;
                }
            endA = 0;
            endB = 0;
            return false;
        }

        // The lanes leave the shared point into themselves: opposite directions keep them one straight lane.
        private static bool LeavesOpposite(RoadPolyline a, int endA, RoadPolyline b, int endB)
        {
            var da = a.pointsXZ[Inside(a, endA)] - a.pointsXZ[endA];
            var db = b.pointsXZ[Inside(b, endB)] - b.pointsXZ[endB];
            if (da.sqrMagnitude < 1e-6f || db.sqrMagnitude < 1e-6f) return false;
            return Vector2.Dot(da.normalized, db.normalized) < -Mathf.Cos(LaneTurnDegrees * Mathf.Deg2Rad);
        }

        private static int Inside(RoadPolyline lane, int end) => end == 0 ? 1 : lane.pointsXZ.Count - 2;

        private static bool NearThirdRoad(List<RoadPolyline> roads, int a, int b, Vector2 shared)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                if (i == a || i == b || roads[i]?.pointsXZ == null) continue;
                if (Touches(roads[i].pointsXZ, shared)) return true;
            }
            return false;
        }

        private static bool Touches(List<Vector2> points, Vector2 shared)
        {
            foreach (var point in points)
                if (Vector2.Distance(point, shared) <= LaneClearMeters) return true;
            for (var i = 0; i + 1 < points.Count; i++)
                if (DistanceToSegment(shared, points[i], points[i + 1]) <= LaneClearMeters) return true;
            return false;
        }

        private static void Merge(RoadPolyline a, RoadPolyline b, int endA, int endB)
        {
            var first = endA == 0 ? Reversed(a.pointsXZ) : a.pointsXZ;
            var second = endB == 0 ? b.pointsXZ : Reversed(b.pointsXZ);
            var merged = new List<Vector2>(first);
            for (var i = 1; i < second.Count; i++) merged.Add(second[i]);

            var profileA = a.profileY == null ? null : (endA == 0 ? Reversed(a.profileY) : a.profileY);
            var profileB = b.profileY == null ? null : (endB == 0 ? b.profileY : Reversed(b.profileY));
            var profile = Synced(a, profileA) && Synced(b, profileB) ? Join(profileA, profileB) : null;

            a.pointsXZ = merged;
            a.profileY = profile;
        }

        private static bool Synced(RoadPolyline road, List<float> profile) =>
            profile != null && profile.Count == road.pointsXZ.Count;

        private static List<float> Join(List<float> a, List<float> b)
        {
            var joined = new List<float>(a);
            for (var i = 1; i < b.Count; i++) joined.Add(b[i]);
            return joined;
        }

        private static List<T> Reversed<T>(List<T> source)
        {
            var reversed = new List<T>(source);
            reversed.Reverse();
            return reversed;
        }
    }
}
