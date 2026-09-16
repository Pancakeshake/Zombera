using System.Collections;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Deterministic thermal erosion on the planning landform field.</summary>
    public sealed class ErodeLandformsStage : WorldBuildStageBase
    {
        public ErodeLandformsStage() : base(WorldBuildStageId.ErodeLandforms)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Landforms == null)
                throw new WorldBuildStageException(Descriptor.Id, "LandformField is required.");
            if (context.Profile?.Landforms == null)
                throw new WorldBuildStageException(Descriptor.Id, "LandformProfile is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.1f, "Thermal erosion");

            var pads = context.Artifacts.CityPads;
            if (pads != null && pads.Count > 0)
                ThermalErosionSolver.Apply(context.Artifacts.Landforms, context.Profile.Landforms, pads);
            else
                ThermalErosionSolver.Apply(context.Artifacts.Landforms, context.Profile.Landforms);

            // Re-assert the AUTHORED ocean coast core. Thermal erosion slumps the shore into the sea and
            // pins the whole band flat just under sea level (measured: -7.3 m of wedge removed at the
            // shore, shoreline pushed ~65 m inland), which replaces the authored ~5-degree beach with a
            // ~26-degree ramp. Same intent as StampCoresWithBlend below: erosion shapes the land, but
            // authored cores survive it.
            var coastCells = LandformOceanCoastAssertion.Apply(context.Artifacts.Landforms);
            if (coastCells > 0)
            {
                Debug.Log("[ErodeLandforms] Re-asserted authored ocean coast core on " + coastCells +
                          " cell(s).");
            }

            LandformRowCapture.Capture("afterErode+reassert", context.Artifacts.Landforms);

            // Reassert arterial flat cores; surroundings keep eroded/noisy landforms.
            if (pads != null && pads.Count > 0)
            {
                var seaLevel = context.Profile.Hydrology != null
                    ? context.Profile.Hydrology.SeaLevelWorldY
                    : 0f;
                CityPadCoreUtility.StampCoresWithBlend(
                    context.Artifacts.Landforms,
                    pads,
                    context.Profile.Landforms,
                    context.Profile.RoadNetworkSettings,
                    context.Artifacts.Hydrology,
                    seaLevel);
            }

            context.Artifacts.SetLandforms(context.Artifacts.Landforms);
            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                context.Artifacts.Hydrology);

            context.Progress?.Report(Descriptor.Id, 1f, "Erosion complete");
            yield break;
        }
    }
}
