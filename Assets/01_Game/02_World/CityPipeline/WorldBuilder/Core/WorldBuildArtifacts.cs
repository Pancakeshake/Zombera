using System.Collections.Generic;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Mutable bag of whole-artifact replacements produced by pipeline stages.</summary>
    public sealed class WorldBuildArtifacts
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
            // The overlay is derived from a hydrology plan's footprint, so a new plan means a new overlay.
            SetInlandWaterOverlay(null);
        }
        public void SetBiomes(BiomeField biomes) => Biomes = biomes;
        public void SetSites(WorldSitePlan sites) => Sites = sites;
        public void SetCityPads(IReadOnlyList<CityFlattenPad> pads) => CityPads = pads;
        public void SetInlandWaterOverlay(InlandWaterHeightmapOverlay overlay) => InlandWaterOverlay = overlay;
        public void SetRoads(RoadNetworkRuntime roads)
        {
            Roads = roads;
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
            MountainTunnelBuildCache.Set(tunnels);
            if (tunnels == null || tunnels.Count == 0)
                TunnelRuntimeRegistry.Clear();
        }
        public void SetCityGeneratedRoads(IReadOnlyList<RoadPolyline> roads) => CityGeneratedRoads = roads;
        public void SetHighwayCorridorsBakedPostRefine(bool value) => HighwayCorridorsBakedPostRefine = value;
        public void SetLotTerrainComposedDuringPaint(bool value) => LotTerrainComposedDuringPaint = value;
    }
}
