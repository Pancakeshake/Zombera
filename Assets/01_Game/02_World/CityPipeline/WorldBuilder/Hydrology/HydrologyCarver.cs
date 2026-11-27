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
        /// <summary>
        /// How far below the surrounding ground an INTERIOR lake control's surface is placed when that ground
        /// stands at or above the lake's level. Taken from the hand-authored seed 1 spline, which lowered its
        /// control to 79.9 m where the pad beneath it was flattened to 88.9 m.
        /// <para>
        /// The END controls are not dipped at all any more: the terrain-derived span fit places them where the
        /// ground meets the lake's level and buries them there, so they need no dip - and dipping them as well
        /// sank an already-hidden end 50 m deeper.
        /// </para>
        /// </summary>
        private const float LakeDipBelowGroundMeters = 9f;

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
            InlandWaterFootprintOptions options,
            float[] preCarveHeights) =>
            Carve(field, plan, profile, exclusionMask: null, oceanMask: null, options, preCarveHeights);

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
            InlandWaterFootprintOptions options,
            float[] preCarveHeights = null)
        {
            if (field == null || plan == null || profile == null) return;
            var resolved = options.Normalized().WithProfileFloor(profile);
            // The field is threaded in so a terrain-following ditch can sample the ground it follows.
            var footprint = plan.EnsureFootprintPlan(profile, resolved, field);

            // Lake widths are the profile's IDEAL carve radius and nothing here re-fits them. Widening a lake to
            // the terrain's own waterline was tried and removed: it ratcheted the width out to whatever the
            // outward search reached (361 m -> 616 m on seed 1), and every measurement-based width fed the
            // uphill-overshoot repair. The ribbon's edge is sealed instead by the concealed band plus the raise
            // closure below, which shape the GROUND around a level lake rather than moving the water.

            CarveOcean(field, plan, profile.SeaLevelWorldY, oceanMask);
            CarveInland(field, plan, profile, footprint, exclusionMask, markWater: true, preCarveHeights);
            // The authored ring is the lake. The ribbon above is only its profile, so the basin itself
            // is dug and classified from the polygon the renderer also draws.
            footprint.CarveLakeBasins(field, profile);
            PublishOceanForbiddenCells(footprint, exclusionMask, plan);
            ApplyInlandBathymetry(field, plan, profile, updatePlanDepths: true, footprint.InteriorBedMask);
            footprint.FitToCarvedField(field, resolved);
            RefreshDistanceField(plan);
        }

        /// <summary>
        ///     Adds the plan's Ocean-owned cells to the mask validation reads, so bed-clearance validation is
        ///     scoped exactly as the carve is.
        ///     <para>
        ///     <see cref="HydrologyInlandCarver"/> refuses a cell the plan owns as
        ///     <see cref="WorldWaterClass.Ocean"/> (the ocean carve already claimed it), so no pass —
        ///     including <c>ApplyInlandBathymetry</c>, which is scoped to the interior-bed mask only the dig
        ///     stamps — will ever leave a bed there. Without this the gate demands a bed on ocean-owned ground
        ///     and fails the whole world: once the signed shoreline displacement pushes land into the ocean
        ///     ring, a lake mouth (<c>role=Mouth, LakeConnection</c>) lands inside it and reports a
        ///     BedClearance shortfall against <c>MinLakeBedDepthBelowSea</c> that no repair pass can fix,
        ///     because the carve was never allowed to dig it. This is the same false-failure class the
        ///     city-pad mask was published to close, widened to the ocean band.
        ///     </para>
        /// </summary>
        private static void PublishOceanForbiddenCells(
            InlandWaterFootprintPlan footprint,
            bool[] exclusionMask,
            HydrologyPlan plan)
        {
            var waterClass = plan?.WaterClass;
            if (footprint == null || waterClass == null || waterClass.Length == 0)
                return;

            var length = waterClass.Length;
            var combined = new bool[length];
            var maskLength = exclusionMask != null ? Mathf.Min(length, exclusionMask.Length) : 0;
            for (var i = 0; i < length; i++)
                combined[i] = (i < maskLength && exclusionMask[i]) ||
                              waterClass[i] == WorldWaterClass.Ocean;

            footprint.CarveExclusionMask = combined;
        }

        /// <summary>Height-only carve before a full <see cref="HydrologySolver.Solve"/> refresh.</summary>
        public static void CarveHeights(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            bool[] exclusionMask)
        {
            if (field == null || plan == null || profile == null) return;
            var footprint = plan.EnsureFootprintPlan(
                profile, InlandWaterFootprintOptions.Default.WithProfileFloor(profile));

            CarveOceanHeights(field, profile.SeaLevelWorldY);
            CarveInland(field, plan, profile, footprint, exclusionMask, markWater: false);            ApplyInlandBathymetry(field, plan, profile, updatePlanDepths: false);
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
            bool markWater,
            float[] preCarveHeights = null)
        {
            // Publish the forbidden cells so validation is scoped exactly as the carve is: rasterisation
            // and carving both skip pad-protected cells, so demanding a bed there is a false failure.
            footprint.CarveExclusionMask = exclusionMask;

            // Authored carve strength wins when the tuning asset is bound; see RiverCarveTuningProfile.
            var carveStrength = profile.RiverCarveTuning != null
                ? profile.RiverCarveTuning.CarveStrength
                : Mathf.Clamp(profile.RiverCarveStrength, 0f, 1f);

            // ONE CALL, WITH THE MASKS. This used to invoke Apply twice - once bare, once with the
            // stamped/interior-bed records - because an A/B on a pinned pipeline path measured a different
            // carved field with and without the bare call. That measurement was taken against the old
            // per-feature dig/raise pairing, where the raise was written immediately and passing null instead
            // of a fresh interior-bed array changed which writes it made. The raise is now recorded pass-wide
            // and committed once against the dig's own masks, so a second call would only re-dig settled
            // ground and re-commit a bank the first pass had already shaped - and the bare call's null
            // interior-bed record would let a bank overwrite a bed the dig had just cut.
            var stamped = markWater ? new bool[plan.WaterClass.Length] : null;
            var interiorBed = markWater ? new bool[plan.WaterClass.Length] : null;

            HydrologyInlandCarver.Apply(
                field,
                plan,
                profile,
                footprint,
                exclusionMask,
                carveStrength,
                markWater,
                stamped,
                interiorBed,
                preCarveHeights);

            if (stamped != null)
                ReconcileInlandWaterClasses(plan, stamped);

            footprint.InteriorBedMask = interiorBed;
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
        public static void ReconcileInlandWaterClasses(HydrologyPlan plan, bool[] stamped)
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
                // A dry cell has no bed: the depth was stamped while the water class was still set, so it
                // outlived the water and a river point on it measured a bed tens of metres deep (round 118).
                if (i < plan.DepthMeters.Length)
                    plan.DepthMeters[i] = 0f;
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
            bool updatePlanDepths,
            bool[] interiorBedMask = null)
        {
            var sea = profile.SeaLevelWorldY;
            var maxLandY = sea + profile.MaxRiverLandElevationAboveSeaMeters;
            var riverClearance = Mathf.Max(0.25f, profile.MinRiverBedDepthBelowSea);
            var lakeClearance = Mathf.Max(0.5f, profile.MinLakeBedDepthBelowSea);
            var maxGameplayDepth = Mathf.Max(profile.MaxRiverDepthMeters, profile.MinLakeBedDepthBelowSea);

            var count = Mathf.Min(plan.WaterClass.Length, field.WorldHeights.Length);
            var seenLake = 0;
            var seenRiver = 0;
            var skippedCeiling = 0;
            var skippedNotInteriorBed = 0;
            var dug = 0;
            for (var i = 0; i < count; i++)
            {
                var waterClass = plan.WaterClass[i];
                if (waterClass != WorldWaterClass.River && waterClass != WorldWaterClass.Lake)
                    continue;
                if (waterClass == WorldWaterClass.Lake) seenLake++; else seenRiver++;
                if (field.WorldHeights[i] > maxLandY)
                {
                    skippedCeiling++;
                    continue;
                }

                // Top up clearance ONLY where the carve excavated the interior bed. Digging every classified
                // cell flattens the shore blend - the cross-section deliberately rises back to the water
                // surface between the bed and the shoreline - so the water's edge ends up standing above
                // flat excavated ground instead of meeting rising land. Measured on seed 1 lake
                // 13308609463662049896: ground at the rendered edge read 84.9 = surface 88.9 minus the 4 m
                // lake clearance on nearly every control, i.e. bed floor right out to the waterline.
                if (interiorBedMask != null && i < interiorBedMask.Length && !interiorBedMask[i])
                {
                    skippedNotInteriorBed++;
                    continue;
                }

                var clearance = waterClass == WorldWaterClass.Lake ? lakeClearance : riverClearance;
                var bedFloor = plan.SurfaceWorldY[i] - clearance;
                if (field.WorldHeights[i] > bedFloor)
                    dug++;
                field.WorldHeights[i] = Mathf.Min(field.WorldHeights[i], bedFloor);
                if (!updatePlanDepths)
                    continue;

                var stampDepth = plan.DepthMeters[i];
                if (stampDepth <= 0f)
                {
                    stampDepth = waterClass == WorldWaterClass.Lake
                        ? profile.MinLakeBedDepthBelowSea * 0.5f
                        : profile.MinRiverDepthMeters;
                }

                plan.DepthMeters[i] = Mathf.Min(stampDepth, maxGameplayDepth);
            }

            // THE SECOND OF TWO COUNTS. Paired with the one in HydrologySolver.RasterizeLakes so a lake that loses
            // its cells, or reaches here only to be refused, says so instead of silently carving nothing.
            // `interiorBedMask` is PUBLISHED BY THE CARVE, so skippedNotInteriorBed counts cells the carve never
            // flagged as dug bed - which is also what an inert carve looks like from this side.
            Debug.Log(
                $"[Hydrology] inland bathymetry: seen(lake={seenLake} river={seenRiver}) " +
                $"skippedAboveCeiling={skippedCeiling} skippedNotInteriorBed={skippedNotInteriorBed} " +
                $"lowered={dug} interiorBedMask={(interiorBedMask == null ? "null" : interiorBedMask.Length.ToString())}" +
                (seenLake > 0 && dug == 0
                    ? "  <-- LAKE CELLS SEEN BUT NOTHING LOWERED: the lake bed is never dug"
                    : string.Empty));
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
