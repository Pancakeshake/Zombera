using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Serialized-profile values that drive footprint control-point density, fitting tolerances and
    /// the bounded carve/fit/repair loop. Kept separate from the Crest spline presets because the
    /// carver and the road builder consume it without any Crest dependency.
    /// </summary>
    public readonly struct InlandWaterFootprintOptions
    {
        public readonly float MinPointSpacingMeters;
        public readonly float MaxPointSpacingMeters;
        public readonly float LateralToleranceMeters;
        public readonly float WidthToleranceMeters;
        public readonly float HeightToleranceMeters;
        public readonly float BankHeightToleranceMeters;
        public readonly float MinimumBedClearanceMeters;
        public readonly float MaximumBankExtensionMeters;
        public readonly int RepairPassLimit;

        /// <summary>
        ///     Resolved minimum WET half-width for an ordinary river control, i.e.
        ///     <c>HydrologyProfile.MinRiverWidthMeters * 0.5</c>. Zero means "no profile floor", which is
        ///     the behaviour of an option set built without a hydrology profile (tests, defaults).
        ///     <para>
        ///     This exists because the waterline fit used to floor an adopted half-width at
        ///     <c>MinCredibleBankMeters</c> (2 m) rather than at the profile's own minimum, which silently
        ///     collapsed ordinary controls to 4-20 m full width against a 40 m plan. That collapse then
        ///     forced the carver's raster bed-radius floor (8 m) ABOVE the rendered width, so the water's
        ///     edge sat on the excavated slope with no bank rim over it and the freeboard gate failed.
        ///     </para>
        /// </summary>
        public readonly float MinimumWetHalfWidthMeters;

        public InlandWaterFootprintOptions(
            float minPointSpacingMeters,
            float maxPointSpacingMeters,
            float lateralToleranceMeters,
            float widthToleranceMeters,
            float heightToleranceMeters,
            float bankHeightToleranceMeters,
            float minimumBedClearanceMeters,
            float maximumBankExtensionMeters,
            int repairPassLimit,
            float minimumWetHalfWidthMeters = 0f)
        {
            MinPointSpacingMeters = Mathf.Max(0f, minPointSpacingMeters);
            MaxPointSpacingMeters = Mathf.Max(MinPointSpacingMeters, maxPointSpacingMeters);
            LateralToleranceMeters = Mathf.Max(0.05f, lateralToleranceMeters);
            WidthToleranceMeters = Mathf.Max(0.05f, widthToleranceMeters);
            HeightToleranceMeters = Mathf.Max(0.01f, heightToleranceMeters);
            BankHeightToleranceMeters = Mathf.Max(0.01f, bankHeightToleranceMeters);
            MinimumBedClearanceMeters = Mathf.Max(0.05f, minimumBedClearanceMeters);
            MaximumBankExtensionMeters = Mathf.Max(0f, maximumBankExtensionMeters);
            RepairPassLimit = Mathf.Max(0, repairPassLimit);
            MinimumWetHalfWidthMeters = Mathf.Max(0f, minimumWetHalfWidthMeters);
        }

        /// <summary>Authored defaults, matching the WorldWaterProfile field initializers.</summary>
        public static InlandWaterFootprintOptions Default => new(
            minPointSpacingMeters: PresentSpacingMeters,
            maxPointSpacingMeters: 192f,
            lateralToleranceMeters: 8f,
            widthToleranceMeters: 8f,
            heightToleranceMeters: 0.25f,
            bankHeightToleranceMeters: 0.25f,
            minimumBedClearanceMeters: 0.5f,
            maximumBankExtensionMeters: 32f,
            repairPassLimit: 2);

        /// <summary>True when the struct carries real values rather than <c>default</c>.</summary>
        public bool IsSpecified => MaxPointSpacingMeters > 0f;

        /// <summary>
        ///     Minimum spacing between RENDER control points, in metres.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This single number decides how many GameObjects a water build creates, because each control point
        ///     becomes FOUR: a <c>SplinePoint</c> plus its data, flow and wave components
        ///     (<c>CrestInlandSplineFactory.AddPoint</c>). Every one is destroyed and recreated on every build,
        ///     which is where the water stage's time goes - measured on the editor log,
        ///     <c>clear=193 385 ms</c> against <c>spawnRivers=800 ms</c>.
        ///     </para>
        ///     <para>
        ///     It was 16 m, one control point per planning cell. That is the density the CARVE needs - the
        ///     rasteriser stamps a disc per point, so samples further apart than the disc radius leave the course
        ///     undug and the river comes out as beads - but it is far finer than the RENDER needs, because Crest
        ///     interpolates a smooth spline through its control points. Carve density belongs to the course
        ///     polyline; render density is this.
        ///     </para>
        ///     <para>
        ///     96 m is about 2.4x the rendered river half-width, the scale at which the spline's own curvature
        ///     stops tracking the terrain. This is a FLOOR, not a resampling: the tolerance-driven simplifier
        ///     still keeps every point the shape needs, so a bendy or steep reach stays dense.
        ///     </para>
        /// </remarks>
        public const float PresentSpacingMeters = 96f;

        public InlandWaterFootprintOptions Normalized() => IsSpecified ? this : Default;

        /// <summary>Copy carrying a resolved minimum wet half-width, leaving every other value intact.</summary>
        public InlandWaterFootprintOptions WithMinimumWetHalfWidth(float minimumWetHalfWidthMeters) =>
            new(
                MinPointSpacingMeters,
                MaxPointSpacingMeters,
                LateralToleranceMeters,
                WidthToleranceMeters,
                HeightToleranceMeters,
                BankHeightToleranceMeters,
                MinimumBedClearanceMeters,
                MaximumBankExtensionMeters,
                RepairPassLimit,
                minimumWetHalfWidthMeters);

        /// <summary>
        ///     Resolves the hydrology profile's minimum wet half-width into this option set. Idempotent: an
        ///     option set that already carries a floor, or a null profile, is returned unchanged.
        ///     <para>
        ///     Applied centrally by <c>HydrologyPlan.EnsureFootprintPlan</c> rather than at each call site,
        ///     because the footprint is built lazily by whichever caller arrives first — the carver, the
        ///     carve stage, or the Crest renderer. Resolving it per call site left the renderer able to
        ///     build an unfloored footprint that every later caller then inherited.
        ///     </para>
        /// </summary>
        public InlandWaterFootprintOptions WithProfileFloor(HydrologyProfile hydrology)
        {
            if (hydrology == null || MinimumWetHalfWidthMeters > 0f)
                return this;
            return WithMinimumWetHalfWidth(hydrology.MinRiverWidthMeters * 0.5f);
        }

        public static InlandWaterFootprintOptions FromWater(WorldWaterProfile water)
        {
            if (water == null)
                return Default;
            return new InlandWaterFootprintOptions(
                water.MinPointSpacing,
                water.MaxPointSpacing,
                water.MaximumEdgeError,
                water.MaximumEdgeError,
                water.BankHeightTolerance,
                water.BankHeightTolerance,
                water.MinimumBedClearance,
                water.MaximumEdgeError * 4f,
                water.RepairPassLimit);
        }

        /// <summary>
        ///     Water-driven options plus the hydrology profile's resolved minimum wet half-width, which is
        ///     what stops the waterline fit collapsing an ordinary river control below its authored width.
        /// </summary>
        public static InlandWaterFootprintOptions FromWater(
            WorldWaterProfile water,
            HydrologyProfile hydrology)
        {
            var options = FromWater(water);
            if (hydrology == null)
                return options;

            return new InlandWaterFootprintOptions(
                options.MinPointSpacingMeters,
                options.MaxPointSpacingMeters,
                options.LateralToleranceMeters,
                options.WidthToleranceMeters,
                options.HeightToleranceMeters,
                options.BankHeightToleranceMeters,
                options.MinimumBedClearanceMeters,
                options.MaximumBankExtensionMeters,
                options.RepairPassLimit,
                hydrology.MinRiverWidthMeters * 0.5f);
        }
    }
}
