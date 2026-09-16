using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Signed, zero-centred shoreline displacement tuning for
    ///     <see cref="WorldMapBoundaryUtility.WarpOceanEdgeDistance(float,float,float,WorldMapEdgeSide,DeterministicNoise2D,in OceanCoastDisplacement)"/>.
    ///     Amplitudes and the noise wavelength reference are expressed as fractions of the ocean-ring
    ///     width so the same profile reads identically on every map tier.
    /// </summary>
    public readonly struct OceanCoastDisplacement
    {
        /// <summary>Ocean-ring width in meters (0 = tier has no ocean ring → displacement disabled).</summary>
        public readonly float RingWidthMeters;

        /// <summary>Peak signed displacement as a fraction of <see cref="RingWidthMeters"/> (0 = legacy path).</summary>
        public readonly float DisplacementRingFraction;

        /// <summary>Hard floor for the warped distance as a fraction of <see cref="RingWidthMeters"/>.</summary>
        public readonly float MinWetMarginRingFraction;

        /// <summary>Domain-warp lookback distance as a fraction of <see cref="RingWidthMeters"/>.</summary>
        public readonly float DomainWarpRingFraction;

        /// <summary>
        ///     Authored INLAND (positive) displacement bias as a fraction of <see cref="RingWidthMeters"/>.
        ///     Added to the zero-mean signed octaves so the coast keeps the equilibrium that the legacy
        ///     one-way erosion mean supplied — without it the shore walks seaward into the ocean ring.
        /// </summary>
        public readonly float InlandBiasRingFraction;

        /// <summary>Legacy one-way erosion amplitude (meters); used only when <see cref="DisplacementRingFraction"/> is 0.</summary>
        public readonly float LegacyAmplitudeMeters;

        /// <summary>Legacy one-way erosion noise wavelength (meters); used only on the legacy path.</summary>
        public readonly float LegacyNoiseScaleMeters;

        /// <summary>
        ///     Noise wavelength reference in meters. Callers pass the map span so octave wavelengths are
        ///     map-relative (plan-designated); the legacy path never reads it.
        /// </summary>
        public readonly float LegacyScaleMeters;

        /// <summary>
        ///     Lowest per-edge amplitude multiplier a seed can roll, as a multiple of
        ///     <see cref="DisplacementRingFraction"/>. 1 (with an equal <see cref="PerEdgeAmplitudeMax"/>)
        ///     disables per-edge character and restores the uniform four-coast behaviour.
        /// </summary>
        public readonly float PerEdgeAmplitudeMin;

        /// <summary>Highest per-edge amplitude multiplier a seed can roll.</summary>
        public readonly float PerEdgeAmplitudeMax;

        /// <summary>
        ///     Softness of the wet-margin floor as a fraction of <see cref="RingWidthMeters"/>. 0 keeps the
        ///     plain clamp, which maps every displacement below the floor onto ONE distance and therefore
        ///     flattens the shore into a shelf with an abrupt lip where the clamp stops binding.
        /// </summary>
        public readonly float WetMarginSoftnessRingFraction;

        /// <summary>
        ///     Authored edge-locked undulation as a fraction of <see cref="RingWidthMeters"/>. Displaces the shore
        ///     by a sinusoid along each edge so every edge is guaranteed coves and headlands, independent of what
        ///     the noise field happens to do along that 1-D slice. 0 disables.
        /// </summary>
        public readonly float EdgeUndulationRingFraction;

        /// <summary>World seed the per-edge character is derived from (0 = every edge rolls the same draw).</summary>
        public readonly int Seed;

        public OceanCoastDisplacement(
            float ringWidthMeters,
            float displacementRingFraction,
            float minWetMarginRingFraction,
            float domainWarpRingFraction,
            float legacyAmplitudeMeters,
            float legacyScaleMeters,
            float legacyNoiseScaleMeters = 3500f,
            float inlandBiasRingFraction = 0f,
            float perEdgeAmplitudeMin = 1f,
            float perEdgeAmplitudeMax = 1f,
            int seed = 0,
            float wetMarginSoftnessRingFraction = 0f,
            float edgeUndulationRingFraction = 0f)
        {
            RingWidthMeters = ringWidthMeters;
            DisplacementRingFraction = displacementRingFraction;
            MinWetMarginRingFraction = minWetMarginRingFraction;
            DomainWarpRingFraction = domainWarpRingFraction;
            InlandBiasRingFraction = inlandBiasRingFraction;
            LegacyAmplitudeMeters = legacyAmplitudeMeters;
            LegacyScaleMeters = legacyScaleMeters;
            LegacyNoiseScaleMeters = legacyNoiseScaleMeters;
            PerEdgeAmplitudeMin = perEdgeAmplitudeMin;
            PerEdgeAmplitudeMax = perEdgeAmplitudeMax;
            WetMarginSoftnessRingFraction = wetMarginSoftnessRingFraction;
            EdgeUndulationRingFraction = edgeUndulationRingFraction;
            Seed = seed;
        }

        /// <summary>
        ///     Builds the displacement bundle from a <see cref="LandformProfile"/>. A tier without an ocean
        ///     ring (<paramref name="ringWidthMeters"/> &lt;= 0) resolves to the legacy one-way path so
        ///     baseline worlds keep their existing coast algebra.
        /// </summary>
        public static OceanCoastDisplacement Resolve(
            LandformProfile profile,
            float ringWidthMeters,
            float mapSpanMeters,
            int seed = 0)
        {
            if (profile == null)
                return new OceanCoastDisplacement(
                    ringWidthMeters, 0f, 0f, 0f, 0f, mapSpanMeters);

            if (ringWidthMeters <= 0f)
                return new OceanCoastDisplacement(
                    ringWidthMeters, 0f, 0f, 0f, 0f, mapSpanMeters);

            var warpFraction = ResolveDomainWarpFraction(profile);
            return new OceanCoastDisplacement(
                ringWidthMeters,
                Mathf.Clamp(profile.OceanCoastDisplacementRingFraction, 0f, 2f),
                Mathf.Clamp(profile.OceanCoastMinWetMarginRingFraction, 0f, 0.9f),
                warpFraction,
                profile.OceanCoastErosionAmplitudeMeters,
                mapSpanMeters,
                profile.OceanCoastErosionScaleMeters,
                profile.OceanCoastInlandBiasRingFraction,
                profile.OceanCoastPerEdgeAmplitudeMin,
                profile.OceanCoastPerEdgeAmplitudeMax,
                seed,
                profile.OceanCoastWetMarginSoftnessRingFraction,
                profile.OceanCoastEdgeUndulationRingFraction);
        }

        private static float ResolveDomainWarpFraction(LandformProfile profile)
        {
            var warpFraction = Mathf.Clamp(profile.OceanCoastDomainWarpRingFraction, 0f, 2f);
            // Never let the warp lookback swallow the ring: keep it under half the ring width.
            const float CapFraction = 0.5f;
            return Mathf.Min(warpFraction, CapFraction);
        }
    }
}
