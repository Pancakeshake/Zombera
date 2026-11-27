using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Alpine rock and permanent snow as continuous bands, not regions: height above the sea and
    /// slope decide where the band starts and how strong it is. Kept separate from the biome
    /// palette because the world has no Snow biome - snow is a summit band inside the high ground.
    /// </summary>
    public static class BiomeAlpineBands
    {
        /// <summary>
        /// Snow weight in [0, 1]. Fades in over <see cref="BiomeOrganicSettings.SnowFadeMeters"/>
        /// below the line, keeps rising above it, loses coverage on slopes past 30 degrees, and is
        /// stronger on slopes facing world +Z. <paramref name="northness"/> is 1 for a +Z-facing
        /// slope and 0 for a -Z-facing one; <paramref name="noise01"/> breaks the edge contour.
        /// </summary>
        public static void Evaluate(
            float elevationAboveSeaLevel,
            float slopeDegrees,
            float northness,
            float noise01,
            out float snow,
            out float rock)
        {
            var jittered = elevationAboveSeaLevel +
                (noise01 - 0.5f) * 2f * BiomeOrganicSettings.SnowLineNoiseMeters;
            var height = SnowHeightFactor(jittered);
            // +Z-facing slopes behave as if they were flatter, so they hold snow higher up the
            // bare-rock ladder; -Z-facing slopes shed it sooner.
            var aspectSlope = slopeDegrees -
                (northness - 0.5f) * 2f * BiomeOrganicSettings.SnowAspectSlopeShiftDegrees;
            var bare = 1f - Smooth01(InverseLerp(
                BiomeOrganicSettings.SnowBareSlopeDegrees,
                BiomeOrganicSettings.SnowBareFullSlopeDegrees,
                aspectSlope));
            var aspect = BiomeOrganicSettings.SnowAspectMinFactor +
                (1f - BiomeOrganicSettings.SnowAspectMinFactor) * Mathf.Clamp01(northness);
            snow = Mathf.Clamp01(height * bare * aspect * (0.8f + 0.2f * Mathf.Clamp01(noise01)));

            var heightRock = Smooth01(InverseLerp(
                BiomeOrganicSettings.AlpineRockHeightMeters,
                BiomeOrganicSettings.SnowHeightMeters,
                elevationAboveSeaLevel));
            var slopeRock = Smooth01(InverseLerp(
                BiomeOrganicSettings.AlpineRockSlopeDegrees,
                BiomeOrganicSettings.AlpineRockFullSlopeDegrees,
                slopeDegrees));
            rock = Mathf.Clamp01(Mathf.Max(heightRock, slopeRock));
        }

        /// <summary>
        /// 0.55 at the snow line rising to 1 at the full snow height; above the line the weight
        /// still climbs, and below it the weight falls to 0 over the authored fade band.
        /// </summary>
        private static float SnowHeightFactor(float elevation)
        {
            const float atLine = 0.65f;
            if (elevation >= BiomeOrganicSettings.SnowHeightMeters)
            {
                return atLine + (1f - atLine) * Smooth01(InverseLerp(
                    BiomeOrganicSettings.SnowHeightMeters,
                    BiomeOrganicSettings.SnowFullHeightMeters,
                    elevation));
            }

            return atLine * Smooth01(InverseLerp(
                BiomeOrganicSettings.SnowHeightMeters - BiomeOrganicSettings.SnowFadeMeters,
                BiomeOrganicSettings.SnowHeightMeters,
                elevation));
        }

        private static float InverseLerp(float from, float to, float value) =>
            to > from ? Mathf.Clamp01((value - from) / (to - from)) : value >= to ? 1f : 0f;

        private static float Smooth01(float t) => t * t * (3f - 2f * t);
    }
}
