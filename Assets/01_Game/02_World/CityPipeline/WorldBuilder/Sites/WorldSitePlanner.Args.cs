using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Args for <see cref="WorldSitePlanner.Plan"/> (Sonar S107).</summary>
    public readonly struct WorldSitePlanArgs
    {
        public WorldMapSession Session { get; init; }
        public WorldGenerationProfile Profile { get; init; }
        public IWorldTerrainQuery TerrainQuery { get; init; }
        public DeterministicRng Rng { get; init; }
        public Rect? WorldBoundsOverride { get; init; }
        public WorldTileCatalog TileCatalog { get; init; }
        public OrogenPlan Orogen { get; init; }
        public bool ProvisionalPlacement { get; init; }
    }

    /// <summary>Args for <see cref="WorldSitePlanner.ImproveHighwayConnectivity"/> (Sonar S107).</summary>
    public readonly struct ImproveHighwayConnectivityArgs
    {
        public IReadOnlyList<WorldCitySite> Cities { get; init; }
        public WorldMapSession Session { get; init; }
        public WorldGenerationProfile Profile { get; init; }
        public IWorldTerrainQuery TerrainQuery { get; init; }
        public DeterministicRng Rng { get; init; }
        public Rect Bounds { get; init; }
        public WorldTileCatalog TileCatalog { get; init; }
        public OrogenPlan Orogen { get; init; }

        /// <summary>
        ///     City layout template the highway anchors must use (the same object the pad builder passes).
        ///     Null keeps the legacy 0.55 x half-extent heuristic.
        /// </summary>
        public CityMathRoadLayout CityLayout { get; init; }
        public RoadNetworkSettings CityRoadSettings { get; init; }
        public InlandWaterFootprintPlan WaterFootprint { get; init; }

        /// <summary>Region seed paired with <see cref="CityLayout"/> for the anchor site seed.</summary>
        public int RegionSeed { get; init; }

        /// <summary>
        ///     Pads already carved for these cities. A reroll may <b>not</b> move a city off its reserved pad:
        ///     the pad is frozen terrain (erosion and hydrology were shaped around it), so relocating the site
        ///     afterwards leaves the city off the ground built for it. Leave null before reservation.
        /// </summary>
        public IReadOnlyList<CityFlattenPad> ReservedPads { get; init; }
    }

    /// <summary>Parameter bundles for site placement / acceptance (Sonar S107).</summary>
    public sealed partial class WorldSitePlanner
    {
        private readonly struct PlaceSitesByHierarchyArgs
        {
            public List<WorldCitySite> Sites { get; init; }
            public IReadOnlyList<CitySiteType> OrderedTypes { get; init; }
            public int AdditionalCityCount { get; init; }
            public int PrimaryCityCount { get; init; }
            public System.Func<Vector2, float> CoastDistanceAt { get; init; }
            public Rect Bounds { get; init; }
            public float RoadPadMeters { get; init; }
            public float FalloffGuardMeters { get; init; }
            public IWorldTerrainQuery TerrainQuery { get; init; }
            public DeterministicRng LocalRng { get; init; }
            public int Seed { get; init; }
            public float MinBuildability { get; init; }
            public float MaxSlopeDegrees { get; init; }
            public float DeepWaterDepth { get; init; }
            public float MaxReclaimDepth { get; init; }
            public float MinPadY { get; init; }
            public bool RequireFootprint { get; init; }
            public List<WorldCitySite> Existing { get; init; }
            public WorldTileCatalog TileCatalog { get; init; }
            public bool EnforceFootprintBuildability { get; init; }
            public bool EnforceContinuityGate { get; init; }
        }

        private readonly struct PlaceSitesArgs
        {
            public List<WorldCitySite> Sites { get; init; }
            public int Target { get; init; }
            public Rect Bounds { get; init; }
            public float Clearance { get; init; }
            public float FootprintRadius { get; init; }
            public float FootprintScale { get; init; }
            public IWorldTerrainQuery TerrainQuery { get; init; }
            public DeterministicRng LocalRng { get; init; }
            public int Seed { get; init; }
            public string NamePrefix { get; init; }
            public float MinBuildability { get; init; }
            public float MaxSlopeDegrees { get; init; }
            public float DeepWaterDepth { get; init; }
            public float MaxReclaimDepth { get; init; }
            public float MinPadY { get; init; }
            public bool RequireFootprint { get; init; }
            public List<WorldCitySite> Existing { get; init; }
            public WorldTileCatalog TileCatalog { get; init; }
            public CitySiteType SiteType { get; init; }
            public int DisplayIndex { get; init; }
            public bool EnforceFootprintBuildability { get; init; }
            public bool EnforceContinuityGate { get; init; }
            public float RoadPadMeters { get; init; }
            public float FalloffGuardMeters { get; init; }
        }

        private readonly struct TryAcceptSiteArgs
        {
            public Vector2 Center { get; init; }
            public IWorldTerrainQuery TerrainQuery { get; init; }
            public float MinBuildability { get; init; }
            public float MaxSlopeDegrees { get; init; }
            public float DeepWaterDepth { get; init; }
            public float MaxReclaimDepth { get; init; }
            public bool RequireFootprint { get; init; }
            public WorldTileCatalog TileCatalog { get; init; }
            public float FootprintRadius { get; init; }
            public bool EnforceFootprintBuildability { get; init; }
            public bool EnforceContinuityGate { get; init; }
        }

        private readonly struct FootprintIsBuildableArgs
        {
            public Vector2 Center { get; init; }
            public IWorldTerrainQuery TerrainQuery { get; init; }
            public float MinBuildability { get; init; }
            public float MaxSlopeDegrees { get; init; }
            public float DeepWaterDepth { get; init; }
            public float MaxReclaimDepth { get; init; }
            public WorldTileCatalog TileCatalog { get; init; }
            public float FootprintRadius { get; init; }
        }

        private readonly struct TryRerollCitySiteArgs
        {
            public IReadOnlyList<WorldCitySite> Cities { get; init; }
            public int IndexToReroll { get; init; }
            public Rect Bounds { get; init; }
            public float Clearance { get; init; }
            public float FootprintRadius { get; init; }
            public float RoadPadMeters { get; init; }
            public float FalloffGuardMeters { get; init; }
            public IWorldTerrainQuery TerrainQuery { get; init; }
            public DeterministicRng LocalRng { get; init; }
            public int Seed { get; init; }
            public float DeepWaterDepth { get; init; }
            public float MaxReclaimDepth { get; init; }
            public WorldTileCatalog TileCatalog { get; init; }

            /// <summary>Already-carved pad this city must stay on, or null when it has none.</summary>
            public CityFlattenPad ReservedPad { get; init; }
        }

        private sealed class HighwayImproveContext
        {
            public RoadNetworkSettings RoadSettings { get; init; }
            public InterCityHighwayAnchorSource Anchors { get; init; }
            public TerrainRoadCostField CostField { get; set; }
            public float RoadPad { get; init; }
            public float FalloffGuard { get; init; }
            public float DeepWater { get; init; }
            public float MaxReclaimDepth { get; init; }
            public float MinPadY { get; init; }
            public int MaxAttemptsPerCity { get; init; }
            public DeterministicRng LocalRng { get; init; }
        }
    }
}
