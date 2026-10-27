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
        PlaceBuildings = 21,
        GenerateLotTerrain = 22,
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
        ValidateAndPublish = 41,

        /// <summary>
        ///     Deletes everything outside the city the player spawns in, for a fast-loading Quickplay map.
        ///
        ///     APPENDED AT THE END DELIBERATELY, for two reasons. It must run after the world is fully
        ///     built - it deletes roads, props and terrains, so anything that places them has to have
        ///     finished. And placing it last leaves every existing registry INDEX untouched:
        ///     WorldBuildStageReplay stores stage numbers, and saved pipeline section templates and the
        ///     hub window's pickers are keyed on them, so inserting mid-list would silently repoint them.
        ///
        ///     See TrimForQuickplayStage for why this does not run unless it is asked for.
        /// </summary>
        TrimForQuickplay = 48
    }
}
