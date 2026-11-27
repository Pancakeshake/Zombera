using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // A short trail can connect the two ferry approach roads when dry ground skirts their inlet.
    public static partial class WorldRegionalSitePlanner
    {
        private const float MaximumFerryAccessTrail = 220f;

        private static void AddFerryAccessTrail(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            var first = sites.FindIndex(site => site.Kind == RegionalSiteKind.FerryLanding);
            if (first < 0)
                return;
            var second = sites.FindIndex(first + 1, site => site.Kind == RegionalSiteKind.FerryLanding);
            if (second < 0)
                return;

            var firstAccess = FindFerryFootPath(sites[first]);
            var secondAccess = FindFerryFootPath(sites[second]);
            if (firstAccess == null || secondAccess == null || firstAccess.RoadId == secondAccess.RoadId)
                return;

            var trail = FindFerryAccessTrail(in context, sites, firstAccess, secondAccess, MaximumFerryAccessTrail);
            var limit = trail == null ? MaximumFerryAccessTrail : Vector2.Distance(trail.PointsXZ[0], trail.PointsXZ[1]);
            var reverse = FindFerryAccessTrail(in context, sites, secondAccess, firstAccess, limit);
            if (reverse != null)
                AttachFerryAccessTrail(sites, second, reverse);
            else if (trail != null)
                AttachFerryAccessTrail(sites, first, trail);
        }

        private static RegionalAccess FindFerryFootPath(RegionalSite site)
        {
            foreach (var access in site.Access)
                if (access.Kind == "FootPath" && access.PointsXZ.Count >= 2)
                    return access;
            return null;
        }

        private static void AttachFerryAccessTrail(List<RegionalSite> sites, int index, RegionalAccess trail)
        {
            var site = sites[index];
            var access = new List<RegionalAccess>(site.Access) { trail };
            sites[index] = new RegionalSite(site.Id, site.Kind, site.CenterXZ, site.Outline, site.Parts, access.AsReadOnly());
        }

        private static RegionalAccess FindFerryAccessTrail(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RegionalAccess from, RegionalAccess opposite, float limit)
        {
            var start = from.PointsXZ[0];
            var originRoad = FindFerryAccessRoad(context.Roads, from.RoadId);
            var targetRoad = FindFerryAccessRoad(context.Roads, opposite.RoadId);
            if (originRoad == null || targetRoad == null ||
                !IsDry(in context, start, originRoad.widthMeters * 0.5f + 1f))
                return null;

            Vector2? best = null;
            for (var i = 1; i < targetRoad.pointsXZ.Count; i++)
                RateFerryTrailEndings(in context, sites, originRoad, targetRoad, start, i, ref limit, ref best);
            return best.HasValue ? new RegionalAccess("FootConnector", targetRoad.id, new[] { start, best.Value }) : null;
        }

        private static RoadPolyline FindFerryAccessRoad(IReadOnlyList<RoadPolyline> roads, int roadId)
        {
            foreach (var road in roads)
                if (road?.id == roadId && road.pointsXZ is { Count: >= 2 })
                    return road;
            return null;
        }

        private static void RateFerryTrailEndings(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline origin, RoadPolyline target, Vector2 start, int index, ref float bestLength, ref Vector2? best)
        {
            var a = target.pointsXZ[index - 1];
            var b = target.pointsXZ[index];
            if (CampDistanceToSegmentSq(start, a, b) > bestLength * bestLength)
                return;

            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 6f));
            for (var i = 0; i <= steps; i++)
            {
                var end = Vector2.Lerp(a, b, (float)i / steps);
                var length = Vector2.Distance(start, end);
                if (length < 30f || length >= bestLength ||
                    !IsDry(in context, end, target.widthMeters * 0.5f + 1f) ||
                    !FerryTrailFits(in context, sites, origin, target, start, end, length))
                    continue;
                bestLength = length;
                best = end;
            }
        }

        private static bool FerryTrailFits(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline origin, RoadPolyline target, Vector2 start, Vector2 end, float length)
        {
            var forward = (end - start) / length;
            var side = new Vector2(-forward.y, forward.x);
            var steps = Mathf.CeilToInt(length);
            var run = length / steps;
            var previous = FerryTrailTread(in context, start, side);
            for (var i = 1; i <= steps; i++)
            {
                var point = Vector2.Lerp(start, end, (float)i / steps);
                var tread = FerryTrailTread(in context, point, side);
                if (!IsDry(in context, point, 2f) || Mathf.Abs(tread.x - tread.y) > 0.5f ||
                    Mathf.Abs(tread.x - previous.x) > run * 0.22f || Mathf.Abs(tread.y - previous.y) > run * 0.22f ||
                    !FerryTrailClearsInfrastructure(in context, sites, origin, target, point, i * run, (steps - i) * run))
                    return false;
                previous = tread;
            }
            return true;
        }

        private static Vector2 FerryTrailTread(in RegionalSiteContext context, Vector2 point, Vector2 side) =>
            new(HeightAt(in context, point - side), HeightAt(in context, point + side));

        private static bool FerryTrailClearsInfrastructure(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline origin, RoadPolyline target, Vector2 point, float fromStart, float fromEnd)
        {
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ == null || (road.id == origin.id && fromStart < 26f) ||
                    (road.id == target.id && fromEnd < 22f))
                    continue;
                if (!ClearsRegionalLine(point, road.pointsXZ, road.widthMeters * 0.5f + 2f))
                    return false;
            }
            if (context.Railway != null)
                foreach (var link in context.Railway.Links)
                    if (!WaterfrontClearsRail(point, link.Centerline, 6f))
                        return false;
            foreach (var site in sites)
                if (FerryTrailHitsSite(point, site.Outline))
                    return false;
            return true;
        }

        private static bool FerryTrailHitsSite(Vector2 point, IReadOnlyList<Vector2> outline)
        {
            if (outline == null || outline.Count < 3)
                return false;
            var min = outline[0];
            var max = outline[0];
            foreach (var corner in outline)
            {
                min = Vector2.Min(min, corner);
                max = Vector2.Max(max, corner);
            }
            return point.x >= min.x - 2f && point.x <= max.x + 2f &&
                point.y >= min.y - 2f && point.y <= max.y + 2f;
        }
    }
}
