using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Ocean / shore / climate cell classification for <see cref="BiomeClassifier"/>.</summary>
    public static partial class BiomeClassifier
    {
        private static bool TryClassifyOceanCell(
            ClassifyLoopContext ctx,
            int cell,
            WorldWaterClass waterClass)
        {
            if (waterClass != WorldWaterClass.Ocean)
                return false;

            ForceExclusiveBiome(ctx.Field, ctx.BiomeIndexById, cell, WorldBiomeIds.Ocean);
            ctx.Field.NoBuild[cell] = true;
            ctx.Field.Buildability[cell] = 0f;
            ctx.LockedCells[cell] = true;
            return true;
        }

        private static void SampleClimate(
            ClassifyLoopContext ctx,
            int cell,
            Vector2 center,
            float elevNorm,
            out float waterDist)
        {
            var temp = ctx.TempNoise.Fbm(
                center.x * ctx.InvTempScale, center.y * ctx.InvTempScale, ctx.NoiseOctaves);
            temp -= elevNorm * 0.55f;

            var moist = ctx.MoistNoise.Fbm(
                center.x * ctx.InvMoistScale, center.y * ctx.InvMoistScale, ctx.NoiseOctaves);
            waterDist = SampleWaterDist(ctx.Hydrology, cell);
            var flow = SampleFlow(ctx.Hydrology, cell);
            moist += Mathf.Exp(-waterDist / 80f) * 0.45f;
            moist += Mathf.Clamp01(Mathf.Log10(flow + 1f) / 4f) * 0.25f;

            ctx.Field.Temperature[cell] = Mathf.Clamp01(temp);
            ctx.Field.Moisture[cell] = Mathf.Clamp01(moist);
        }

        /// <summary>
        /// Structural edge mountains. The region allocator treats this as a bounded Mountains
        /// suitability preference; it never overrides an allocated quota.
        /// </summary>
        private static bool IsMountainBarrierCell(ClassifyLoopContext ctx, Vector2 center, float edgeDist)
        {
            // TryGetEdgeBarrier rejects any cell at or beyond EdgeDepth. Reusing the distance the
            // caller already sampled skips the nearest-side lookup for the inland majority.
            if (edgeDist >= ctx.EdgeDepth)
                return false;
            return WorldMapBoundaryUtility.TryGetEdgeBarrier(
                       center.x, center.y, ctx.Bounds, ctx.EdgeDepth, ctx.BoundaryLayout,
                       out var boundaryKind) &&
                   boundaryKind == WorldMapBoundaryKind.Mountains;
        }

        private static bool TryClassifyOceanShore(
            ClassifyLoopContext ctx,
            int cell,
            Vector2 center,
            float elevNorm,
            float slope)
        {
            // RE-KEYED TO THE CONTOUR. This used to derive a shore strength from the warped distance to the
            // nearest MAP EDGE, which put the painted shore on a straight line parallel to the border. The
            // landmass owns the coastline now, so the band is measured from the actual ocean instead:
            // strength is 1 at the waterline and fades inland over ShoreBand. EvaluateOceanShoreStrength
            // cannot express that - its shape is a band between beachInner and beachOuter, so passing 0/0
            // returns 0 strength exactly at the water.
            var distanceToOcean = ctx.OceanDistance != null && cell < ctx.OceanDistance.Length
                ? ctx.OceanDistance[cell]
                : float.PositiveInfinity;
            // THE WATERLINE IS THE FIRST LAND RING, NOT DISTANCE ZERO. Every cell at distance 0 is ocean, and
            // this method has already returned false for it below. Fading from 0 therefore gave the first land
            // cell only 1 - SmoothStep(0, band, cellSize) strength - 0.035 with the default 18 m band on a
            // 16 m grid - so BlendExclusiveBiome never made Shore dominant and the painted coast disappeared.
            // Anchoring the fade at one cell puts full strength on the waterline ring and reaches zero at
            // `outer`.
            var cellSize = ctx.Landforms != null ? Mathf.Max(1f, ctx.Landforms.CellSize) : 16f;
            var waterline = cellSize;
            var outer = Mathf.Max(waterline * 2f, Mathf.Max(8f, ctx.ShoreBand));
            if (float.IsPositiveInfinity(distanceToOcean) || distanceToOcean > outer)
                return false;
            if (distanceToOcean <= 0f)
                return false;

            var t = Mathf.InverseLerp(waterline, outer, distanceToOcean);
            var shoreStrength = 1f - Mathf.SmoothStep(0f, 1f, t);
            if (shoreStrength <= 0.01f)
                return false;

            EvaluateWeights(ctx.Field, ctx.Records, cell, elevNorm, slope);
            BlendExclusiveBiome(ctx.Field, ctx.BiomeIndexById, cell, shoreStrength, WorldBiomeIds.Shore);
            NormalizeWeights(ctx.Field, cell);
            ComputeDominantBiome(ctx.Field, cell);
            ctx.Field.NoBuild[cell] = distanceToOcean < outer * 0.35f;
            ctx.Field.Buildability[cell] =
                Mathf.Clamp01(1f - slope / 35f) * 0.85f * shoreStrength;
            ctx.LockedCells[cell] = true;
            return true;
        }
    }
}
