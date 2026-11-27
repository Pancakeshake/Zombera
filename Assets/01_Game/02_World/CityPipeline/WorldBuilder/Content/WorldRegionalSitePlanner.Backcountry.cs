using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Reuses the proven campsite approach and hiking route to place separate wilderness facilities.
    public static partial class WorldRegionalSitePlanner
    {
        private static void AddBackcountrySites(in RegionalSiteContext context, List<RegionalSite> result)
        {
            var overlook = FindRegionalSite(result, RegionalSiteKind.Overlook);
            var camp = FindRegionalSite(result, RegionalSiteKind.Campground);
            if (overlook == null || camp == null || overlook.Access.Count == 0)
                return;
            var trail = overlook.Access[0];
            var obstacles = CollectCampObstacles(in context, camp.CenterXZ);
            AddTrailFacility(in context, result, trail, obstacles, RegionalSiteKind.Trailhead, 0.03f, 4f, 4f, 1.2f);
            AddTrailFacility(in context, result, trail, obstacles, RegionalSiteKind.RangerStation, 0.13f, 8f, 8f, 1.7f);
            AddTrailFacility(in context, result, trail, obstacles, RegionalSiteKind.Cabin, 0.33f, 8f, 10f, 1.6f);
            AddTrailFacility(in context, result, trail, obstacles, RegionalSiteKind.BackcountryShelter, 0.64f, 6f, 7f, 1.7f);
            AddTrailFacility(in context, result, trail, obstacles, RegionalSiteKind.FireLookout, 0.94f, 5f, 5f, 1.7f);
            AddAccessibleSpring(in context, result, trail, obstacles);
            if (FindRegionalSite(result, RegionalSiteKind.RangerStation) == null)
                TryCampRanger(in context, result, camp, trail.RoadId, obstacles);
        }

        private static void TryCampRanger(in RegionalSiteContext context, List<RegionalSite> result, RegionalSite camp,
            int roadId, List<CampBarrier> obstacles)
        {
            for (var span = 18; span <= 58; span += 5)
            for (var sector = 0; sector < 24; sector++)
            {
                var axis = RotateCampAxis(Vector2.right, sector, 12);
                var center = camp.CenterXZ + axis * span;
                if (!FindRangerCabin(in context, result, camp.CenterXZ, center, axis, obstacles, out var pad))
                    continue;
                var outline = pad.Outline;
                var parts = new[] { new RegionalSitePart("RangerStation", "Ranger cabin and covered shelter", outline) };
                result.Add(new RegionalSite(CreateSiteId(context.Seed, RegionalSiteKind.RangerStation, roadId),
                    RegionalSiteKind.RangerStation, center, outline, parts,
                    new[] { new RegionalAccess("FootTrail", roadId, new[] { camp.CenterXZ, center }) }));
                return;
            }
        }

        private static bool FindRangerCabin(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            Vector2 anchor, Vector2 center, Vector2 axis, List<CampBarrier> obstacles, out CampPad pad)
        {
            pad = default;
            if (!ClearsRegionalSites(center, sites, 5f) || !IsCampGround(in context, center) ||
                !CampClearsTraffic(center, obstacles, 7f) ||
                !CampSegmentIsWalkable(in context, anchor, center, 0.28f, 1f))
                return false;
            for (var angle = 0; angle < 4; angle++)
            {
                var facing = RotateCampAxis(axis, angle, 4);
                if (TryFitCampPad(in context, center, facing, 5f, 6.5f, 1.2f, out pad))
                    return true;
            }
            return false;
        }

        private static RegionalSite FindRegionalSite(IReadOnlyList<RegionalSite> sites, RegionalSiteKind kind)
        {
            foreach (var site in sites)
                if (site.Kind == kind)
                    return site;
            return null;
        }

        private static void AddTrailFacility(in RegionalSiteContext context, List<RegionalSite> result,
            RegionalAccess trail, List<CampBarrier> obstacles, RegionalSiteKind kind, float fraction,
            float width, float length, float maximumRise)
        {
            if (!FindTrailFacility(in context, result, trail, obstacles, fraction, width, length, maximumRise,
                    out var anchor, out var pad))
                return;
            var footprint = pad.Outline;
            result.Add(new RegionalSite(CreateSiteId(context.Seed, kind, trail.RoadId), kind, pad.Center, footprint,
                new[] { new RegionalSitePart(kind.ToString(), BackcountryFacilityName(kind), footprint) },
                new[] { new RegionalAccess("FootTrail", trail.RoadId, new[] { anchor, pad.Center }) }));
        }

        private static string BackcountryFacilityName(RegionalSiteKind kind) => kind switch
        {
            RegionalSiteKind.Trailhead => "Trailhead kiosk",
            RegionalSiteKind.RangerStation => "Ranger station",
            RegionalSiteKind.Cabin => "Forest cabin",
            RegionalSiteKind.BackcountryShelter => "Hikers' shelter",
            RegionalSiteKind.FireLookout => "Fire lookout tower",
            _ => kind.ToString()
        };

        private static bool FindTrailFacility(in RegionalSiteContext context, List<RegionalSite> result,
            RegionalAccess trail, List<CampBarrier> obstacles, float fraction, float width, float length,
            float maximumRise, out Vector2 bestAnchor, out CampPad bestPad)
        {
            bestAnchor = default;
            bestPad = default;
            var best = new BackcountryFacilityCandidate(width, length, maximumRise);
            var distance = 0f;
            var trailLength = BackcountryPathLength(trail.PointsXZ);
            for (var i = 1; i < trail.PointsXZ.Count; i++)
            {
                var start = trail.PointsXZ[i - 1];
                var end = trail.PointsXZ[i];
                var run = Vector2.Distance(start, end);
                if (run < 3f)
                    continue;
                SampleTrailFacility(in context, result, trail.PointsXZ, obstacles, start, end,
                    distance - trailLength * fraction, ref best);
                distance += run;
            }

            bestAnchor = best.Anchor;
            bestPad = best.Pad;
            return best.Score < float.PositiveInfinity;
        }

        private struct BackcountryFacilityCandidate
        {
            public readonly float Width;
            public readonly float Length;
            public readonly float MaximumRise;
            public float Score;
            public Vector2 Anchor;
            public CampPad Pad;

            public BackcountryFacilityCandidate(float width, float length, float maximumRise)
            {
                Width = width;
                Length = length;
                MaximumRise = maximumRise;
                Score = float.PositiveInfinity;
                Anchor = default;
                Pad = default;
            }
        }

        private static float BackcountryPathLength(IReadOnlyList<Vector2> path)
        {
            var distance = 0f;
            for (var i = 1; i < path.Count; i++)
                distance += Vector2.Distance(path[i - 1], path[i]);
            return distance;
        }

        private static void SampleTrailFacility(in RegionalSiteContext context, List<RegionalSite> sites,
            IReadOnlyList<Vector2> trail, List<CampBarrier> obstacles, Vector2 start, Vector2 end, float approach,
            ref BackcountryFacilityCandidate best)
        {
            var direction = (end - start).normalized;
            var run = Vector2.Distance(start, end);
            var samples = Mathf.CeilToInt(run / 10f);
            for (var i = 0; i <= samples; i++)
            {
                var along = run * i / samples;
                var distanceCost = Mathf.Abs(approach + along) * 0.12f;
                if (distanceCost >= best.Score)
                    continue;
                var anchor = start + direction * along;
                RateTrailFacilityAtAnchor(in context, sites, trail, obstacles, anchor, direction, distanceCost, ref best);
            }
        }

        private static void RateTrailFacilityAtAnchor(in RegionalSiteContext context, List<RegionalSite> sites,
            IReadOnlyList<Vector2> trail, List<CampBarrier> obstacles, Vector2 anchor, Vector2 forward, float score,
            ref BackcountryFacilityCandidate best)
        {
            var side = SideOf(forward);
            var setback = Mathf.Max(6f, best.Width * 0.5f + 3f);
            for (var reach = 0; reach <= 2; reach++)
            {
                var offset = side * (setback + reach * 5f);
                var offsetCost = score + reach;
                RateTrailFacility(in context, sites, trail, obstacles, anchor, forward, anchor + offset + forward * (reach * 5f), offsetCost, ref best);
                RateTrailFacility(in context, sites, trail, obstacles, anchor, forward, anchor - offset - forward * (reach * 5f), offsetCost, ref best);
            }
        }

        private static void RateTrailFacility(in RegionalSiteContext context, List<RegionalSite> sites,
            IReadOnlyList<Vector2> trail, List<CampBarrier> obstacles, Vector2 anchor, Vector2 forward, Vector2 center,
            float score, ref BackcountryFacilityCandidate best)
        {
            var clearance = Mathf.Sqrt(best.Width * best.Width + best.Length * best.Length) * 0.5f;
            if (!IsCampGround(in context, center) || !ClearsRegionalSites(center, sites, clearance + 2f) ||
                !CampClearsTraffic(center, obstacles, clearance + 2f) ||
                !ClearsRegionalLine(center, trail, best.Width * 0.5f + 1f))
                return;
            // Short steep links reach roofed facilities through steps without changing the hiking route.
            if (!CampSegmentIsWalkable(in context, anchor, center, 0.45f, 1f))
                return;
            for (var heading = -1; heading <= 1; heading++)
            {
                var axis = RotateCampAxis(forward, heading, 4);
                if (!TryFitCampPad(in context, center, axis, best.Width, best.Length, best.MaximumRise, out var pad) ||
                    score + pad.Rise >= best.Score)
                    continue;
                best.Pad = pad;
                best.Anchor = anchor;
                best.Score = score + pad.Rise;
            }
        }

        private static bool ClearsRegionalSites(Vector2 center, IReadOnlyList<RegionalSite> sites, float clearance)
        {
            foreach (var site in sites)
            {
                var low = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                var high = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                foreach (var point in site.Outline)
                {
                    low = Vector2.Min(low, point);
                    high = Vector2.Max(high, point);
                }
                if (center.x >= low.x - clearance && center.x <= high.x + clearance &&
                    center.y >= low.y - clearance && center.y <= high.y + clearance)
                    return false;
            }
            return true;
        }

        private static bool ClearsRegionalLine(Vector2 point, IReadOnlyList<Vector2> line, float clearance)
        {
            for (var i = 1; i < line.Count; i++)
                if (CampDistanceToSegmentSq(point, line[i - 1], line[i]) < clearance * clearance)
                    return false;
            return true;
        }

        private static void AddAccessibleSpring(in RegionalSiteContext context, List<RegionalSite> sites,
            RegionalAccess trail, List<CampBarrier> obstacles)
        {
            foreach (var river in context.Hydrology.Rivers)
            {
                if (river?.PointsXZ is not { Length: >= 2 } || river.Kind != RiverKind.MainStem ||
                    river.SourceLakeStableId != 0)
                    continue;
                var source = river.PointsXZ[0];
                var anchor = ClosestTrailPoint(source, trail.PointsXZ);
                if ((source - anchor).sqrMagnitude > 65f * 65f)
                    continue;

                var direction = (anchor - source).normalized;
                var point = source + direction * 18f;
                if (!ClearsRegionalSites(point, sites, 8f) || !CampClearsTraffic(point, obstacles, 7f) ||
                    !TryFitCampPad(in context, point, direction, 4f, 4f, 0.9f, out var pad) ||
                    !CampSegmentIsWalkable(in context, anchor, point, 0.24f, 2f))
                    continue;

                var outline = pad.Outline;
                var kind = RegionalSiteKind.Spring;
                sites.Add(new RegionalSite(CreateSiteId(context.Seed, kind, trail.RoadId), kind, point, outline,
                    new[] { new RegionalSitePart("Spring", "Headwater access", outline) },
                    new[] { new RegionalAccess("FootTrail", trail.RoadId, new[] { anchor, point }) }));
                return;
            }
        }

        private static Vector2 ClosestTrailPoint(Vector2 point, IReadOnlyList<Vector2> line)
        {
            var best = line[0];
            var distance = (best - point).sqrMagnitude;
            for (var i = 1; i < line.Count; i++)
            {
                var segment = line[i] - line[i - 1];
                var t = Mathf.Clamp01(Vector2.Dot(point - line[i - 1], segment) / Mathf.Max(0.001f, segment.sqrMagnitude));
                var target = line[i - 1] + t * segment;
                var toward = (point - target).sqrMagnitude;
                if (toward >= distance)
                    continue;
                distance = toward;
                best = target;
            }
            return best;
        }
    }
}
