using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Plans roadside and backcountry destinations from the settled world layout.</summary>
    public static partial class WorldRegionalSitePlanner
    {
        public static IReadOnlyList<RegionalSite> Plan(int seed, LandformField field, HydrologyPlan hydrology,
            WorldSitePlan sites, IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway) =>
            Plan(seed, field, hydrology, sites, roads, railway, null);

        public static IReadOnlyList<RegionalSite> Plan(int seed, LandformField field, HydrologyPlan hydrology,
            WorldSitePlan sites, IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway, BiomeField biomes) =>
            Plan(seed, field, hydrology, sites, roads, railway, biomes, null);

        public static IReadOnlyList<RegionalSite> Plan(int seed, LandformField field, HydrologyPlan hydrology,
            WorldSitePlan sites, IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway, BiomeField biomes,
            IReadOnlyList<RoadPolyline> cityRoads) => Plan(seed, field, hydrology, sites, roads, railway, biomes,
                cityRoads, null, null);

        public static IReadOnlyList<RegionalSite> Plan(int seed, LandformField field, HydrologyPlan hydrology,
            WorldSitePlan sites, IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway, BiomeField biomes,
            IReadOnlyList<RoadPolyline> cityRoads, IReadOnlyList<MountainTunnel> tunnels,
            IReadOnlyList<WaterCrossing> crossings)
        {
            if (field == null || hydrology == null || sites == null || roads == null || roads.Count == 0)
                return Array.Empty<RegionalSite>();

            var context = new RegionalSiteContext(seed, field, hydrology, sites, roads, railway, biomes, tunnels, crossings,
                SeaLevelOf(hydrology));
            var result = new List<RegionalSite>();
            var fuel = FindFuelStop(in context);
            if (fuel != null)
                result.Add(fuel);

            AddCampgrounds(in context, result, fuel);
            AddHighwayServices(in context, result);
            AddWorkingCountryside(in context, result);
            AddBackcountrySites(in context, result);
            AddWaterfrontSites(in context, result);
            AddUtilitiesAndIndustry(in context, result);
            AddEmergencySites(in context, result);
            AddSurvivorSites(in context, result);
            AddFerryAccessTrail(in context, result);
            AddFerryTerminals(in context, result);
            AddBusStops(in context, result);
            AddUrbanBusStops(in context, result, cityRoads);
            AddHarborJetties(in context, result, cityRoads);
            AddPowerGrid(in context, result);
            AddWaterWorks(in context, result);
            return result.AsReadOnly();
        }

        public static IReadOnlyList<WorldPoiRecord> CreatePoiRecords(IReadOnlyList<RegionalSite> sites)
        {
            var records = new List<WorldPoiRecord>(sites.Count);
            foreach (var site in sites)
            {
                var min = site.Outline[0];
                var max = min;
                foreach (var point in site.Outline)
                {
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                }
                records.Add(new WorldPoiRecord
                {
                    StableId = site.Id,
                    EntryId = site.Kind.ToString(),
                    MapMarkerId = RegionalBusVehicleLayout.IsBusStop(site.Kind) ? site.Parts[0].Name : site.Kind.ToString(),
                    PositionXZ = site.CenterXZ,
                    FootprintMeters = max - min,
                    RegionalAccessRoadId = site.Access.Count > 0 ? site.Access[0].RoadId : 0
                });
            }
            return records;
        }

        private static ulong CreateSiteId(int seed, RegionalSiteKind kind, int roadId)
        {
            var hash = new StableHash64(unchecked((ulong)seed));
            hash.Append("regional-sites");
            hash.Append((int)kind);
            hash.Append(roadId);
            return hash.Finalize();
        }

        /// <summary>Sea level from the plan's ocean cells; the water class alone can call a low basin dry.</summary>
        private static float SeaLevelOf(HydrologyPlan hydrology)
        {
            if (hydrology?.WaterClass == null)
                return float.MinValue;
            for (var i = 0; i < hydrology.WaterClass.Length; i++)
                if (hydrology.WaterClass[i] == WorldWaterClass.Ocean)
                    return hydrology.SurfaceWorldY[i];
            return float.MinValue;
        }

        private static bool IsDry(in RegionalSiteContext context, Vector2 point, float clearance = 0f)
        {
            if (HeightAt(in context, point) <= context.SeaLevelWorldY)
                return false;
            var water = context.Hydrology;
            var low = (point - Vector2.one * clearance - water.OriginXZ) / water.CellSizeMeters;
            var high = (point + Vector2.one * clearance - water.OriginXZ) / water.CellSizeMeters;
            var x0 = Mathf.FloorToInt(low.x);
            var z0 = Mathf.FloorToInt(low.y);
            var x1 = Mathf.FloorToInt(high.x);
            var z1 = Mathf.FloorToInt(high.y);
            if (x0 < 0 || z0 < 0 || x1 >= water.Width || z1 >= water.Height)
                return false;
            for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var index = water.Index(x, z);
                    if (water.WaterClass[index] != WorldWaterClass.None || water.DepthMeters[index] > 0f ||
                        water.IsMouthKeepOpen(index))
                        return false;
                }
            return true;
        }

        private static float HeightAt(in RegionalSiteContext context, Vector2 point) =>
            LandformFieldSampling.SampleBilinear(context.Field, point.x, point.y);

        private readonly struct RegionalSiteContext
        {
            public readonly int Seed;
            public readonly LandformField Field;
            public readonly HydrologyPlan Hydrology;
            public readonly WorldSitePlan Sites;
            public readonly IReadOnlyList<RoadPolyline> Roads;
            public readonly WorldRailPlan Railway;
            public readonly BiomeField Biomes;
            public readonly IReadOnlyList<MountainTunnel> Tunnels;
            public readonly IReadOnlyList<WaterCrossing> Crossings;
            public readonly Rect[] ShoreRoadBounds;
            public readonly Rect[] ShoreRailBounds;
            public readonly ShoreRoadGrid ShoreRoads;
            public readonly float SeaLevelWorldY;

            public RegionalSiteContext(int seed, LandformField field, HydrologyPlan hydrology, WorldSitePlan sites,
                IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway, BiomeField biomes)
                : this(seed, field, hydrology, sites, roads, railway, biomes, null, null, SeaLevelOf(hydrology)) { }

            public RegionalSiteContext(int seed, LandformField field, HydrologyPlan hydrology, WorldSitePlan sites,
                IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway, BiomeField biomes, IReadOnlyList<MountainTunnel> tunnels,
                IReadOnlyList<WaterCrossing> crossings)
                : this(seed, field, hydrology, sites, roads, railway, biomes, tunnels, crossings, SeaLevelOf(hydrology)) { }

            public RegionalSiteContext(int seed, LandformField field, HydrologyPlan hydrology, WorldSitePlan sites,
                IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway, BiomeField biomes, IReadOnlyList<MountainTunnel> tunnels,
                IReadOnlyList<WaterCrossing> crossings, float seaLevelWorldY)
            {
                SeaLevelWorldY = seaLevelWorldY;
                Seed = seed;
                Field = field;
                Hydrology = hydrology;
                Sites = sites;
                Roads = roads;
                Railway = railway;
                Biomes = biomes;
                Tunnels = tunnels;
                Crossings = crossings;
                ShoreRoadBounds = new Rect[roads?.Count ?? 0];
                for (var i = 0; i < ShoreRoadBounds.Length; i++)
                    ShoreRoadBounds[i] = roads[i]?.BoundsXZ ?? default;
                ShoreRoads = new ShoreRoadGrid(roads, ShoreRoadBounds);
                ShoreRailBounds = new Rect[railway?.Links.Count ?? 0];
                for (var i = 0; i < ShoreRailBounds.Length; i++)
                    ShoreRailBounds[i] = ShoreRailBoundsXZ(railway.Links[i].Centerline);
            }
        }
    }
}
