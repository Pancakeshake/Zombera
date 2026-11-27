using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Rock on steep inland ground at any elevation: the W5 forest clears trees from 40 degrees, so those
    /// slopes must read as crags, not bare grass. Coast cells keep the coastal cliff tier alone.</summary>
    public sealed partial class WorldSurfacePainter
    {
        public const float SteepRockStartDegrees = 36f;
        public const float SteepRockFullDegrees = 48f;

        /// <summary>Rock weight from slope alone (a third at 40 degrees, full at 48), zero where the interior mask is
        /// below the mountain paint minimum, i.e. on the coast.</summary>
        public static float SteepRockWeight(float slopeDegrees, float interiorMask, float paintMinMask) =>
            Mathf.InverseLerp(SteepRockStartDegrees, SteepRockFullDegrees, slopeDegrees)
            * Mathf.InverseLerp(paintMinMask, 0.92f, interiorMask);

        // Cells below the mountain bands skip the cliff tiers, so steep rock is painted here for them.
        private void ApplySteepRock(float[,,] map, int z, int x, int layers, float worldX, float worldZ, float slope,
            float interiorMask, BiomeElevationLayers biomeLayers)
        {
            var rock = SteepRockWeight(slope, interiorMask, InteriorMountainPaintMinMask);
            if (rock <= 0.03f)
                return;
            var rockScale = Mathf.Max(8f, _rockExposureNoiseScaleMeters);
            var patch = MountainBlendNoise.Ridged(worldX / rockScale, worldZ / rockScale, 3);
            ApplyInteriorRockLayers(new CliffTierArgs
            {
                Target = new AlphamapWriteTarget(map, z, x, layers),
                WorldX = worldX,
                WorldZ = worldZ,
                Slope = slope,
                InteriorMask = interiorMask,
                Layers = biomeLayers
            }, rock, patch);
        }
    }
}
