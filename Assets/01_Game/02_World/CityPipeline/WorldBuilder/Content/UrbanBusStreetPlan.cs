using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Exports the native street centerlines used by eligible cities for offline transit planning.</summary>
    public static class UrbanBusStreetPlan
    {
        private const int SiteRoadIdStride = 100000;

        public static IReadOnlyList<RoadPolyline> Generate(WorldSitePlan sites, CityMathRoadLayout template,
            RoadNetworkSettings settings, InlandWaterFootprintPlan water, int roadsSeed) =>
            Generate(sites, template, settings, water, roadsSeed, majorOnly: true);

        public static IReadOnlyList<RoadPolyline> Generate(WorldSitePlan sites, CityMathRoadLayout template,
            RoadNetworkSettings settings, InlandWaterFootprintPlan water, int roadsSeed, bool majorOnly)
        {
            if (sites == null || template == null)
                return Array.Empty<RoadPolyline>();
            var roads = new List<RoadPolyline>();
            var siteIndex = 0;
            foreach (var site in sites.CitySites)
            {
                if (site == null)
                    continue;
                if (!majorOnly || IsMajorCity(site))
                    AddSiteStreets(template, settings, water, roadsSeed, site, siteIndex, roads);
                siteIndex++;
            }
            return roads.AsReadOnly();
        }

        private static void AddSiteStreets(CityMathRoadLayout template, RoadNetworkSettings settings,
            InlandWaterFootprintPlan water, int roadsSeed, WorldCitySite site, int siteIndex, List<RoadPolyline> roads)
        {
            var hub = new CityHubSite
            {
                centerXZ = site.CenterXZ,
                siteType = site.SiteType,
                halfWidthMeters = site.HalfWidthMeters,
                halfDepthMeters = site.HalfDepthMeters,
                layoutSeed = site.LayoutSeed,
                generateStreetGrid = true,
                generateArterialRing = template.generateArterialRing,
                guaranteedHighwayExitCount = CitySiteTypePresets.GuaranteedExitCount(site.SiteType)
            };
            var layout = CityRegionSiteLayoutUtility.ApplySiteToLayout(template, hub);
            layout.generateHighwayExits = false;
            layout.guaranteedHighwayExitCount = 0;
            var seed = CityRegionSiteLayoutUtility.ResolveSiteSeed(hub, roadsSeed, siteIndex);
            var network = CityMathRoadLayoutGenerator.GenerateRepaired(layout, settings, seed, water);
            foreach (var road in network.Roads)
            {
                road.id += siteIndex * SiteRoadIdStride;
                roads.Add(road);
            }
        }

        internal static bool IsMajorCity(WorldCitySite site) =>
            site.SiteType is CitySiteType.City or CitySiteType.Metropolis;

        internal static int RoadGroup(int roadId) => roadId / SiteRoadIdStride;

        internal static bool IsNativeCityStreet(int roadId) => roadId % SiteRoadIdStride >= 94000;

        internal static bool BelongsToCity(RoadPolyline road, WorldCitySite city, int index)
        {
            if (road == null || road.roadClass == RoadClass.Highway || road.pointsXZ is not { Count: >= 2 } ||
                road.id < index * SiteRoadIdStride || road.id >= (index + 1) * SiteRoadIdStride)
                return false;
            var bounds = road.BoundsXZ;
            var localBounds = Rect.MinMaxRect(city.CenterXZ.x - city.HalfWidthMeters, city.CenterXZ.y - city.HalfDepthMeters,
                city.CenterXZ.x + city.HalfWidthMeters, city.CenterXZ.y + city.HalfDepthMeters);
            return bounds.xMax >= localBounds.xMin && bounds.xMin <= localBounds.xMax &&
                bounds.yMax >= localBounds.yMin && bounds.yMin <= localBounds.yMax;
        }

        internal static IReadOnlyList<RoadPolyline> SelectMajorCityStreets(WorldSitePlan sites,
            IReadOnlyList<RoadPolyline> cityRoads)
        {
            if (sites == null || cityRoads == null || cityRoads.Count == 0)
                return cityRoads;
            var eligible = new Dictionary<int, WorldCitySite>();
            var index = 0;
            foreach (var site in sites.CitySites)
            {
                if (site == null)
                    continue;
                if (IsMajorCity(site))
                    eligible.Add(index, site);
                index++;
            }
            var roads = new List<RoadPolyline>();
            foreach (var road in cityRoads)
            {
                if (road == null)
                    continue;
                var group = RoadGroup(road.id);
                if (eligible.TryGetValue(group, out var city) && BelongsToCity(road, city, group))
                    roads.Add(road);
            }
            return roads.AsReadOnly();
        }

        internal static IReadOnlyList<RoadPolyline> MergeRoads(IReadOnlyList<RoadPolyline> regional,
            IReadOnlyList<RoadPolyline> city)
        {
            if (city == null || city.Count == 0)
                return regional;
            var roads = new List<RoadPolyline>(regional ?? Array.Empty<RoadPolyline>());
            var identifiers = new HashSet<int>();
            foreach (var road in roads)
                if (road != null)
                    identifiers.Add(road.id);
            foreach (var road in city)
                if (road != null && !road.isDirtTrack && identifiers.Add(road.id))
                    roads.Add(road);
            return roads.AsReadOnly();
        }
    }
}
