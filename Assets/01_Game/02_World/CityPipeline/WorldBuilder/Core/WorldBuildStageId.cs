namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Ordered world-build pipeline stage identifiers (1–41).</summary>
    public enum WorldBuildStageId : byte
    {
        ResetGeneratedWorld = 1,
        EnsureWorldBuilderStack = 44,
        ValidateWorldProfile = 2,
        CreateGlobalWorldPlan = 3,
        AllocateTerrainGrid = 4,
        GenerateBaseLandforms = 5,
        ReserveCityPads = 47,
        /// <summary>Brief 33: carve a city-to-city pass between linked pads (after pads, before erosion).</summary>
        CarveCityPasses = 50,
        ErodeLandforms = 6,
        SolveHydrology = 7,
        CarveWaterFeatures = 8,
        BuildOceanSurfaces = 43,
        ClassifyBiomesAndBuildability = 9,
        SelectCitySitesAndLandmarks = 10,
        ApplyCityPads = 11,
        PaintNaturalSurfaces = 12,
        PlanRoadsAndHighways = 13,
        RefineRoadsAgainstTerrain = 14,
        ResolveWaterCrossings = 15,
        ResolveMountainTunnels = 46,
        StampInfrastructureTerrain = 16,
        BuildEasyRoadsMeshes = 17,
        SyncInfrastructureSurfaces = 18,
        GenerateNamedAreas = 19,
        GenerateDistrictLots = 20,
        /// <summary>Bakes only stale house plans and interior chunks, before buildings are placed.</summary>
        EnsureHouseInteriorChunks = 51,
        /// <summary>Rebuilds only stale building proxies in place, before buildings are placed.</summary>
        EnsureBuildingProxies = 52,
        PlaceBuildings = 21,
        GenerateLotTerrain = 22,
        /// <summary>
        ///     Rasterises the layered street-placement grid once, after every input it reads
        ///     (lot terrain, buildings, road meshes) and immediately before the first consumer.
        ///     Id 53 is outside the 1-41 full range on purpose: like 51/52 it runs because
        ///     GenerateFences lists it as a hard prerequisite.
        /// </summary>
        BuildStreetPlacementGrid = 53,
        GenerateFences = 23,
        GenerateRoadMarkings = 24,
        GenerateTrafficLights = 25,
        GenerateStreetSigns = 26,
        BuildParks = 27,
        GenerateStreetLamps = 28,
        GeneratePowerLines = 29,
        BuildWaterSurfaces = 30,
        PlaceWildernessPois = 31,
        PlaceWildernessNature = 32,
        PlaceCityTrees = 33,
        GenerateStreetFurniture = 34,
        GenerateParkedCars = 35,
        ConfigureSkyAndWeather = 36,
        InitializeEnvironmentState = 37,
        BindWeatherConsumers = 38,
        FinalizeTerrainTiles = 39,
        QueueNavMesh = 40,

        /// <summary>Records which tile each built object belongs to, so a tile can be activated as a unit.</summary>
        GroupContentByWorldTile = 49,

        GenerateCityFootpaths = 42,
        PlanInterCityHighways = 45,
        PlanRailway = 59,
        /// <summary>W12: landmark site records after the tunnels settle the roads and terrain.</summary>
        PlanLandmarks = 72,
        /// <summary>W13: regional sea-lane graph over the main >= 4 m water body.</summary>
        PlanSeaLanes = 73,
        ValidateAndPublish = 41,

        // 48 is retired: it was the destructive Quickplay trim. Never reuse the number.
    }
}
