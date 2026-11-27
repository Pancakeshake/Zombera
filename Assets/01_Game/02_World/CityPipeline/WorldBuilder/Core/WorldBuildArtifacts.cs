using System.Collections.Generic;
using Zombera.World.Roads;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Mutable bag of whole-artifact replacements produced by pipeline stages.</summary>
    public sealed partial class WorldBuildArtifacts
    {
        public WorldPlan Plan { get; private set; }
        public LandformField Landforms { get; private set; }
        public OrogenPlan Orogen { get; private set; }
        public HydrologyPlan Hydrology { get; private set; }
        public BiomeField Biomes { get; private set; }
        public WorldSitePlan Sites { get; private set; }
        /// <summary>Arterial+margin flat cores reserved during planning-field generation.</summary>
        public IReadOnlyList<CityFlattenPad> CityPads { get; private set; }
        public RoadNetworkRuntime Roads { get; private set; }
        public IReadOnlyList<WaterCrossing> Crossings { get; private set; }
        public IReadOnlyList<MountainTunnel> Tunnels { get; private set; }
        public WorldRailPlan Railway { get; private set; }
        public IReadOnlyList<RegionalSite> RegionalSites { get; private set; }

        public IReadOnlyList<RoadPolyline> CityGeneratedRoads { get; private set; }

        /// <summary>
        ///     True after Refine (or equivalent) carved+baked highway corridors to Unity heightmaps.
        ///     Used to fail-closed Roads-stage heightmap write skips.
        /// </summary>
        public bool HighwayCorridorsBakedPostRefine { get; private set; }

        /// <summary>
        ///     True after PaintNaturalSurfaces composed district/lot urban stamps
        ///     so GenerateLotTerrain can early-out the alphamap overwrite.
        /// </summary>
        public bool LotTerrainComposedDuringPaint { get; private set; }

        /// <summary>
        ///     Precision river cross-section, applied at terrain heightmap resolution by
        ///     <c>LandformHeightmapBaker</c> so later scoped or full rebakes cannot restore the coarse trench.
        /// </summary>
        /// <remarks>
        ///     Held as an artifact rather than a stage-local, because three later stages rebake terrain from the
        ///     planning field - PlanInterCityHighways, ApplyCityPads and ResolveMountainTunnels - and every one of
        ///     them would otherwise write the 15 m trench back over the 39 m opening.
        /// </remarks>
        public InlandWaterHeightmapOverlay InlandWaterOverlay { get; private set; }

        public void SetPlan(WorldPlan plan) => Plan = plan;
        public void SetLandforms(LandformField landforms)
        {
            var isRegen = !ReferenceEquals(Landforms, landforms);
            Landforms = landforms;
            SetRailway(null);
            HighwayCorridorsBakedPostRefine = false;
            LotTerrainComposedDuringPaint = false;
            // The overlay is a function of the pre-carve ground, so any landform replacement invalidates it.
            SetInlandWaterOverlay(null);
            SetTunnels(null);
            // Full landform regen invalidates stamped cores; in-place mutate keeps them.
            if (isRegen)
                SetCityPads(null);
        }
        public void SetOrogen(OrogenPlan orogen) => Orogen = orogen;
        public void SetHydrology(HydrologyPlan hydrology)
        {
            Hydrology = hydrology;
            SetRailway(null);
            // The overlay is derived from a hydrology plan's footprint, so a new plan means a new overlay.
            SetInlandWaterOverlay(null);
        }
        public void SetBiomes(BiomeField biomes) => Biomes = biomes;
        public void SetSites(WorldSitePlan sites)
        {
            Sites = sites;
            SetRailway(null);
        }
        public void SetCityPads(IReadOnlyList<CityFlattenPad> pads) => CityPads = pads;
        public void SetInlandWaterOverlay(InlandWaterHeightmapOverlay overlay) => InlandWaterOverlay = overlay;
        public void SetRoads(RoadNetworkRuntime roads)
        {
            Roads = roads;
            SetRailway(null);
            HighwayCorridorsBakedPostRefine = false;
            SetTunnels(null);
        }
        public void SetCrossings(IReadOnlyList<WaterCrossing> crossings)
        {
            Crossings = crossings;
            WaterCrossingBuildCache.Set(crossings);
        }

        public void SetTunnels(IReadOnlyList<MountainTunnel> tunnels)
        {
            Tunnels = tunnels;
            SetRailway(null);
            MountainTunnelBuildCache.Set(tunnels);
            if (tunnels == null || tunnels.Count == 0)
                TunnelRuntimeRegistry.Clear();
        }
        public void SetCityGeneratedRoads(IReadOnlyList<RoadPolyline> roads) => CityGeneratedRoads = roads;
        public void SetRailway(WorldRailPlan railway)
        {
            Railway = railway;
            SetRegionalSites(null);
            SetPowerGrid(null);
        }

        internal float RegionalSeaLevel { get; private set; }

        public IReadOnlyList<RegionalFerryService> RegionalFerries { get; private set; }
        public IReadOnlyList<RegionalBusService> RegionalBuses => RegionalJourneys?.Buses;
        public IReadOnlyList<RegionalRailService> RegionalRailServices => RegionalJourneys?.RailServices;
        public RegionalJourneyPlanner RegionalJourneys { get; private set; }
        internal IReadOnlyList<RoadPolyline> RegionalJourneyCityStreets =>
            UrbanBusStreetPlan.SelectMajorCityStreets(Sites, CityGeneratedRoads);

        public void SetRegionalSites(IReadOnlyList<RegionalSite> sites, float seaLevel = 0f)
        {
            RegionalSites = sites;
            RegionalSeaLevel = seaLevel;
            RegionalFerries = sites == null ? null : RegionalFerryPlanner.BuildServices(sites);
            if (sites == null)
            {
                RegionalJourneys = null;
                return;
            }
            var cityStreets = RegionalJourneyCityStreets;
            var railServices = RegionalRailServicePlanner.Build(Railway, Roads?.Roads, Landforms, Hydrology);
            while (true)
            {
                RegionalJourneys = RegionalJourneyPlanner.Build(Roads?.Roads, RegionalSites, RegionalFerries,
                    Tunnels, Crossings, Hydrology, cityStreets, railServices);
                var served = RetainServedBusStops(RegionalSites, RegionalJourneys.Buses);
                if (served.Count == RegionalSites.Count)
                    break;
                RegionalSites = served;
            }
            var transferSites = WorldRegionalSitePlanner.ConnectBusInterchanges(RegionalSites, Landforms, Hydrology,
                UrbanBusStreetPlan.MergeRoads(Roads?.Roads, cityStreets), Railway);
            if (ReferenceEquals(transferSites, RegionalSites))
                return;
            RegionalSites = transferSites;
            RegionalJourneys = RegionalJourneyPlanner.Build(Roads?.Roads, RegionalSites, RegionalFerries,
                Tunnels, Crossings, Hydrology, cityStreets, railServices);
        }

        private static IReadOnlyList<RegionalSite> RetainServedBusStops(IReadOnlyList<RegionalSite> sites,
            IReadOnlyList<RegionalBusService> services)
        {
            var busStops = new HashSet<ulong>();
            foreach (var line in services)
            {
                busStops.Add(line.FromStopId);
                busStops.Add(line.ToStopId);
            }
            var served = new List<RegionalSite>(sites.Count);
            foreach (var site in sites)
                if (site.Kind is not (RegionalSiteKind.BusStop or RegionalSiteKind.UrbanBusStop) || busStops.Contains(site.Id))
                    served.Add(site);
            return served.AsReadOnly();
        }
        internal IReadOnlyList<RegionalBuiltPart> RestoreRegionalLayout(RegionalLayoutState layout)
        {
            var parts = new List<RegionalBuiltPart>(layout.parts.Count);
            RegionalSites = layout.RestoreSites();
            RegionalFerries = RegionalFerryPlanner.BuildServices(RegionalSites);
            RegionalJourneys = RegionalJourneyPlanner.BuildGraph(layout.roads, RegionalSites, RegionalFerries,
                null, null, null, layout.dryJunctions, layout.RestoreRailServices());
            foreach (var part in layout.parts)
                parts.Add(part.Restore());
            return parts.AsReadOnly();
        }
        public void SetHighwayCorridorsBakedPostRefine(bool value) => HighwayCorridorsBakedPostRefine = value;
        public void SetLotTerrainComposedDuringPaint(bool value) => LotTerrainComposedDuringPaint = value;
    }
}
