using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Lowland plains: inside a wide, seed-deterministic mask the hills keep their MEAN height but lose
    ///     most of their relief, so the land keeps the lift the un-centred ridged term gave it.
    /// </summary>
    public static partial class LandformGenerator
    {
        // Mean of Ridged(x, z, 3) over 400k random samples of this noise (measured by the r137 study).
        private const float HillsRidgeMean = 0.411f;
        // Offset inside the continental noise so the plains mask is a separate low-frequency field.
        private const float PlainsNoiseOffsetX = 53.1f;
        private const float PlainsNoiseOffsetZ = 17.9f;
        // Half-band of the mask edge in noise units. At 3000 m and this value-noise gradient the edge is
        // about 300 m or wider; it narrows on the steepest cells, never below ~300 m.
        private const float PlainsEdgeBand = 0.08f;

        /// <summary>Hill height for one cell, flattened toward the hills' mean inside a plain.</summary>
        private static float PlainsHillHeight(
            float hill01,
            float hillRidge,
            float hillsGate,
            float worldX,
            float worldZ,
            in LandformComposeArgs args)
        {
            var profile = args.Profile;
            var hillsHeight = (hill01 - 0.5f) * 2f * profile.HillsAmplitude * hillsGate;
            hillsHeight += hillRidge * profile.HillsAmplitude * 0.45f * hillsGate;
            var share = profile.PlainsShare;
            if (share <= 0f)
                return hillsHeight;

            var mask = 1f;
            if (share < 1f)
            {
                // 0.5 is the median of the symmetric value noise, so share 0.5 covers half the lowland.
                var threshold = 0.5f + (0.5f - share) * 0.6f;
                var sample = args.Noises.Continental.Sample(
                    worldX / profile.PlainsScaleMeters + PlainsNoiseOffsetX,
                    worldZ / profile.PlainsScaleMeters + PlainsNoiseOffsetZ);
                // Unity's SmoothStep interpolates between its first two arguments; do not pass the edges
                // themselves (that would return a value in [edge0, edge1], never 0 or 1).
                var t = Mathf.Clamp01(
                    (sample - (threshold - PlainsEdgeBand)) / (2f * PlainsEdgeBand));
                mask = Mathf.SmoothStep(0f, 1f, t);
            }

            if (mask <= 0f)
                return hillsHeight;

            // The ridged part is never negative, so the hills' mean for this gate is this, not zero.
            var average = HillsRidgeMean * profile.HillsAmplitude * 0.45f * hillsGate;
            return hillsHeight + mask * (1f - profile.PlainsRelief) * (average - hillsHeight);
        }
    }
}
