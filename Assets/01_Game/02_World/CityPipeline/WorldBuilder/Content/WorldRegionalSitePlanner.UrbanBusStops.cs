using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Selects stops near the city center, highway transfer and surrounding districts.
    public static partial class WorldRegionalSitePlanner
    {
        private static readonly (string Name, Vector2 Direction)[] UrbanBusDistricts =
        {
            ("Central", Vector2.zero), ("North", Vector2.up), ("South", Vector2.down),
            ("East", Vector2.right), ("West", Vector2.left)
        };

        private static void AddUrbanBusStops(in RegionalSiteContext context, List<RegionalSite> sites,
            IReadOnlyList<RoadPolyline> cityRoads)
        {
            if (cityRoads == null || cityRoads.Count == 0)
                return;
            var roads = UrbanBusStreetPlan.MergeRoads(context.Roads, cityRoads);
            var streetContext = new RegionalSiteContext(context.Seed, context.Field, context.Hydrology,
                context.Sites, roads, context.Railway, context.Biomes);
            var index = 0;
            foreach (var city in context.Sites.CitySites)
            {
                if (city == null)
                    continue;
                if (UrbanBusStreetPlan.IsMajorCity(city))
                {
                    AddCityBusStops(in streetContext, city, sites, cityRoads, index);
                    AddOppositeCityBusBay(in streetContext, city, sites, index);
                }
                index++;
            }
        }


        private static void AddCityBusStops(in RegionalSiteContext context, WorldCitySite city, List<RegionalSite> sites,
            IReadOnlyList<RoadPolyline> cityRoads, int index)
        {
            var candidates = new List<RoadPolyline>();
            foreach (var road in cityRoads)
                if (UrbanBusStreetPlan.BelongsToCity(road, city, index) && road.widthMeters >= 7f)
                    candidates.Add(road);
            if (candidates.Count == 0)
                return;
            var candidateBounds = new Rect[candidates.Count];
            for (var i = 0; i < candidates.Count; i++)
                candidateBounds[i] = candidates[i].BoundsXZ;

            if (city.HasHighwayEntry)
                AddBusStop(in context, sites, city.StableId, city.DisplayName + " interchange",
                    CityInterchangeTarget(city, sites), 520f, candidates, true, candidateBounds);
            var extents = new Vector2(city.HalfWidthMeters, city.HalfDepthMeters) * 0.42f;
            foreach (var district in UrbanBusDistricts)
            {
                var target = city.CenterXZ + Vector2.Scale(extents, district.Direction);
                AddBusStop(in context, sites, city.StableId, city.DisplayName + " " + district.Name,
                    target, 480f, candidates, true, candidateBounds);
            }
        }

        private static Vector2 CityInterchangeTarget(WorldCitySite city, IReadOnlyList<RegionalSite> sites)
        {
            var target = city.HighwayEntryXZ;
            var distance = 520f * 520f;
            foreach (var site in sites)
            {
                if (site.Kind != RegionalSiteKind.BusStop ||
                    !RegionalBusVehicleLayout.TryGetBay(site, out var bay))
                    continue;
                var gap = (bay.PlatformXZ - city.HighwayEntryXZ).sqrMagnitude;
                if (gap >= distance)
                    continue;
                target = bay.PlatformXZ;
                distance = gap;
            }
            return target;
        }
    }
}
