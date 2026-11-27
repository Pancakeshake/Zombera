using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    // P15 R13 (review c009): a dead-end town street whose bare end climbs steep ground past its last lot is cut back
    // to where its lots or junctions stop. Nothing uses that stretch, and grading it leaves a road on exposed rock.
    public static partial class CityGroundModel
    {
        private const float TailLotReachMeters = 25f;
        private const float TailJoinMeters = 6f;
        private const float TailMinMeters = 60f;
        private const float TailGradePercent = 25f;
        private const int TailGradeWindowSamples = 10;

        public static int TrimSteepLotlessTails(List<RoadPolyline> roads, IEnumerable<CityGroundLot> lots,
            LandformField ground, HydrologyPlan water)
        {
            if (roads == null || ground == null)
                return 0;
            var streets = new Dictionary<Vector2Int, List<StreetSample>>();
            foreach (var sample in SampleRoads(roads))
            {
                var key = TailCell(sample.XZ);
                if (!streets.TryGetValue(key, out var list))
                    streets[key] = list = new List<StreetSample>();
                list.Add(sample);
            }

            var outlines = LotOutlines(lots);
            var trimmed = 0;
            for (var r = 0; r < roads.Count; r++)
            {
                if (!IsTrimmableStreet(roads[r]))
                    continue;
                for (var end = 0; end < 2 && roads[r].pointsXZ.Count >= 2; end++)
                {
                    // An end at a river bank is a bridge landing, or will be one once the bridge passes run.
                    if (water?.WaterClass == null || !NearRiver(water, roads[r].pointsXZ[^1]))
                        trimmed += TrimSteepEnd(roads[r], r, streets, outlines, ground) ? 1 : 0;
                    ReverseRoad(roads[r]);
                }
            }

            roads.RemoveAll(road => road.pointsXZ.Count < 2);
            return trimmed;
        }

        private static bool IsTrimmableStreet(RoadPolyline road) =>
            IsPlainStreet(road) && !road.isRegionalConnector && !road.isGradeKeptForAccess && road.pointsXZ.Count >= 2;

        private static Vector2Int TailCell(Vector2 p) =>
            new(Mathf.FloorToInt(p.x / TailJoinMeters), Mathf.FloorToInt(p.y / TailJoinMeters));

        private static bool TrimSteepEnd(RoadPolyline road, int index, Dictionary<Vector2Int, List<StreetSample>> streets,
            Dictionary<Vector2Int, List<Vector2[]>> outlines, LandformField ground)
        {
            var tail = new List<Vector2>();
            var bare = BareTailMeters(road.pointsXZ, index, streets, outlines, tail);
            if (bare < TailMinMeters || TailGrade(tail, ground) < TailGradePercent)
                return false;
            var total = 0f;
            for (var i = 1; i < road.pointsXZ.Count; i++)
                total += Vector2.Distance(road.pointsXZ[i - 1], road.pointsXZ[i]);
            CutRoad(road, total - bare);
            return true;
        }

        // Walks in from the last point in 5 m steps until a junction or a lot; returns how far it got.
        private static float BareTailMeters(List<Vector2> q, int index, Dictionary<Vector2Int, List<StreetSample>> streets,
            Dictionary<Vector2Int, List<Vector2[]>> outlines, List<Vector2> tail)
        {
            var walked = 0f;
            for (var i = q.Count - 1; i > 0; i--)
            {
                var length = Vector2.Distance(q[i], q[i - 1]);
                var steps = Mathf.Max(1, Mathf.CeilToInt(length / SplitSampleMeters));
                for (var s = 0; s < steps; s++)
                {
                    var p = Vector2.Lerp(q[i], q[i - 1], s / (float)steps);
                    if (NearOtherStreet(streets, p, index) || NearLot(outlines, p))
                        return walked + length * s / steps;
                    tail.Add(p);
                }

                walked += length;
            }

            return walked;
        }

        private static bool NearOtherStreet(Dictionary<Vector2Int, List<StreetSample>> streets, Vector2 p, int index)
        {
            var key = TailCell(p);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (!streets.TryGetValue(new Vector2Int(key.x + dx, key.y + dz), out var list))
                    continue;
                foreach (var sample in list)
                    if (sample.Road != index && Vector2.Distance(sample.XZ, p) <= TailJoinMeters)
                        return true;
            }

            return false;
        }

        private static bool NearLot(Dictionary<Vector2Int, List<Vector2[]>> outlines, Vector2 p)
        {
            var key = LotCell(p);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
                if (outlines.TryGetValue(new Vector2Int(key.x + dx, key.y + dz), out var rings) && RingNear(rings, p))
                    return true;
            return false;
        }

        private static bool RingNear(List<Vector2[]> rings, Vector2 p)
        {
            foreach (var ring in rings)
            {
                if (InsideRing(ring, p))
                    return true;
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                    if (DistanceToSegment(p, ring[j], ring[i]) <= TailLotReachMeters)
                        return true;
            }

            return false;
        }

        // Steepest ~50 m stretch of the natural ground under the tail, in percent.
        private static float TailGrade(List<Vector2> tail, LandformField ground)
        {
            var grade = 0f;
            for (var i = 0; i + TailGradeWindowSamples < tail.Count; i++)
            {
                var a = tail[i];
                var b = tail[i + TailGradeWindowSamples];
                var run = Vector2.Distance(a, b);
                if (run > 1f)
                    grade = Mathf.Max(grade, Mathf.Abs(Sample(ground, a) - Sample(ground, b)) / run * 100f);
            }

            return grade;
        }

        // Keeps the first keepMeters of the street; under 5 m there is no street left.
        private static void CutRoad(RoadPolyline road, float keepMeters)
        {
            var q = road.pointsXZ;
            var profile = road.profileY != null && road.profileY.Count == q.Count ? road.profileY : null;
            if (keepMeters < SplitSampleMeters)
            {
                q.Clear();
                profile?.Clear();
                return;
            }

            var along = 0f;
            for (var i = 1; i < q.Count; i++)
            {
                var length = Vector2.Distance(q[i - 1], q[i]);
                if (along + length < keepMeters)
                {
                    along += length;
                    continue;
                }

                var t = length > 1e-3f ? (keepMeters - along) / length : 0f;
                q[i] = Vector2.Lerp(q[i - 1], q[i], t);
                q.RemoveRange(i + 1, q.Count - i - 1);
                if (profile == null)
                    return;
                profile[i] = Mathf.Lerp(profile[i - 1], profile[i], t);
                profile.RemoveRange(i + 1, profile.Count - i - 1);
                return;
            }
        }

        private static void ReverseRoad(RoadPolyline road)
        {
            if (road.profileY != null && road.profileY.Count == road.pointsXZ.Count)
                road.profileY.Reverse();
            road.pointsXZ.Reverse();
        }
    }
}
