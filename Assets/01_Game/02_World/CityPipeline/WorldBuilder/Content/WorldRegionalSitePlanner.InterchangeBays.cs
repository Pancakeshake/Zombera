using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Puts the city bay beside the regional bay so each bus can leave in its required direction.
    public static partial class WorldRegionalSitePlanner
    {
        private static void AddOppositeCityBusBay(in RegionalSiteContext context, WorldCitySite city,
            List<RegionalSite> sites, int roadGroup)
        {
            var regional = FindRegionalCityBay(city, sites);
            if (regional == null || !RegionalBusVehicleLayout.TryGetBay(regional, out var bay))
                return;
            var road = FindFerryAccessRoad(context.Roads, bay.Entry.RoadId);
            if (road == null)
                return;
            var entry = bay.Entry.PointsXZ;
            var axis = (entry[1] - entry[0]).normalized;
            var walk = FindBusTransferWalk(regional);
            var best = FindOppositeCityBay(in context, sites, road, walk, bay.PlatformXZ, -axis);
            if (best.Road == null)
                return;
            var name = city.DisplayName + " local interchange";
            var marker = new RegionalAccess(RegionalBusVehicleLayout.UrbanTransferPrefix +
                roadGroup.ToString(CultureInfo.InvariantCulture), road.id,
                new[] { best.Access[1].PointsXZ[0], best.Access[2].PointsXZ[^1] });
            var crossing = MakeInterchangeWalk(in context, sites, road, walk, best);
            var extra = crossing == null ? new[] { marker } : new[] { marker, crossing };
            AddBusBaySite(sites, BusStopId(context.Seed, city.StableId, name), name, best, true, extra);
        }

        private static RegionalSite FindRegionalCityBay(WorldCitySite city, List<RegionalSite> sites)
        {
            foreach (var site in sites)
                if (site.Kind == RegionalSiteKind.BusStop && site.Parts.Count > 0 && site.Parts[0].Name == city.DisplayName)
                    return site;
            return null;
        }

        private static BusStopPlot FindOppositeCityBay(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, RegionalAccess walk, Vector2 platform, Vector2 expectedAxis)
        {
            var best = new BusStopPlot(null, default, 210f * 210f);
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                var start = road.pointsXZ[i - 1];
                var end = road.pointsXZ[i];
                var run = end - start;
                if (run.sqrMagnitude < 28f * 28f || CampDistanceToSegmentSq(walk.PointsXZ[0], start, end) > 210f * 210f)
                    continue;
                if (Vector2.Dot(expectedAxis, run) < 0f)
                    (start, end) = (end, start);
                ScanBusOrientation(in context, sites, road, start, end, platform, null, false, ref best);
            }
            return best;
        }

        private static RegionalAccess MakeInterchangeWalk(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline road, RegionalAccess regionalWalk, BusStopPlot plot)
        {
            var from = plot.Access[0].PointsXZ[0];
            var to = regionalWalk.PointsXZ[0];
            var run = to - from;
            var distance = run.magnitude;
            if (distance < 12f || distance > 190f)
                return null;
            var forward = run / distance;
            var side = SideOf(forward) * (road.widthMeters * 0.5f + 1.5f);
            foreach (var offset in new[] { side, -side })
            {
                var first = from + offset + forward * 6f;
                var second = to + offset - forward * 6f;
                if (CampSegmentIsWalkable(in context, from, first, 0.16f, 1.5f) &&
                    CampSegmentIsWalkable(in context, first, second, 0.16f, 1.5f) &&
                    CampSegmentIsWalkable(in context, second, to, 0.16f, 1.5f) &&
                    ShoreApproachClearsOthers(in context, road, first, second) &&
                    TransferShoulderClearsBays(sites, plot, first, second))
                    return new RegionalAccess("FootConnector", road.id, new[] { from, first, second, to });
            }
            return null;
        }

        private static bool TransferShoulderClearsBays(IReadOnlyList<RegionalSite> sites, BusStopPlot plot,
            Vector2 start, Vector2 end)
        {
            var steps = Mathf.CeilToInt(Vector2.Distance(start, end) / 1.5f);
            var clearance = RegionalBusVehicleLayout.BayWidthMeters * 0.5f + 1f;
            for (var i = 0; i <= steps; i++)
            {
                var point = Vector2.Lerp(start, end, i / (float)steps);
                if (!ClearsTransferBays(sites, point) || !ClearsRegionalLine(point, plot.Access[1].PointsXZ, clearance) ||
                    !ClearsRegionalLine(point, plot.Access[2].PointsXZ, clearance))
                    return false;
            }
            return true;
        }
    }
}
