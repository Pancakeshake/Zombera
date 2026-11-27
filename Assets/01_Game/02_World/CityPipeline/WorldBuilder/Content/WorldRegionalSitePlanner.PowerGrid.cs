using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // WorldRegionalSitePlanner partial: power station and one grid substation at the edge of every town.
    public static partial class WorldRegionalSitePlanner
    {
        private const float PowerStationSize = 110f;
        private const float GridSubstationSize = 32f;
        private const float SubstationSampleStep = 40f;
        // Grid sites measure from the 1x core rect; lots give way to site ground (C2). Lots reach ~2x: routes pay to cross that fringe.
        private const float TownReachScale = 1f;
        private const float TownFringeScale = 2f;
        private const float TownFringeCost = 4f;

        private static void AddPowerGrid(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            var largest = LargestCity(in context);
            if (largest == null)
                return;
            var stationPlot = FindGridPlot(in context, sites, largest, PowerStationSize, largest.CenterXZ,
                new GridPlotRule(250f, 2500f, 0f, 0.05f));
            if (stationPlot.Road == null)
                return;
            var station = BuildServiceSite(context, RegionalSiteKind.PowerStation, stationPlot, PowerStationSize,
                "Turbine hall", "Switchyard", "Fuel yard",
                CreateSiteId(context.Seed, RegionalSiteKind.PowerStation, stationPlot.Road.id));
            sites.Add(station);

            foreach (var town in context.Sites.CitySites)
            {
                if (town == null || town.SiteType < CitySiteType.SmallTown)
                    continue;
                var plot = FindGridPlot(in context, sites, town, GridSubstationSize, station.CenterXZ,
                    new GridPlotRule(60f, 600f, 0.08f, 0f));
                if (plot.Road == null)
                    continue;
                sites.Add(BuildServiceSite(context, RegionalSiteKind.Substation, plot, GridSubstationSize,
                    "Transformer yard", "Switchgear", "Service parking",
                    CreateGridSiteId(context.Seed, town.StableId)));
            }
        }

        private static ServicePlot FindGridPlot(in RegionalSiteContext context, List<RegionalSite> sites,
            WorldCitySite town, float size, Vector2 gridSource, GridPlotRule rule)
        {
            var best = default(ServicePlot);
            var score = float.PositiveInfinity;
            var reach = Mathf.Max(town.HalfWidthMeters, town.HalfDepthMeters) * TownReachScale + rule.MaxEdge;
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ is not { Count: >= 2 } || road.isDirtTrack || road.isOrganicRiverBridge)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    EvaluateTownSubstationFrontage(in context, sites, road, i, town, size, gridSource, rule, reach,
                        ref best, ref score);
            }
            return best;
        }

        private static void EvaluateTownSubstationFrontage(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, int segment, WorldCitySite town, float size, Vector2 gridSource, GridPlotRule rule,
            float reach, ref ServicePlot best, ref float score)
        {
            var a = road.pointsXZ[segment - 1];
            var delta = road.pointsXZ[segment] - a;
            var length = delta.magnitude;
            if (length < 25f || Vector2.Distance(a + delta * 0.5f, town.CenterXZ) > reach)
                return;
            var outward = SideOf(delta / length);
            var count = Mathf.Clamp(Mathf.CeilToInt(length / SubstationSampleStep), 1, 150);
            for (var i = 0; i < count; i++)
            {
                var frontage = a + delta * ((i + 0.5f) / count);
                RateTownSubstationPlot(in context, sites, new ServicePlot(road, frontage, outward, size), town, size,
                    gridSource, rule, ref best, ref score);
                RateTownSubstationPlot(in context, sites, new ServicePlot(road, frontage, -outward, size), town, size,
                    gridSource, rule, ref best, ref score);
            }
        }

        private static void RateTownSubstationPlot(in RegionalSiteContext context, List<RegionalSite> sites,
            ServicePlot plot, WorldCitySite town, float size, Vector2 gridSource, GridPlotRule rule,
            ref ServicePlot best, ref float score)
        {
            var townEdge = SettlementEdgeDistance(plot.Center, town);
            if (townEdge < rule.MinEdge || townEdge > rule.MaxEdge ||
                TownReachDistance(in context, plot.Center) < rule.MinEdge ||
                !IsDry(in context, plot.Center, 3f) ||
                !ServiceSiteHasSpace(sites, plot.Center, size, RegionalSiteKind.Substation))
                return;
            var drivewayEnd = ResolveServiceAccessEnd(plot, size);
            if (!TryFitCampPad(in context, plot.Center, plot.Outward, size, size, size * 0.14f, out var pad) ||
                !CampSegmentIsWalkable(in context, plot.Frontage, drivewayEnd, 0.16f, 3f) ||
                !ClearsServiceInfrastructure(in context, plot, drivewayEnd, size * 0.71f))
                return;
            var candidate = townEdge * 0.2f +
                rule.SourceWeight * Vector2.Distance(plot.Center, gridSource) +
                rule.WaterWeight * Mathf.Abs(WaterDistanceAt(in context, plot.Center) - 160f) + pad.Rise;
            if (candidate >= score)
                return;
            score = candidate;
            best = plot;
        }

        private static float WaterDistanceAt(in RegionalSiteContext context, Vector2 point)
        {
            var hydrology = context.Hydrology;
            var local = (point - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            var x = Mathf.FloorToInt(local.x);
            var z = Mathf.FloorToInt(local.y);
            if (x < 0 || z < 0 || x >= hydrology.Width || z >= hydrology.Height)
                return 5000f;
            var distance = hydrology.DistanceToWaterMeters[hydrology.Index(x, z)];
            return float.IsNaN(distance) || float.IsInfinity(distance) ? 5000f : distance;
        }

        private static float SettlementEdgeDistance(Vector2 point, WorldCitySite city)
        {
            var offset = point - city.CenterXZ;
            return Mathf.Max(Mathf.Abs(offset.x) - city.HalfWidthMeters * TownReachScale,
                Mathf.Abs(offset.y) - city.HalfDepthMeters * TownReachScale);
        }

        private static float TownReachDistance(in RegionalSiteContext context, Vector2 point)
        {
            var nearest = float.PositiveInfinity;
            foreach (var city in context.Sites.CitySites)
            {
                if (city != null)
                    nearest = Mathf.Min(nearest, SettlementEdgeDistance(point, city));
            }

            return nearest;
        }

        private static WorldCitySite LargestCity(in RegionalSiteContext context)
        {
            WorldCitySite largest = null;
            var area = 0f;
            foreach (var city in context.Sites.CitySites)
            {
                if (city == null)
                    continue;
                var cityArea = city.HalfWidthMeters * city.HalfDepthMeters;
                if (largest != null && (city.SiteType < largest.SiteType ||
                    city.SiteType == largest.SiteType && cityArea <= area))
                    continue;
                largest = city;
                area = cityArea;
            }
            return largest;
        }

        private static ulong CreateGridSiteId(int seed, ulong townStableId)
        {
            var hash = new StableHash64(unchecked((ulong)seed));
            hash.Append("power-grid");
            hash.Append(townStableId);
            return hash.Finalize();
        }

        private readonly struct GridPlotRule
        {
            public readonly float MinEdge;
            public readonly float MaxEdge;
            public readonly float SourceWeight;
            public readonly float WaterWeight;

            public GridPlotRule(float minEdge, float maxEdge, float sourceWeight, float waterWeight)
            {
                MinEdge = minEdge;
                MaxEdge = maxEdge;
                SourceWeight = sourceWeight;
                WaterWeight = waterWeight;
            }
        }
    }
}
