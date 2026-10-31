using Zombera.Debugging;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    /// PerfTrace scopes for the carve stage (brief 38b split). Extracted from CarveWaterFeaturesStage.Execute so the
    /// perftrace patch's 15 added lines live here and the main file stays within its 1053-line budget. Each wrapper
    /// performs exactly the call the main file used to make, wrapped in the same profiler scope.
    /// </summary>
    public sealed partial class CarveWaterFeaturesStage
    {
        private InlandWaterFootprintReport CarveWithRepairLoopTraced(
            WorldBuildContext context,
            bool[] oceanMask,
            float[] preCarveHeights)
        {
            InlandWaterFootprintReport report;
            using (PerfTrace.Measure("Carve.RepairLoop"))
                report = CarveWithRepairLoop(context, oceanMask, preCarveHeights);
            return report;
        }

        private int ApplyOceanCoastTraced(LandformField landforms, bool[] keepOpen)
        {
            int coastCells;
            using (PerfTrace.Measure("Carve.OceanReassert"))
                coastCells = LandformOceanCoastAssertion.Apply(landforms, keepOpen);
            return coastCells;
        }

        private InlandWaterHeightmapOverlay BuildHeightmapOverlayTraced(
            WorldBuildContext context,
            float[] preCarveHeights)
        {
            InlandWaterHeightmapOverlay overlay;
            using (PerfTrace.Measure("Carve.OverlayBuild"))
                overlay = BuildHeightmapOverlay(context, preCarveHeights);
            return overlay;
        }

        private void BakeScopedTilesTraced(
            WorldBuildContext context,
            WorldTileCatalog catalog,
            int detailSeed,
            InlandWaterHeightmapOverlay overlay)
        {
            using (PerfTrace.Measure("Carve.HeightmapBake"))
            {
                LandformHeightmapBaker.BakeScopedTiles(
                    context.Artifacts.Landforms,
                    context.Profile.TerrainGrid,
                    context.Profile.Hydrology,
                    catalog,
                    _tiles,
                    detailSeed,
                    applyDetailNoise: false,
                    inlandWaterOverlay: overlay);
            }
        }

        private void SyncScopedHeightmapsTraced(WorldTileCatalog catalog)
        {
            using (PerfTrace.Measure("Carve.HeightmapSync"))
                SyncScopedHeightmaps(catalog, _tiles);
        }

        private static int RepublishRiverRasterTraced(WorldBuildContext context)
        {
            int republishedCells;
            using (PerfTrace.Measure("Carve.RasterRepublish"))
            {
                republishedCells = context.Artifacts.Hydrology?.FootprintPlan
                    ?.RepublishRiverRaster(context.Artifacts.Landforms) ?? 0;
            }
            return republishedCells;
        }
    }
}
