using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Paints the dry sand apron using the same footprint as the sheltered beach grader.
    public sealed partial class WorldSurfacePainter
    {
        private void ApplyShelteredBeachSand(in AccumulatePaintArgs args, in BeachDecision decision)
        {
            var field = args.Landforms;
            if (field?.ShelteredBeachWeights == null || decision.WaterClass != WorldWaterClass.None ||
                decision.ElevAbove <= 0f || decision.ElevAbove > decision.BeachElevCap)
                return;

            var coverage = SamplePlanningFieldBilinear(new PlanningFieldSampleArgs
            {
                Width = field.Width, Height = field.Height, CellSize = field.CellSize,
                Origin = field.OriginXZ, Values = field.ShelteredBeachWeights,
                WorldX = args.WorldX, WorldZ = args.WorldZ
            });
            var sand = Mathf.Clamp01(coverage) * (1f - Mathf.SmoothStep(0f, 1f, (args.Slope - 9f) / 9f));
            if (sand <= 0.01f)
                return;

            var target = args.Target;
            var layer = args.SandLayers.DrySand >= 0 ? args.SandLayers.DrySand : _layerSand;
            if (layer < 0 || layer >= target.Layers)
                return;

            CoastalSurfaceBlendUtility.SuppressCompetingLayers(
                target.Map, target.Z, target.X, BuildCoastalLayerIndices(), sand * 0.7f);
            AddLayerByIndex(target.Map, target.Z, target.X, target.Layers, layer, sand);
        }
    }
}
