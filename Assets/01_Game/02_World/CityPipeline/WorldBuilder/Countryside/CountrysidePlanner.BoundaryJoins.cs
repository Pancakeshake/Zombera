using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float BoundaryJoinMaxMeters = 40f;
        // A hedge running beside the road may turn square to meet it (a field corner); only joins that double back are refused.
        private const float BoundaryJoinMinDot = -0.15f;
        private const float BoundaryJoinHouseClearMeters = 6f;

        private static void JoinBoundariesToRoadFences(Context context)
        {
            var boundaries = context.Plan.Boundaries;
            var endpoints = new Dictionary<long, int>();
            for (var i = 0; i < boundaries.Count; i++)
            {
                var boundary = boundaries[i];
                if (boundary.Kind == "RoadFence")
                    continue;
                AddEndpoint(endpoints, boundary.A);
                AddEndpoint(endpoints, boundary.B);
            }

            var joins = new List<CountrysideBoundary>();
            for (var i = 0; i < boundaries.Count; i++)
            {
                var boundary = boundaries[i];
                if (boundary.Kind == "RoadFence")
                    continue;
                if (EndpointUse(endpoints, boundary.A) == 1)
                    CollectJoin(context, joins, boundary.A, boundary.B, boundary.Kind);
                if (EndpointUse(endpoints, boundary.B) == 1)
                    CollectJoin(context, joins, boundary.B, boundary.A, boundary.Kind);
            }

            // Append after the scans so a join never counts as another loose end.
            for (var i = 0; i < joins.Count; i++)
                boundaries.Add(joins[i]);
        }

        private static void AddEndpoint(Dictionary<long, int> endpoints, Vector2 point)
        {
            var key = EndpointKey(point);
            endpoints.TryGetValue(key, out var count);
            endpoints[key] = count + 1;
        }

        private static int EndpointUse(Dictionary<long, int> endpoints, Vector2 point)
        {
            endpoints.TryGetValue(EndpointKey(point), out var count);
            return count;
        }

        private static long EndpointKey(Vector2 point) =>
            ((long)Mathf.Round(point.x * 10f) << 32) | ((long)Mathf.Round(point.y * 10f) & 0xFFFFFFFFL);

        private static void CollectJoin(Context context, List<CountrysideBoundary> joins,
            Vector2 end, Vector2 other, string kind)
        {
            if (!ClosestRoadFencePoint(context, end, out var foot, out var distanceSq))
                return;
            if (distanceSq <= 0.25f || distanceSq > BoundaryJoinMaxMeters * BoundaryJoinMaxMeters)
                return;
            var heading = Normalize(end - other);
            var join = Normalize(foot - end);
            if (Vector2.Dot(heading, join) < BoundaryJoinMinDot)
                return;
            if (!ClearsBuildings(context, end, foot) || !JoinClearsRoads(context, end, foot))
                return;
            joins.Add(new CountrysideBoundary { Kind = kind, A = end, B = foot });
        }

        private static bool ClosestRoadFencePoint(Context context, Vector2 end, out Vector2 foot,
            out float distanceSq)
        {
            var best = float.MaxValue;
            foot = end;
            var boundaries = context.Plan.Boundaries;
            for (var i = 0; i < boundaries.Count; i++)
            {
                var boundary = boundaries[i];
                if (boundary.Kind != "RoadFence")
                    continue;
                var ab = boundary.B - boundary.A;
                var lengthSq = ab.sqrMagnitude;
                var t = lengthSq < 1e-6f
                    ? 0f
                    : Mathf.Clamp01(Vector2.Dot(end - boundary.A, ab) / lengthSq);
                var candidate = boundary.A + ab * t;
                var candidateSq = (candidate - end).sqrMagnitude;
                if (candidateSq >= best)
                    continue;
                best = candidateSq;
                foot = candidate;
            }

            distanceSq = best;
            return best < float.MaxValue;
        }

        // A missing near-side fence makes the nearest one the far side's: never hedge across the road to it.
        private static bool JoinClearsRoads(Context context, Vector2 end, Vector2 foot)
        {
            // Every <= 2 m: a road just short of the foot must not slip between samples. The foot itself sits on the fence.
            var samples = JoinSamples(end, foot);
            for (var i = 1; i < samples; i++)
            {
                if (!ClearsRoads(context, Vector2.Lerp(end, foot, (float)i / samples), 1f))
                    return false;
            }

            return true;
        }

        private static bool ClearsBuildings(Context context, Vector2 end, Vector2 foot)
        {
            var houseClearSq = BoundaryJoinHouseClearMeters * BoundaryJoinHouseClearMeters;
            foreach (var house in context.Plan.Houses)
            {
                if (SegmentDistanceSq(house.Center, end, foot) <= houseClearSq)
                    return false;
            }

            var samples = JoinSamples(end, foot);
            for (var i = 0; i <= samples; i++)
            {
                if (InsideFarmBuilding(context, Vector2.Lerp(end, foot, (float)i / samples)))
                    return false;
            }

            return true;
        }

        private static int JoinSamples(Vector2 end, Vector2 foot) =>
            Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(end, foot) / 2f));

        private static float SegmentDistanceSq(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude);
            return (a + ab * t - point).sqrMagnitude;
        }

        private static bool InsideFarmBuilding(Context context, Vector2 point)
        {
            foreach (var farmstead in context.Plan.Farmsteads)
            {
                foreach (var building in farmstead.Buildings)
                {
                    if (InsidePolygon(point, building.Corners))
                        return true;
                }
            }

            return false;
        }

        private static bool InsidePolygon(Vector2 point, Vector2[] corners)
        {
            if (corners == null || corners.Length < 3)
                return false;
            var inside = false;
            for (var i = 0; i < corners.Length; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % corners.Length];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }
    }
}
