using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Applies river/lake/ocean carving into a landform height field and hydrology plan.
    /// <para>
    /// Ocean stays on the mask-driven path here; inland water is delegated to
    /// <see cref="HydrologyInlandCarver"/>, which carves from the same medial spline and widths the
    /// Crest ribbon renders. That replaced the earlier per-point disc stamping and the lake carve
    /// that followed raw binary basin cells, neither of which could match the rendered ribbon.
    /// </para>
    /// </summary>
    public static class HydrologyCarver
    {
        public static void Carve(LandformField field, HydrologyPlan plan, HydrologyProfile profile) =>
            Carve(field, plan, profile, InlandWaterFootprintOptions.Default);

        public static void Carve(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintOptions options) =>
            Carve(field, plan, profile, exclusionMask: null, oceanMask: null, options);

        public static void Carve(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            bool[] exclusionMask,
            bool[] oceanMask = null) =>
            Carve(field, plan, profile, exclusionMask, oceanMask, InlandWaterFootprintOptions.Default);

        public static void Carve(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            bool[] exclusionMask,
            bool[] oceanMask,
            InlandWaterFootprintOptions options)
        {
            if (field == null || plan == null || profile == null) return;
            var resolved = options.Normalized();
            var footprint = plan.EnsureFootprintPlan(profile, resolved);

            // Fit lakes to the terrain's own waterline BEFORE carving. The rendered ribbon under-covers its
            // basin - measured: ground at the ribbon edge still sat a mean 15.4 m below the water surface -
            // so the water plane ended inside the basin and stood proud as a vertical wall. Fitting against
            // the natural terrain is the only time this is well defined: after a carve the waterline has
            // already been pulled to wherever the previous ribbon ended.
            footprint.WidenLakesToWaterline(field, Mathf.Max(256f, profile.CarveShoulderWidthMeters * 4f));

            CarveOcean(field, plan, profile.SeaLevelWorldY, oceanMask);
            CarveInland(field, plan, profile, footprint, exclusionMask, markWater: true);
            ApplyInlandBathymetry(field, plan, profile, updatePlanDepths: true);
            footprint.FitToCarvedField(field, resolved);
            RefreshDistanceField(plan);
        }

        /// <summary>Height-only carve before a full <see cref="HydrologySolver.Solve"/> refresh.</summary>
        public static void CarveHeights(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            bool[] exclusionMask)
        {
            if (field == null || plan == null || profile == null) return;
            var footprint = plan.EnsureFootprintPlan(profile, InlandWaterFootprintOptions.Default);

            CarveOceanHeights(field, profile.SeaLevelWorldY);
            CarveInland(field, plan, profile, footprint, exclusionMask, markWater: false);
            ApplyInlandBathymetry(field, plan, profile, updatePlanDepths: false);
        }

        /// <summary>
        /// Shared inland entry point. <c>RiverCarveStrength</c> scales how far each cell moves toward
        /// its cross-section target; the bathymetry pass below still guarantees bed clearance.
        /// </summary>
        private static void CarveInland(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintPlan footprint,
            bool[] exclusionMask,
            bool markWater)
        {
            // Publish the forbidden cells so validation is scoped exactly as the carve is: rasterisation
            // and carving both skip pad-protected cells, so demanding a bed there is a false failure.
            footprint.CarveExclusionMask = exclusionMask;

            HydrologyInlandCarver.Apply(
                field,
                plan,
                profile,
                footprint,
                exclusionMask,
                Mathf.Clamp(profile.RiverCarveStrength, 0f, 1f),
                markWater);

            var stamped = markWater ? new bool[plan.WaterClass.Length] : null;

            HydrologyInlandCarver.Apply(
                field,
                plan,
                profile,
                footprint,
                exclusionMask,
                Mathf.Clamp(profile.RiverCarveStrength, 0f, 1f),
                markWater,
                stamped);

            if (stamped != null)
                ReconcileInlandWaterClasses(plan, stamped);
        }

        /// <summary>
        /// Drops inland water class from every cell no rendered ribbon claimed, so the plan's water and the
        /// water the Crest ribbon renders cannot disagree.
        /// <para>
        /// The solver marks water by rasterising whole basins and full river courses; the carve floods only
        /// the rendered ribbon, and only where it is not carve-excluded or above the land-elevation ceiling.
        /// The difference used to stay classified as water on terrain nothing had dug, and
        /// <see cref="ApplyInlandBathymetry"/> then excavated that whole basin to clearance - so the pit was
        /// basin-shaped while the water was ribbon-shaped, leaving a stepped band of dry carved basin floor
        /// around every lake and river cells rendering water over undug ground.
        /// </para>
        /// <para>
        /// Cells the carve DID claim are kept unconditionally: the carve claims a cell whenever it is inside
        /// the rendered ribbon regardless of how deep that pass dug, so a channel that was never dug is
        /// still classified and is still caught by the bed-clearance gate.
        /// </para>
        /// </summary>
        private static void ReconcileInlandWaterClasses(HydrologyPlan plan, bool[] stamped)
        {
            var count = Mathf.Min(plan.WaterClass.Length, stamped.Length);
            for (var i = 0; i < count; i++)
            {
                var waterClass = plan.WaterClass[i];
                if (waterClass != WorldWaterClass.River && waterClass != WorldWaterClass.Lake)
                    continue;
                if (stamped[i])
                    continue;

                plan.WaterClass[i] = WorldWaterClass.None;
            }
        }

        /// <summary>
        /// Ensures inland water beds have minimum clearance below their preserved surfaces.
        /// Only applies to low-land water cells (no mountain slots).
        /// DepthMeters stays stamp/gameplay-scale.
        /// </summary>
        private static void ApplyInlandBathymetry(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            bool updatePlanDepths)
        {
            var sea = profile.SeaLevelWorldY;
            var maxLandY = sea + profile.MaxRiverLandElevationAboveSeaMeters;
            var riverClearance = Mathf.Max(0.25f, profile.MinRiverBedDepthBelowSea);
            var lakeClearance = Mathf.Max(0.5f, profile.MinLakeBedDepthBelowSea);
            var maxGameplayDepth = Mathf.Max(profile.MaxRiverDepthMeters, profile.LakeMinimumDepthMeters);

            var count = Mathf.Min(plan.WaterClass.Length, field.WorldHeights.Length);
            for (var i = 0; i < count; i++)
            {
                var waterClass = plan.WaterClass[i];
                if (waterClass != WorldWaterClass.River && waterClass != WorldWaterClass.Lake)
                    continue;
                if (field.WorldHeights[i] > maxLandY)
                    continue;

                var clearance = waterClass == WorldWaterClass.Lake ? lakeClearance : riverClearance;
                var bedFloor = plan.SurfaceWorldY[i] - clearance;
                field.WorldHeights[i] = Mathf.Min(field.WorldHeights[i], bedFloor);
                if (!updatePlanDepths)
                    continue;

                var stampDepth = plan.DepthMeters[i];
                if (stampDepth <= 0f)
                {
                    stampDepth = waterClass == WorldWaterClass.Lake
                        ? profile.LakeMinimumDepthMeters * 0.5f
                        : profile.MinRiverDepthMeters;
                }

                plan.DepthMeters[i] = Mathf.Min(stampDepth, maxGameplayDepth);
            }
        }

        private static void CarveOceanHeights(LandformField field, float seaLevel)
        {
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var fi = field.Index(x, z);
                    if (field.WorldHeights[fi] > seaLevel) continue;
                    field.WorldHeights[fi] = Mathf.Min(field.WorldHeights[fi], seaLevel - 0.25f);
                }
            }
        }

        private static void CarveOcean(LandformField field, HydrologyPlan plan, float seaLevel) =>
            CarveOcean(field, plan, seaLevel, oceanMask: null);

        private static void CarveOcean(
            LandformField field,
            HydrologyPlan plan,
            float seaLevel,
            bool[] oceanMask)
        {
            if (oceanMask != null && oceanMask.Length == field.Width * field.Height)
            {
                for (var i = 0; i < oceanMask.Length; i++)
                {
                    if (!oceanMask[i]) continue;
                    if (i >= plan.WaterClass.Length) continue;

                    plan.WaterClass[i] = WorldWaterClass.Ocean;
                    plan.SurfaceWorldY[i] = seaLevel;
                    plan.DepthMeters[i] = seaLevel - field.WorldHeights[i];
                    field.WorldHeights[i] = Mathf.Min(field.WorldHeights[i], seaLevel - 0.25f);
                }

                return;
            }

            for (var z = 0; z < field.Height && z < plan.Height; z++)
            {
                for (var x = 0; x < field.Width && x < plan.Width; x++)
                {
                    var fi = field.Index(x, z);
                    var pi = plan.Index(x, z);
                    if (plan.WaterClass[pi] != WorldWaterClass.Ocean &&
                        field.WorldHeights[fi] > seaLevel)
                        continue;

                    plan.WaterClass[pi] = WorldWaterClass.Ocean;
                    plan.SurfaceWorldY[pi] = seaLevel;
                    plan.DepthMeters[pi] = seaLevel - field.WorldHeights[fi];
                    field.WorldHeights[fi] = Mathf.Min(field.WorldHeights[fi], seaLevel - 0.25f);
                }
            }
        }

        private static void RefreshDistanceField(HydrologyPlan plan) =>
            HydrologyDistanceField.Compute(plan);
    }
}
