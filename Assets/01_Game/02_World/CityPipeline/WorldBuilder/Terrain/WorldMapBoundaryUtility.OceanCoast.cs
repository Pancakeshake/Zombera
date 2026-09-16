using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Ocean trench, coast height/blend/falloff and ocean edge distance helpers.</summary>
    public static partial class WorldMapBoundaryUtility
    {
        public static float EvaluateOceanTrenchHeight(
            float landHeight,
            float seaLevel,
            float edgeDistanceMeters,
            float stripDepthMeters,
            float steepness,
            float trenchDepthMeters,
            float noiseAmplitudeMeters,
            float alongEdgeMeters,
            DeterministicNoise2D noise)
        {
            if (stripDepthMeters <= 1f)
                return landHeight;

            var inwardT = Mathf.Clamp01(edgeDistanceMeters / stripDepthMeters);
            var wall = Mathf.Pow(1f - inwardT, Mathf.Max(1.1f, steepness));
            var floor = seaLevel - Mathf.Max(8f, trenchDepthMeters);
            var alongNoise = noise.Fbm(alongEdgeMeters / 900f, edgeDistanceMeters / 420f, 3);
            floor += (alongNoise - 0.5f) * 2f * noiseAmplitudeMeters;

            var trenchHeight = Mathf.Lerp(landHeight, floor, wall);
            if (inwardT < 0.5f)
                trenchHeight = Mathf.Min(trenchHeight, seaLevel - 6f - inwardT * 18f);

            return trenchHeight;
        }

        /// <summary>
        ///     Ocean-side coast profile: offshore trench → shallow shelf → beach declining into the sea.
        ///     Never creates a dry berm (height stays ≤ sea − ε on wet bands). Underwater shelf relief
        ///     may be non-monotonic seaward when reef deepen noise is enabled.
        /// </summary>
        public static float EvaluateOceanCoastHeight(in OceanCoastHeightParams p)
        {
            if (p.StripDepthMeters <= 1f)
                return p.LandHeight;

            var offshoreEnd = Mathf.Clamp(p.OffshoreWidthMeters, 8f, p.StripDepthMeters);
            var shoreEnd = Mathf.Clamp(offshoreEnd + p.ShoreShelfWidthMeters, offshoreEnd, p.StripDepthMeters);
            var beachEnd = Mathf.Clamp(shoreEnd + p.BeachWidthMeters, shoreEnd, p.StripDepthMeters);

            var outerDepth = Mathf.Max(0.5f, p.ShelfOuterDepthMeters);
            var innerDepth = Mathf.Clamp(p.ShelfInnerDepthMeters, CoastalShelfReefUtility.MinWaterCoverMeters, outerDepth);
            var shelfOuterHeight = p.SeaLevel - outerDepth;
            var shelfInnerHeight = p.SeaLevel - innerDepth;

            // Subtle along-shore grade noise (along-edge only so beach face stays orderly).
            var alongNoise = p.Noise != null
                ? p.Noise.Fbm(p.AlongEdgeMeters / 900f, 0.37f, 3)
                : 0.5f;
            var gradeNoise = (alongNoise - 0.5f) * 2f * p.TrenchNoiseAmplitudeMeters * 0.12f;

            if (p.EdgeDistanceMeters <= offshoreEnd)
            {
                var deep = EvaluateOceanTrenchHeight(
                    p.LandHeight,
                    p.SeaLevel,
                    p.EdgeDistanceMeters,
                    offshoreEnd,
                    p.TrenchSteepness,
                    p.TrenchDepthMeters,
                    p.TrenchNoiseAmplitudeMeters,
                    p.AlongEdgeMeters,
                    p.Noise);
                var trenchBlend = SmoothStep01(p.EdgeDistanceMeters / Mathf.Max(1f, offshoreEnd));
                // Join trench to the same outer shelf height the shelf band starts at.
                return Mathf.Min(Mathf.Lerp(deep, shelfOuterHeight, trenchBlend), shelfOuterHeight);
            }

            if (p.EdgeDistanceMeters <= shoreEnd)
            {
                var shelfT = SmoothStep01(Mathf.InverseLerp(offshoreEnd, shoreEnd, p.EdgeDistanceMeters));
                var height = Mathf.Lerp(shelfOuterHeight, shelfInnerHeight, shelfT);
                return CoastalShelfReefUtility.ApplyDeepen(
                    height,
                    p.SeaLevel,
                    p.WorldX,
                    p.WorldZ,
                    p.ShelfReefNoiseScaleMeters,
                    p.ShelfReefNoiseAmplitudeMeters,
                    p.ShelfReefCoverage,
                    p.Noise);
            }

            // Beach declines from a dry shoulder (never above land) down to sea level — no berm above inland.
            var beachInlandHeight = ResolveBeachInlandHeight(
                p.LandHeight, p.SeaLevel, p.BeachMaxElevationMeters);

            if (p.EdgeDistanceMeters <= beachEnd)
            {
                var beachT = SmoothStep01(Mathf.InverseLerp(shoreEnd, beachEnd, p.EdgeDistanceMeters));
                var height = Mathf.Lerp(p.SeaLevel, beachInlandHeight, beachT);
                height += gradeNoise * beachT * beachT;
                // Keep the dry shoulder as a ceiling so grade noise cannot form a berm above the soft falloff join.
                return Mathf.Min(height, beachInlandHeight);
            }

            // Inland of the beach within the strip: natural land (soft falloff / blend fade in generator).
            return p.LandHeight;
        }

        /// <summary>Legacy positional overload for callers/tests; reef deepen disabled (amp 0).</summary>
        public static float EvaluateOceanCoastHeight(
            float landHeight,
            float seaLevel,
            float edgeDistanceMeters,
            float stripDepthMeters,
            float offshoreWidthMeters,
            float shoreShelfWidthMeters,
            float beachWidthMeters,
            float beachMaxElevationMeters,
            float trenchDepthMeters,
            float trenchSteepness,
            float noiseAmplitudeMeters,
            float alongEdgeMeters,
            DeterministicNoise2D noise,
            float worldX = 0f,
            float worldZ = 0f,
            float shelfOuterDepthMeters = 8f,
            float shelfInnerDepthMeters = 1f,
            float shelfReefNoiseScaleMeters = 180f,
            float shelfReefNoiseAmplitudeMeters = 0f,
            float shelfReefCoverage = 0.32f)
        {
            var p = new OceanCoastHeightParams
            {
                LandHeight = landHeight,
                SeaLevel = seaLevel,
                EdgeDistanceMeters = edgeDistanceMeters,
                StripDepthMeters = stripDepthMeters,
                OffshoreWidthMeters = offshoreWidthMeters,
                ShoreShelfWidthMeters = shoreShelfWidthMeters,
                BeachWidthMeters = beachWidthMeters,
                BeachMaxElevationMeters = beachMaxElevationMeters,
                TrenchDepthMeters = trenchDepthMeters,
                TrenchSteepness = trenchSteepness,
                TrenchNoiseAmplitudeMeters = noiseAmplitudeMeters,
                AlongEdgeMeters = alongEdgeMeters,
                WorldX = worldX,
                WorldZ = worldZ,
                ShelfOuterDepthMeters = shelfOuterDepthMeters,
                ShelfInnerDepthMeters = shelfInnerDepthMeters,
                ShelfReefNoiseScaleMeters = shelfReefNoiseScaleMeters,
                ShelfReefNoiseAmplitudeMeters = shelfReefNoiseAmplitudeMeters,
                ShelfReefCoverage = shelfReefCoverage,
                Noise = noise
            };
            return EvaluateOceanCoastHeight(in p);
        }

        /// <summary>
        ///     Full coast authority through trench/shelf/beach; fade only inland of the beach core.
        ///     Prevents pre-coast land height from leaking into the beach and forming a mound.
        /// </summary>
        public static float EvaluateOceanCoastBlend(
            float edgeDistanceMeters,
            float stripDepthMeters,
            float coastCoreDepthMeters)
        {
            if (stripDepthMeters <= 1f || edgeDistanceMeters >= stripDepthMeters)
                return 0f;

            var coreEnd = Mathf.Clamp(coastCoreDepthMeters, 1f, stripDepthMeters);
            if (edgeDistanceMeters <= coreEnd)
                return 1f;

            return 1f - Mathf.Clamp01(
                (edgeDistanceMeters - coreEnd) / Mathf.Max(1f, stripDepthMeters - coreEnd));
        }

        /// <summary>Min distance to any ocean-classified map edge (not limited to the barrier strip).</summary>
        public static bool TryGetOceanEdgeDistance(
            float x,
            float z,
            Rect bounds,
            WorldMapBoundaryLayout layout,
            out float oceanEdgeDistanceMeters)
        {
            oceanEdgeDistanceMeters = float.MaxValue;
            var found = false;

            if (layout.West == WorldMapBoundaryKind.Ocean)
            {
                found = true;
                oceanEdgeDistanceMeters = Mathf.Min(oceanEdgeDistanceMeters, x - bounds.xMin);
            }

            if (layout.East == WorldMapBoundaryKind.Ocean)
            {
                found = true;
                oceanEdgeDistanceMeters = Mathf.Min(oceanEdgeDistanceMeters, bounds.xMax - x);
            }

            if (layout.South == WorldMapBoundaryKind.Ocean)
            {
                found = true;
                oceanEdgeDistanceMeters = Mathf.Min(oceanEdgeDistanceMeters, z - bounds.yMin);
            }

            if (layout.North == WorldMapBoundaryKind.Ocean)
            {
                found = true;
                oceanEdgeDistanceMeters = Mathf.Min(oceanEdgeDistanceMeters, bounds.yMax - z);
            }

            return found;
        }

        /// <summary>
        /// Ocean edge distance only when the nearest map edge is ocean-classified.
        /// Prevents mixed-layout corner bleed (e.g. north mountains with west/east ocean).
        /// </summary>
        public static bool TryGetSideAwareOceanEdgeDistance(
            float x,
            float z,
            Rect bounds,
            WorldMapBoundaryLayout layout,
            out float oceanEdgeDistanceMeters)
        {
            oceanEdgeDistanceMeters = 0f;
            TryGetNearestEdgeSide(x, z, bounds, out var nearestSide, out _);
            if (layout.Get(nearestSide) != WorldMapBoundaryKind.Ocean)
                return false;

            return TryGetOceanEdgeDistance(x, z, bounds, layout, out oceanEdgeDistanceMeters);
        }

        /// <summary>Relative octave wavelengths as multiples of the map span (macro ≈ 0.70 × span).</summary>
        private const float CoastMacroSpanFraction = 0.70f;
        private const float CoastMesoScaleFraction = 0.2083f;
        private const float CoastMicroScaleFraction = 0.075f;
        /// <summary>
        ///     Finest ragged-detail wavelength (≈ 336 m on the Large tier). Without it the shore was a
        ///     smooth meander; this is the octave that gives bays and headlands a genuinely broken edge.
        /// </summary>
        private const float CoastFineScaleFraction = 0.028f;
        /// <summary>
        ///     Cove/rocky-point wavelength (≈ 144 m on the Large tier). Reference coastline work: the finest
        ///     octave used to be 336 m, so nothing below that existed and coves could not form at all.
        /// </summary>
        private const float CoastCoveScaleFraction = 0.012f;

        /// <summary>
        ///     Fixed octave weights of the signed shoreline displacement (they sum to 1).
        ///     <para>
        ///     Do NOT read articulation into these weights. Rebalancing 12 points of weight out of the 8400 m
        ///     macro octave and into the 250-900 m ones (0.40/0.26/0.18/0.10/0.06 -> 0.28/0.26/0.22/0.14/0.10)
        ///     changed per-edge articulation by at most 2 bay/headland pairs and moved the straightest edge the
        ///     WRONG way (measured on seed 1: South 1.26 ratio / 4 pairs -> 1.23 / 3). An edge is a 1-D slice of
        ///     the noise field, so it is as smooth as that slice happens to be; redistributing weight between
        ///     octaves does not change that.
        ///     </para>
        /// </summary>
        private const float CoastMacroWeight = 0.40f;
        private const float CoastMesoWeight = 0.26f;
        private const float CoastMicroWeight = 0.18f;
        private const float CoastFineWeight = 0.10f;
        private const float CoastCoveWeight = 0.06f;

        /// <summary>Per-side depth offsets so the four coasts decorrelate (zero-mean across the four).</summary>
        private const float CoastSideOffsetWestRingFraction = -0.08f;
        private const float CoastSideOffsetEastRingFraction = 0.08f;
        private const float CoastSideOffsetSouthRingFraction = -0.03f;
        private const float CoastSideOffsetNorthRingFraction = 0.03f;

        /// <summary>
        ///     LEGACY path: one-way FBM erosion. The shoreline can only cut inland and the geometric map
        ///     edges always stay wet. Retained so callers that do not opt into
        ///     <see cref="OceanCoastDisplacement.DisplacementRingFraction"/> keep their existing algebra.
        /// </summary>
        public static float WarpOceanEdgeDistance(
            float straightOceanEdgeDistanceMeters,
            float worldX,
            float worldZ,
            DeterministicNoise2D noise,
            float erosionAmplitudeMeters,
            float erosionScaleMeters) =>
            WarpOceanEdgeDistance(
                straightOceanEdgeDistanceMeters,
                worldX,
                worldZ,
                WorldMapEdgeSide.West,
                noise,
                new OceanCoastDisplacement(
                    0f,
                    0f,
                    0f,
                    0f,
                    erosionAmplitudeMeters,
                    erosionScaleMeters));

        /// <summary>
        ///     Displaces the nominal shoreline by an authored inland bias plus a signed, zero-centred
        ///     multi-octave field, so the coast grows bays inland AND peninsulas seaward around a mean the
        ///     author controls (see <see cref="ResolveInlandBiasMeters"/>). The result is floored at
        ///     <c>Max(straight - displacement, minWetMargin)</c>: that floor — with
        ///     <see cref="EvaluateOceanTrenchHeight"/>'s <c>trenchHeight &lt;= seaLevel - 6 - inwardT*18</c>
        ///     clamp — is what keeps the geometric map edges wet. Unlike the legacy path this DOES
        ///     increase the distance (seaward expansion) whenever the displacement is below the bias.
        /// </summary>
        public static float WarpOceanEdgeDistance(
            float straightOceanEdgeDistanceMeters,
            float worldX,
            float worldZ,
            WorldMapEdgeSide nearestSide,
            DeterministicNoise2D noise,
            in OceanCoastDisplacement displacement)
        {
            if (noise == null)
                return WarpOceanEdgeDistanceWithoutNoise(
                    straightOceanEdgeDistanceMeters, in displacement);

            if (displacement.RingWidthMeters <= 0f ||
                displacement.DisplacementRingFraction <= 0f ||
                displacement.LegacyAmplitudeMeters <= 0f)
                return LegacyWarpOceanEdgeDistance(
                    straightOceanEdgeDistanceMeters, worldX, worldZ, noise, in displacement);

            if (straightOceanEdgeDistanceMeters <= 0f)
                return ResolveMinWetMarginMeters(in displacement);

            var ringWidth = displacement.RingWidthMeters;
            noise.WarpCoordinates(
                worldX,
                worldZ,
                ringWidth * displacement.DomainWarpRingFraction,
                ringWidth,
                out var warpedX,
                out var warpedZ);

            var span = Mathf.Max(1f, displacement.LegacyScaleMeters);
            var macroScale = Mathf.Max(1f, span * CoastMacroSpanFraction);
            var mesoScale = Mathf.Max(1f, span * CoastMesoScaleFraction);
            var microScale = Mathf.Max(1f, span * CoastMicroScaleFraction);
            var fineScale = Mathf.Max(1f, span * CoastFineScaleFraction);
            var coveScale = Mathf.Max(1f, span * CoastCoveScaleFraction);

            // Every octave is centre-unit, so each is zero-mean and the stack sums to 1. The finest octave
            // is what makes the shore ragged rather than smoothly meandering.
            var signed = CentreUnit(noise.Fbm(warpedX / macroScale, warpedZ / macroScale, 3)) * CoastMacroWeight;
            signed += CentreUnit(noise.Fbm(
                warpedX / mesoScale + 7.13f,
                warpedZ / mesoScale - 3.71f,
                2)) * CoastMesoWeight;
            signed += CentreUnit(noise.Fbm(
                warpedX / microScale - 11.37f,
                warpedZ / microScale + 5.19f,
                2)) * CoastMicroWeight;
            signed += CentreUnit(noise.Fbm(
                warpedX / fineScale + 23.71f,
                warpedZ / fineScale - 17.43f,
                2)) * CoastFineWeight;
            signed += CentreUnit(noise.Fbm(
                warpedX / coveScale - 31.17f,
                warpedZ / coveScale + 41.09f,
                2)) * CoastCoveWeight;

            var delta = ResolveInlandBiasMeters(in displacement) +
                        (signed + ResolveSideOffsetRingFraction(nearestSide)) *
                        (ringWidth * displacement.DisplacementRingFraction *
                         ResolvePerEdgeAmplitude(nearestSide, in displacement)) +
                        ResolveEdgeUndulationMeters(worldX, worldZ, nearestSide, in displacement);
            var minWetMargin = ResolveMinWetMarginMeters(in displacement);
            return ApplyWetMarginFloor(
                straightOceanEdgeDistanceMeters - delta,
                minWetMargin,
                ringWidth * displacement.WetMarginSoftnessRingFraction);
        }

        /// <summary>
        ///     Holds the wet margin, hard by default. A plain <c>Max</c> collapses every displacement below
        ///     the floor onto ONE distance, so the whole band renders at a single profile height: that is a
        ///     flat shelf in front of the shore, with an abrupt lip where the clamp stops binding. Measured
        ///     on seed 1, the warped distance sat at exactly the floor across 150 m of edge with
        ///     <c>dWarped/dx = 0.00</c>.
        ///     <para>
        ///     With <paramref name="softnessMeters"/> &gt; 0 the floor becomes a softplus, which is still
        ///     <b>always</b> ≥ the floor (so the geometric edge stays wet) but approaches it asymptotically
        ///     instead of pinning to it. 0 reproduces the historical clamp exactly.
        ///     </para>
        /// </summary>
        public static float ApplyWetMarginFloor(float warpedMeters, float floorMeters, float softnessMeters)
        {
            if (softnessMeters <= 0.01f)
                return Mathf.Max(warpedMeters, floorMeters);

            var excess = (warpedMeters - floorMeters) / softnessMeters;
            // Stable softplus: exp overflows past ~88, and the identity below is exact for large excess.
            var soft = excess > 20f ? excess : Mathf.Log(1f + Mathf.Exp(excess));
            return floorMeters + soft * softnessMeters;
        }

        /// <summary>Wavelength of the edge-locked undulation, as a multiple of the ring width (~3 km on Large).</summary>
        private const float EdgeUndulationWavelengthRingMultiple = 3f;

        /// <summary>
        ///     Authored undulation of the shoreline, as a sinusoid along the edge.
        ///     <para>
        ///     WHY: articulation is determined by the 1-D slice of the noise field that happens to lie along an
        ///     edge, and six levers were measured failing to change it - octave weights, per-edge amplitude, the
        ///     margin depression, and cove flooding. Seed 1's South edge drew the second-highest per-edge
        ///     amplitude (1.100) and still came out the straightest of the four (path-length ratio 1.26, 4
        ///     bay/headland pairs against 15-26 elsewhere), while North drew the LOWEST amplitude (0.758) and
        ///     measured second-best. A sinusoid cannot be flat along an edge, so this is the only lever that
        ///     GUARANTEES coves on every side instead of hoping the seed cooperates.
        ///     </para>
        ///     <para>
        ///     Phased per side from the seed so the four coasts cannot mirror each other. Like the existing
        ///     per-side amplitude and depth offsets, the value steps where the nearest edge changes (the corner
        ///     diagonals); the amplitude is small enough that this is no worse than those offsets already are.
        ///     </para>
        /// </summary>
        public static float ResolveEdgeUndulationMeters(
            float worldX,
            float worldZ,
            WorldMapEdgeSide side,
            in OceanCoastDisplacement displacement)
        {
            var ringWidth = displacement.RingWidthMeters;
            if (ringWidth <= 0f || displacement.EdgeUndulationRingFraction <= 0f)
                return 0f;

            var wavelength = Mathf.Max(200f, ringWidth * EdgeUndulationWavelengthRingMultiple);
            var along = side is WorldMapEdgeSide.West or WorldMapEdgeSide.East ? worldZ : worldX;
            var phase = DrawEdgeUnit(
                displacement.Seed ^ unchecked((int)0x5EED17), side) * Mathf.PI * 2f;
            var amplitude = ringWidth * displacement.EdgeUndulationRingFraction;
            return Mathf.Sin(along / wavelength * Mathf.PI * 2f + phase) * amplitude;
        }

        /// <summary>
        ///     Amplitude multiplier for one ocean edge, drawn deterministically from the world seed inside the
        ///     authored <see cref="OceanCoastDisplacement.PerEdgeAmplitudeMin"/>/
        ///     <see cref="OceanCoastDisplacement.PerEdgeAmplitudeMax"/> bounds. This is what gives the four
        ///     coasts different personalities instead of one island with four similar sides: a low draw is a
        ///     straight cliffy coast, a high draw a deeply embayed one with long peninsulas. The same seed
        ///     always reproduces the same character, and min == max switches the spread off entirely.
        /// </summary>
        public static float ResolvePerEdgeAmplitude(
            WorldMapEdgeSide side,
            in OceanCoastDisplacement displacement)
        {
            var low = Mathf.Min(displacement.PerEdgeAmplitudeMin, displacement.PerEdgeAmplitudeMax);
            var high = Mathf.Max(displacement.PerEdgeAmplitudeMin, displacement.PerEdgeAmplitudeMax);
            if (high - low <= 1e-4f)
                return low;

            return Mathf.Lerp(low, high, DrawEdgeUnit(displacement.Seed, side));
        }

        /// <summary>Stable per-(seed, edge) draw in [0,1); a splitmix-style avalanche of the two.</summary>
        private static float DrawEdgeUnit(int seed, WorldMapEdgeSide side)
        {
            unchecked
            {
                var h = (uint)seed * 2654435761u + ((uint)side + 1u) * 0x9E3779B9u;
                h ^= h >> 15;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777216f;
            }
        }

        /// <summary>
        ///     Authored inland (positive) displacement bias in meters. This is the deliberate non-zero
        ///     mean the legacy one-way erosion supplied; the signed octaves ride on top of it so bays and
        ///     peninsulas survive. 0 when the ring is absent or the signed path is disabled.
        /// </summary>
        public static float ResolveInlandBiasMeters(in OceanCoastDisplacement displacement)
        {
            if (displacement.RingWidthMeters <= 0f || displacement.DisplacementRingFraction <= 0f)
                return 0f;

            return displacement.RingWidthMeters *
                   Mathf.Clamp(displacement.InlandBiasRingFraction, 0f, 1f);
        }

        private static float WarpOceanEdgeDistanceWithoutNoise(
            float straightOceanEdgeDistanceMeters,
            in OceanCoastDisplacement displacement) =>
            displacement.LegacyAmplitudeMeters > 0f
                ? Mathf.Max(0f, straightOceanEdgeDistanceMeters)
                : Mathf.Max(straightOceanEdgeDistanceMeters, ResolveMinWetMarginMeters(in displacement));

        private static float LegacyWarpOceanEdgeDistance(
            float straightOceanEdgeDistanceMeters,
            float worldX,
            float worldZ,
            DeterministicNoise2D noise,
            in OceanCoastDisplacement displacement)
        {
            if (straightOceanEdgeDistanceMeters <= 0f || displacement.LegacyAmplitudeMeters <= 0f)
                return Mathf.Max(0f, straightOceanEdgeDistanceMeters);

            var scale = Mathf.Max(1f, displacement.LegacyNoiseScaleMeters);
            var macro = noise.Fbm(worldX / scale, worldZ / scale, 4);
            var detail = noise.Fbm(
                worldX / (scale * 0.42f) + 19.1f, worldZ / (scale * 0.42f) - 7.3f, 3);
            var erosion = (macro * 0.62f + detail * 0.38f) * displacement.LegacyAmplitudeMeters;
            return Mathf.Max(0f, straightOceanEdgeDistanceMeters - erosion);
        }

        /// <summary>Wet-edge floor (meters). 0 when the ring is absent or the displacement is disabled.</summary>
        public static float ResolveMinWetMarginMeters(in OceanCoastDisplacement displacement)
        {
            if (displacement.RingWidthMeters <= 0f || displacement.DisplacementRingFraction <= 0f)
                return 0f;

            return displacement.RingWidthMeters *
                   Mathf.Clamp(displacement.MinWetMarginRingFraction, 0f, 0.9f);
        }

        /// <summary>
        ///     Peak absolute displacement (meters); scales linearly with the ring width. Uses the HIGHEST
        ///     per-edge amplitude the seed can roll, so this stays a true upper bound for every edge (it feeds
        ///     <see cref="ResolveCoastReachMeters"/>, which must cover the whole coast band).
        /// </summary>
        public static float ResolvePeakDisplacementMeters(in OceanCoastDisplacement displacement)
        {
            var offsetPeak = Mathf.Max(
                Mathf.Abs(CoastSideOffsetWestRingFraction),
                Mathf.Abs(CoastSideOffsetEastRingFraction));
            var amplitudePeak = Mathf.Max(
                displacement.PerEdgeAmplitudeMin, displacement.PerEdgeAmplitudeMax);
            var signedPeak = displacement.RingWidthMeters * displacement.DisplacementRingFraction *
                             amplitudePeak *
                             (CoastMacroWeight + CoastMesoWeight + CoastMicroWeight + CoastFineWeight +
                              CoastCoveWeight + offsetPeak);
            // The inland bias is a one-sided mean, so the total reach is the bias plus the signed peak. The
            // edge undulation is added on top so the classifier's coast reach still covers the shore band at
            // the undulation's extremes - miss it here and shore cells at a bay peak would go unclassified.
            return signedPeak +
                   displacement.RingWidthMeters * displacement.EdgeUndulationRingFraction +
                   ResolveInlandBiasMeters(in displacement);
        }

        /// <summary>
        ///     Largest straight edge distance (meters) that can still warp INTO the beach band — i.e. the
        ///     inland extent of the shore the classifier must consider, so the painted shore band keeps
        ///     matching the gameplay shore.
        /// </summary>
        /// <param name="stripWidthMeters">Authored coast strip width (offshore + shelf + beach).</param>
        /// <param name="barrierDepthMeters">Authored edge barrier depth; the classifier's legacy reach basis.</param>
        /// <param name="displacement">Displacement bundle; its ring width selects the active path.</param>
        public static float ResolveCoastReachMeters(
            float stripWidthMeters,
            float barrierDepthMeters,
            in OceanCoastDisplacement displacement)
        {
            if (displacement.RingWidthMeters <= 0f || displacement.DisplacementRingFraction <= 0f)
            {
                // Legacy one-way erosion: exactly the pre-existing reach, so no baseline drift.
                return Mathf.Max(0f, barrierDepthMeters) +
                       Mathf.Max(0f, displacement.LegacyAmplitudeMeters);
            }

            // Signed displacement: the band's outer rim is the strip; seaward expansion reaches one peak.
            return Mathf.Max(0f, stripWidthMeters) +
                   ResolvePeakDisplacementMeters(in displacement);
        }

        /// <summary>Constant per-side depth offset (meters), zero-mean across the four map edges.</summary>
        public static float ResolveSideOffsetMeters(
            WorldMapEdgeSide side,
            in OceanCoastDisplacement displacement) =>
            ResolveSideOffsetRingFraction(side) * displacement.RingWidthMeters *
            displacement.DisplacementRingFraction;

        private static float ResolveSideOffsetRingFraction(WorldMapEdgeSide side) => side switch
        {
            WorldMapEdgeSide.West => CoastSideOffsetWestRingFraction,
            WorldMapEdgeSide.East => CoastSideOffsetEastRingFraction,
            WorldMapEdgeSide.South => CoastSideOffsetSouthRingFraction,
            _ => CoastSideOffsetNorthRingFraction
        };

        private static float CentreUnit(float unit01) => (unit01 - 0.5f) * 2f;

        /// <summary>
        ///     Highs-only soft approach inland of the beach core. Never lifts lows toward sea.
        ///     Falloff width is clamped to the edge barrier depth so it cannot outrun hydrology/playable insets.
        /// </summary>
        public static float EvaluateOceanCoastFalloff(
            float rawHeight,
            float seaLevel,
            float oceanEdgeDistanceMeters,
            float coastCoreDepthMeters,
            float falloffWidthMeters,
            float barrierDepthMeters,
            float dryShoulderElevationMeters)
        {
            var effectiveFalloff = Mathf.Min(
                Mathf.Max(0f, falloffWidthMeters),
                Mathf.Max(1f, barrierDepthMeters));
            if (effectiveFalloff <= 1f || oceanEdgeDistanceMeters >= effectiveFalloff)
                return rawHeight;

            var coastCore = Mathf.Clamp(coastCoreDepthMeters, 0f, effectiveFalloff);
            if (oceanEdgeDistanceMeters <= coastCore)
                return rawHeight;

            var dryShoulder = seaLevel + Mathf.Max(0f, dryShoulderElevationMeters);
            if (rawHeight <= dryShoulder)
                return rawHeight;

            var inlandT = SmoothStep01(Mathf.InverseLerp(
                coastCore, effectiveFalloff, oceanEdgeDistanceMeters));
            return Mathf.Lerp(dryShoulder, rawHeight, inlandT);
        }

        /// <summary>
        ///     Lifts inland lows to sea + dryFloor without changing ocean trench/beach core heights.
        ///     Soft-blends across <paramref name="blendMeters"/> inland of the coast strip.
        /// </summary>
        public static float ApplyInlandDryFloor(
            float height,
            float seaLevel,
            float oceanEdgeDistanceMeters,
            float coastCoreDepthMeters,
            float dryFloorMetersAboveSea,
            float blendMeters)
        {
            if (dryFloorMetersAboveSea <= 0f)
                return height;

            var floor = seaLevel + dryFloorMetersAboveSea;
            if (height >= floor)
                return height;

            var coastCore = Mathf.Max(0f, coastCoreDepthMeters);
            if (oceanEdgeDistanceMeters <= coastCore)
                return height;

            var blend = Mathf.Max(1f, blendMeters);
            var t = SmoothStep01(Mathf.InverseLerp(
                coastCore, coastCore + blend, oceanEdgeDistanceMeters));
            if (t <= 0.001f)
                return height;

            return Mathf.Lerp(height, floor, t);
        }

        /// <summary>True when <paramref name="x"/>/<paramref name="z"/> lies inside an ocean edge strip.</summary>
        public static bool TryGetOceanCoastDistance(
            float x,
            float z,
            Rect bounds,
            float stripDepthMeters,
            WorldMapBoundaryLayout layout,
            out float edgeDistanceMeters)
        {
            edgeDistanceMeters = 0f;
            if (stripDepthMeters <= 1f)
                return false;

            if (!TryGetSideAwareOceanEdgeDistance(x, z, bounds, layout, out edgeDistanceMeters))
                return false;

            return edgeDistanceMeters < stripDepthMeters;
        }

        private static float ResolveBeachInlandHeight(
            float landHeight,
            float seaLevel,
            float beachMaxElevationMeters)
        {
            var dryCap = seaLevel + Mathf.Max(0f, beachMaxElevationMeters);
            return landHeight <= dryCap ? landHeight : dryCap;
        }

        private static float SmoothStep01(float t) => t * t * (3f - 2f * t);
    }
}
