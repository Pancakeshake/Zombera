using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRegionalSitePlanner
    {
        private readonly struct BusStopPlot
        {
            public readonly RoadPolyline Road;
            public readonly CampPad Pad;
            public readonly float Score;
            public readonly RegionalAccess[] Access;

            public BusStopPlot(RoadPolyline road, CampPad pad, float score, RegionalAccess[] access = null)
            {
                Road = road;
                Pad = pad;
                Score = score;
                Access = access;
            }
        }

        private static void AddBusStops(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            var targets = new List<RegionalSite>();
            foreach (var city in context.Sites.CitySites)
            {
                if (city == null)
                    continue;
                var target = city.HasHighwayEntry ? city.HighwayEntryXZ : city.CenterXZ;
                AddRegionalBusTarget(in context, sites, targets, city.StableId, city.DisplayName, target, 440f);
            }

            var total = sites.Count;
            for (var i = 0; i < total; i++)
            {
                var site = sites[i];
                if (site.Kind != RegionalSiteKind.FerryLanding)
                    continue;
                var walk = FindFerryFootPath(site);
                if (walk != null)
                    AddRegionalBusTarget(in context, sites, targets, site.Id, "Ferry terminal", walk.PointsXZ[0], 80f);
            }

            if (context.Railway != null)
                foreach (var station in context.Railway.Stations)
                    AddRegionalBusTarget(in context, sites, targets, station.SiteId, station.Name + " rail station",
                        station.FrontageXZ, 150f);
            PlaceRegionalBusBays(in context, sites, targets);
        }

        private static bool AddBusStop(in RegionalSiteContext context, List<RegionalSite> sites, ulong anchor,
            string name, Vector2 target, float radius, IReadOnlyList<RoadPolyline> candidateRoads = null, bool urban = false,
            Rect[] candidateBounds = null)
        {
            var best = new BusStopPlot(null, default, radius * radius);
            foreach (var road in candidateRoads ?? context.Roads)
            {
                if (best.Road != null && best.Score < 3600f)
                    break;
                if (road?.pointsXZ is not { Count: >= 2 } || road.isDirtTrack || road.isOrganicRiverBridge || road.widthMeters < 5.5f)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    ScanBusFrontage(in context, sites, road, i, target, candidateRoads, urban, ref best, candidateBounds);
            }
            if (best.Road == null)
                return false;

            AddBusBaySite(sites, BusStopId(context.Seed, anchor, name), name, best, urban);
            return true;
        }

        private static ulong BusStopId(int seed, ulong anchor, string name)
        {
            var hash = new StableHash64(unchecked((ulong)seed));
            hash.Append("bus-stop");
            hash.Append(name);
            hash.Append(anchor);
            return hash.Finalize();
        }

        private static void AddBusBaySite(List<RegionalSite> sites, ulong id, string name, BusStopPlot best, bool urban,
            IReadOnlyList<RegionalAccess> additionalAccess = null)
            => sites.Add(CreateBusBaySite(id, name, best, urban, additionalAccess));

        private static RegionalSite CreateBusBaySite(ulong id, string name, BusStopPlot best, bool urban,
            IReadOnlyList<RegionalAccess> additionalAccess = null)
        {
            var part = new RegionalSitePart("BusStopShelter", name, best.Pad.Outline);
            var entry = best.Access[1].PointsXZ;
            var heading = (entry[^1] - entry[^2]).normalized;
            var platform = best.Access[0].PointsXZ[^1];
            var curbSide = (best.Pad.Center - platform).normalized;
            var apron = GroundOutline(platform + curbSide * 0.6f, heading, 2.2f, 8f);
            var boarding = new RegionalSitePart("BusBoardingPlatform", name + " platform", apron);
            var kind = urban ? RegionalSiteKind.UrbanBusStop : RegionalSiteKind.BusStop;
            var access = new List<RegionalAccess>(best.Access);
            if (additionalAccess != null)
                access.AddRange(additionalAccess);
            return new RegionalSite(id, kind, best.Pad.Center, best.Pad.Outline, new[] { part, boarding }, access);
        }

        private static void ScanBusFrontage(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, int segment, Vector2 target, IReadOnlyList<RoadPolyline> streets, bool urban,
            ref BusStopPlot best, Rect[] streetBounds = null)
        {
            var from = road.pointsXZ[segment - 1];
            var to = road.pointsXZ[segment];
            var length = Vector2.Distance(from, to);
            if (length < (urban ? 19f : 28f))
                return;
            if (CampDistanceToSegmentSq(target, from, to) > best.Score + 6400f)
                return;
            var reverse = segment > road.pointsXZ.Count / 2;
            if (!urban)
                reverse = !reverse;
            ScanBusOrientation(in context, sites, road, reverse ? to : from, reverse ? from : to, target, streets, urban,
                ref best, streetBounds);
            if (urban)
                ScanBusOrientation(in context, sites, road, reverse ? from : to, reverse ? to : from, target, streets, urban,
                    ref best, streetBounds);
        }

        private static void ScanBusOrientation(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, Vector2 from, Vector2 to, Vector2 target, IReadOnlyList<RoadPolyline> streets,
            bool urban, ref BusStopPlot best, Rect[] streetBounds = null)
        {
            var axis = (to - from).normalized;
            var length = Vector2.Distance(from, to);
            var frontTarget = Vector2.Dot(target - from, axis) + 16f;
            for (var offset = -42; offset <= 42; offset += 7)
            {
                var station = urban ? Mathf.Clamp(frontTarget + offset, 25f, length + 7f) :
                    Mathf.Clamp(frontTarget + offset, 26f, length - 1f);
                var front = from + axis * station;
                RateBusShoulder(in context, sites, road, front, axis, SideOf(axis), target, streets, ref best, null, streetBounds);
                RateBusShoulder(in context, sites, road, front, axis, -SideOf(axis), target, streets, ref best, null, streetBounds);
            }
        }

        private static void RateBusShoulder(in RegionalSiteContext context, List<RegionalSite> sites, RoadPolyline road,
            Vector2 frontage, Vector2 axis, Vector2 side, Vector2 target,
            IReadOnlyList<RoadPolyline> streets, ref BusStopPlot best, BusSiteIndex siteIndex = null,
            Rect[] streetBounds = null)
        {
            BusBayPaths(frontage, axis, side, road.widthMeters, out var entry, out var exit, out var platform, out var center);
            var cost = (center - target).sqrMagnitude;
            var walkStart = frontage + axis * BusWalkStation;
            var approach = platform + (center - platform).normalized * 1.4f - side * RegionalBusVehicleLayout.DoorForwardMeters;
            if (cost >= best.Score || !ClearsBusFacilities(center, sites, 5f, siteIndex) ||
                !BusPlatformIsDry(in context, platform, center, side) ||
                !CampSegmentIsWalkable(in context, walkStart, approach, 0.22f, 1f) ||
                !TryFitCampPad(in context, center, side, 3f, 6f, 0.85f, out var pad) ||
                !BusLaneFits(in context, road, streets, sites, entry, siteIndex, streetBounds) ||
                !BusLaneFits(in context, road, streets, sites, exit, siteIndex, streetBounds))
                return;
            var access = new[]
            {
                new RegionalAccess("BusStopWalk", road.id, new[] { walkStart, approach, platform }),
                new RegionalAccess("BusBayIn", road.id, entry),
                new RegionalAccess("BusBayOut", road.id, exit)
            };
            best = new BusStopPlot(road, pad, cost, access);
        }

        private static bool BusPlatformIsDry(in RegionalSiteContext context, Vector2 platform, Vector2 center, Vector2 heading)
        {
            var axis = (center - platform).normalized;
            var middle = platform + axis * 0.6f;
            foreach (var point in GroundOutline(middle, heading, 2.2f, 8f))
                if (!IsDry(in context, point, 0.5f))
                    return false;
            return Mathf.Abs(HeightAt(in context, platform) - HeightAt(in context, center)) <= 0.75f;
        }

        private static bool ClearsBusFacilities(Vector2 point, List<RegionalSite> sites, float clearance,
            BusSiteIndex siteIndex = null)
        {
            var useIndex = siteIndex != null && siteIndex.Count == sites.Count;
            for (var i = 0; i < sites.Count; i++)
            {
                if (useIndex && !siteIndex.MayTouch(i, point, clearance))
                    continue;
                if (!ClearsBusSite(point, sites[i], clearance))
                    return false;
            }
            return true;
        }

        private static bool ClearsBusSite(Vector2 point, RegionalSite site, float clearance)
        {
            if ((site.CenterXZ - point).sqrMagnitude > 150f * 150f)
                return true;
            foreach (var part in site.Parts)
                if (part.Kind != "BusBoardingPlatform" &&
                    (FerryTrailHitsSite(point, part.Outline) || NearBayOutline(point, part.Outline, clearance)))
                    return false;
            foreach (var access in site.Access)
                if (access.Kind is "BusBayIn" or "BusBayOut" &&
                    !ClearsRegionalLine(point, access.PointsXZ, clearance + RegionalBusVehicleLayout.BayWidthMeters * 0.5f))
                    return false;
            return true;
        }

        private static bool NearBayOutline(Vector2 point, IReadOnlyList<Vector2> outline, float clearance)
        {
            for (var i = 0; i < outline.Count; i++)
                if (CampDistanceToSegmentSq(point, outline[i], outline[(i + 1) % outline.Count]) < clearance * clearance)
                    return true;
            return false;
        }
    }
}
