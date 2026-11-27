using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Uses a bounded local walking search and terrain-visible views to select the overlook.
    public static partial class WorldRegionalSitePlanner
    {
        private const int TrailGridRadius = 40;
        private const int TrailGridWidth = TrailGridRadius * 2 + 1;
        private const float TrailStep = 15f;
        private const float TrailGrade = 0.28f;
        private const float TrailBarrierClearance = 5f;
        private static readonly Vector2Int[] TrailNeighbors =
        {
            new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
            new(1, 1), new(-1, 1), new(1, -1), new(-1, -1)
        };
        private static readonly float[] ViewDistances = { 45f, 85f, 135f, 195f, 260f, 320f };

        private readonly struct CampBarrier
        {
            public readonly Vector2 Start;
            public readonly Vector2 End;
            public readonly float HalfWidth;

            public CampBarrier(Vector2 start, Vector2 end, float halfWidth)
            {
                Start = start;
                End = end;
                HalfWidth = halfWidth;
            }
        }

        private sealed class CampTrailSearch
        {
            public readonly Vector2 Origin;
            public readonly CampBarrierIndex Barriers;
            public readonly float[] Costs = new float[TrailGridWidth * TrailGridWidth];
            public readonly int[] Parents = new int[TrailGridWidth * TrailGridWidth];
            public readonly byte[] Ground = new byte[TrailGridWidth * TrailGridWidth];
            public readonly bool[] Visited = new bool[TrailGridWidth * TrailGridWidth];
            public readonly BiomeFrontierHeap Frontier = new(128);
            public int Best = -1;
            public float BestScore = float.NegativeInfinity;
            public Vector2 ViewDirection;

            public CampTrailSearch(Vector2 origin, List<CampBarrier> obstacles)
            {
                Origin = origin;
                Barriers = new CampBarrierIndex(obstacles, TrailBarrierClearance);
                System.Array.Fill(Costs, float.PositiveInfinity);
                System.Array.Fill(Parents, -1);
                var center = TrailGridRadius * TrailGridWidth + TrailGridRadius;
                Costs[center] = 0f;
                Frontier.Push(center, 0f, (uint)center);
            }

            public Vector2 Point(int index) => Origin + new Vector2(
                (index % TrailGridWidth - TrailGridRadius) * TrailStep,
                (index / TrailGridWidth - TrailGridRadius) * TrailStep);
        }

        private static RegionalSite FindCampOverlook(in RegionalSiteContext context, RegionalSite camp, int roadId,
            List<CampBarrier> obstacles)
        {
            var search = new CampTrailSearch(camp.CenterXZ, obstacles);
            while (search.Frontier.TryPop(out var current))
            {
                if (search.Visited[current])
                    continue;
                search.Visited[current] = true;
                var point = search.Point(current);
                RateOverlook(in context, search, current, point);
                ExpandTrail(in context, search, current, point);
            }

            if (search.Best < 0)
                return null;
            var end = search.Point(search.Best);
            var path = BuildFootTrail(in context, search);
            var deck = GroundOutline(end, search.ViewDirection, 12f, 8f);
            var parts = new[] { new RegionalSitePart("Viewpoint", "Scenic viewpoint", deck) };
            return new RegionalSite(CreateSiteId(context.Seed, RegionalSiteKind.Overlook, roadId),
                RegionalSiteKind.Overlook, end, deck, parts,
                new[] { new RegionalAccess("FootTrail", roadId, path) });
        }

        private static void ExpandTrail(in RegionalSiteContext context, CampTrailSearch search, int current,
            Vector2 point)
        {
            var x = current % TrailGridWidth;
            var z = current / TrailGridWidth;
            var height = HeightAt(in context, point);
            foreach (var direction in TrailNeighbors)
            {
                var nx = x + direction.x;
                var nz = z + direction.y;
                if (nx < 0 || nx >= TrailGridWidth || nz < 0 || nz >= TrailGridWidth)
                    continue;
                var next = nz * TrailGridWidth + nx;
                if (search.Visited[next])
                    continue;
                var destination = search.Point(next);
                if (!IsTrailGround(in context, search, next, destination))
                    continue;

                var step = Vector2.Distance(point, destination);
                var rise = Mathf.Abs(HeightAt(in context, destination) - height) / step;
                var cost = search.Costs[current] + step * (1f + rise * 2f);
                if (cost > 1200f || cost >= search.Costs[next] ||
                    !CanTraverseTrail(in context, search, point, destination))
                    continue;
                search.Costs[next] = cost;
                search.Parents[next] = current;
                search.Frontier.Push(next, -cost, (uint)next);
            }
        }

        private static bool IsTrailGround(in RegionalSiteContext context, CampTrailSearch search, int next,
            Vector2 point)
        {
            if (search.Ground[next] != 0)
                return search.Ground[next] == 1;
            var clear = IsDry(in context, point, 2f) && IsCampGround(in context, point) &&
                        search.Barriers.Clears(point, TrailBarrierClearance);
            search.Ground[next] = (byte)(clear ? 1 : 2);
            return clear;
        }

        private static bool CanTraverseTrail(in RegionalSiteContext context, CampTrailSearch search,
            Vector2 start, Vector2 end)
        {
            if (!CampSegmentIsWalkable(in context, start, end, TrailGrade, 2f))
                return false;
            var samples = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(start, end) / 4f));
            for (var i = 1; i < samples; i++)
            {
                var point = Vector2.Lerp(start, end, i / (float)samples);
                if (!search.Barriers.Clears(point, 2f) || !IsCampGround(in context, point))
                    return false;
            }

            return true;
        }

        private static void RateOverlook(in RegionalSiteContext context, CampTrailSearch search, int current,
            Vector2 point)
        {
            var distance = (point - search.Origin).sqrMagnitude;
            if (distance < 105f * 105f || distance > 570f * 570f)
                return;
            var height = HeightAt(in context, point);
            var gain = height - HeightAt(in context, search.Origin);
            if (gain < 12f)
                return;

            var view = BestView(in context, point, height, out var facing);
            if (view < 0.06f || !TryFitCampPad(in context, point, facing, 12f, 8f, 3f, out _))
                return;
            var score = gain * 0.7f + view * 150f - search.Costs[current] * 0.03f;
            if (score <= search.BestScore)
                return;
            search.Best = current;
            search.BestScore = score;
            search.ViewDirection = facing;
        }

        private static float BestView(in RegionalSiteContext context, Vector2 point, float height, out Vector2 facing)
        {
            facing = Vector2.right;
            var best = float.NegativeInfinity;
            for (var direction = 0; direction < 12; direction++)
            {
                var axis = RotateCampAxis(Vector2.right, direction, 6);
                var openness = float.PositiveInfinity;
                foreach (var distance in ViewDistances)
                {
                    var other = HeightAt(in context, point + axis * distance);
                    openness = Mathf.Min(openness, (height + 1.6f - other) / distance);
                }

                if (openness <= best)
                    continue;
                best = openness;
                facing = axis;
            }

            return best;
        }

        private static IReadOnlyList<Vector2> BuildFootTrail(in RegionalSiteContext context, CampTrailSearch search)
        {
            var points = new List<Vector2>(64);
            for (var current = search.Best; current >= 0; current = search.Parents[current])
                points.Add(search.Point(current));
            points.Reverse();
            var result = new List<Vector2>(points.Count) { points[0] };
            for (var next = 1; next < points.Count - 1; next++)
            {
                if (!CanTraverseTrail(in context, search, result[^1], points[next + 1]))
                    result.Add(points[next]);
            }

            result.Add(points[^1]);
            return result.AsReadOnly();
        }

        private static bool CampSegmentIsWalkable(in RegionalSiteContext context, Vector2 start, Vector2 end,
            float maximumGrade, float clearance)
        {
            var count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / 4f));
            var run = Vector2.Distance(start, end) / count;
            var height = HeightAt(in context, start);
            for (var i = 1; i <= count; i++)
            {
                var point = Vector2.Lerp(start, end, i / (float)count);
                var nextHeight = HeightAt(in context, point);
                if (!IsDry(in context, point, clearance) || Mathf.Abs(nextHeight - height) > run * maximumGrade)
                    return false;
                height = nextHeight;
            }

            return true;
        }

        private static List<CampBarrier> CollectCampObstacles(in RegionalSiteContext context, Vector2 origin)
        {
            var barriers = new List<CampBarrier>();
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ == null)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    AddCampBarrier(origin, road.pointsXZ[i - 1], road.pointsXZ[i], road.widthMeters * 0.5f, barriers);
            }

            if (context.Railway == null)
                return barriers;
            foreach (var link in context.Railway.Links)
            {
                for (var i = 1; i < link.Centerline.Count; i++)
                {
                    var a = link.Centerline[i - 1];
                    var b = link.Centerline[i];
                    AddCampBarrier(origin, new Vector2(a.x, a.z), new Vector2(b.x, b.z), 4f, barriers);
                }
            }

            return barriers;
        }

        private static void AddCampBarrier(Vector2 origin, Vector2 start, Vector2 end, float halfWidth,
            List<CampBarrier> barriers)
        {
            if (CampDistanceToSegmentSq(origin, start, end) < 920f * 920f)
                barriers.Add(new CampBarrier(start, end, halfWidth));
        }

        private static bool CampClearsTraffic(Vector2 point, List<CampBarrier> obstacles, float clearance)
        {
            foreach (var obstacle in obstacles)
            {
                var distance = obstacle.HalfWidth + clearance;
                if (CampDistanceToSegmentSq(point, obstacle.Start, obstacle.End) < distance * distance)
                    return false;
            }
            return true;
        }

        private static float CampDistanceToSegmentSq(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, delta) / Mathf.Max(0.001f, delta.sqrMagnitude));
            return (point - a - delta * t).sqrMagnitude;
        }
    }
}
