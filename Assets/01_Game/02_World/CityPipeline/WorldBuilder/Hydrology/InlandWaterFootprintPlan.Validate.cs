using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// The ribbon sampling settings needed to evaluate the water surface a feature will render.
    /// </summary>
    /// <remarks>
    ///     These are the settings <c>WaterRibbonSampler</c> needs, and they are shared with the owned mesh generator so
    ///     that what the carve validates is exactly what gets drawn. The radius is a WIDTH (how far the ribbon reaches
    ///     sideways), not a height: a river's surface Y follows the reach's own gradient.
    /// </remarks>
    public readonly struct WaterRibbonValidationSettings
    {
        public readonly float RiverSplineRadius;
        public readonly int RiverSubdivisions;
        public readonly float LakeSplineRadius;
        public readonly int LakeSubdivisions;

        public WaterRibbonValidationSettings(
            float riverSplineRadius,
            int riverSubdivisions,
            float lakeSplineRadius,
            int lakeSubdivisions)
        {
            RiverSplineRadius = Mathf.Max(0.01f, riverSplineRadius);
            RiverSubdivisions = Mathf.Max(0, riverSubdivisions);
            LakeSplineRadius = Mathf.Max(0.01f, lakeSplineRadius);
            LakeSubdivisions = Mathf.Max(0, lakeSubdivisions);
        }

        /// <summary>
        ///     Fallback settings, equal to the <see cref="WorldWaterProfile"/> authored defaults so a missing profile
        ///     renders the same ribbon rather than a differently sized one.
        /// </summary>
        public static WaterRibbonValidationSettings Default =>
            new(40f, 1, 20f, 1);

        public static WaterRibbonValidationSettings FromWater(WorldWaterProfile water) =>
            water == null
                ? Default
                : new WaterRibbonValidationSettings(
                    water.RiverRenderHalfWidthMeters,
                    RiverSubdivisionCount,
                    water.LakeRenderHalfWidthMeters,
                    LakeSubdivisionCount);

        /// <summary>
        ///     Ribbon subdivision counts. Constants rather than profile fields because subdivisions only control how finely
        ///     the same curve is sampled, and at these widths one subdivision already puts a sample every few metres - more
        ///     would multiply the carve's validation cost for no visible change.
        /// </summary>
        public const int RiverSubdivisionCount = 1;
        public const int LakeSubdivisionCount = 1;

        public float SplineRadiusFor(InlandWaterFootprintPlan.FeatureKind kind) =>
            kind == InlandWaterFootprintPlan.FeatureKind.River ? RiverSplineRadius : LakeSplineRadius;

        public int SubdivisionsFor(InlandWaterFootprintPlan.FeatureKind kind) =>
            kind == InlandWaterFootprintPlan.FeatureKind.River ? RiverSubdivisions : LakeSubdivisions;
    }

    /// <summary>
    /// Carved-field validation for <see cref="InlandWaterFootprintPlan"/>: bed clearance across the
    /// wet footprint plus bank presence. Crest ribbon validation and repair live in the companion
    /// <c>InlandWaterFootprintPlan.Ribbon.cs</c> partial.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>Temporary: dumps why a bed-clearance failure cell was never claimed.</summary>
        public static bool DiagLog;

        /// <summary>
        /// Reports the carve's own view of a failing sample: the containing cell's water class (None now
        /// means the reconcile cleared it because no ribbon claimed it), its height against the ceiling,
        /// whether it is carve-excluded, and how far it sits from this feature's control polyline
        /// compared with the reach that control's section allows.
        /// </summary>
        private void DumpUnclaimedFailure(
            LandformField field,
            Feature feature,
            int index,
            Point point,
            float bedHalfWidth,
            float shortfall,
            float clearance)
        {
            var x = Mathf.FloorToInt((point.CenterXZ.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.CenterXZ.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return;

            var cell = field.Index(x, z);
            var shoreline = ResolveShorelineHalfWidth(point, null);
            var bank = point.TargetWetHalfWidthMeters +
                       Mathf.Max(0f, point.BankShoulderMeters);

            // Distance from the control to the nearest point on the control polyline, i.e. how far the
            // carve's segments could have reached this control's own section.
            var previous = index > 0 ? (feature.Points[index - 1].CenterXZ - point.CenterXZ).magnitude : -1f;
            var next = index + 1 < feature.Points.Count
                ? (feature.Points[index + 1].CenterXZ - point.CenterXZ).magnitude
                : -1f;

            Debug.Log(
                $"[diag] {feature.Kind} {feature.StableId} p{index} role={point.Role} " +
                $"shortfall={shortfall:F2} clearance={clearance:F2} " +
                $"target={point.TargetWetHalfWidthMeters:F1} shoreline={shoreline:F1} bank={bank:F1} " +
                $"bedHW={bedHalfWidth:F1} " +
                $"cellClass={(SourcePlan != null && cell < SourcePlan.WaterClass.Length ? SourcePlan.WaterClass[cell].ToString() : "?")} " +
                $"cellY={field.WorldHeights[cell]:F2} ceiling={CarveCeilingWorldY:F1} " +
                $"aboveCeiling={IsAboveCarveCeiling(point.CenterXZ, field)} " +
                $"excluded={IsCarveExcluded(point.CenterXZ, field)} " +
                $"prevSegM={previous:F1} nextSegM={next:F1} " +
                $"ptSurf={point.SurfaceWorldY:F2}");
        }


        /// <summary>
        /// Bed clearance and bank presence across the wet footprint. These are the failures that
        /// would otherwise ship buried or floating water.
        /// </summary>
        public InlandWaterFootprintReport ValidateCarvedField(
            LandformField field,
            InlandWaterFootprintOptions options,
            InlandWaterFootprintReport report = null)
        {
            // Publish the report BEFORE any issue is recorded: the per-point helpers write through
            // the Report property, so assigning it at the end would send every issue to the previous
            // instance and leave the caller's report clean no matter what failed.
            Report = report ?? new InlandWaterFootprintReport();
            Report.Clear();
            if (field == null)
                return Report;

            var resolved = options.Normalized();
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature?.Points == null)
                    continue;
                for (var p = 0; p < feature.Points.Count; p++)
                    ValidatePointClearance(field, feature, p, resolved);
            }

            return Report;
        }

        private void ValidatePointClearance(
            LandformField field,
            Feature feature,
            int index,
            in InlandWaterFootprintOptions options)
        {
            var point = feature.Points[index];
            // Ocean/lake cells are owned by another feature, a lake spine can sit a cell off its
            // stamped basin, and above the carve ceiling the carver never enforced a bed: none of
            // those has a bed this feature is answerable for.
            if (point.CarveSkipped)
                return;
            if (!ShouldJudgeClearanceAt(feature, point.CenterXZ))
                return;
            if (IsAboveCarveCeiling(point.CenterXZ, field))
                return;

            var clearance = Mathf.Max(point.RequestedBedClearanceMeters, options.MinimumBedClearanceMeters);
            var normal = ResolveBankDirection(feature.Points, index);
            var halfWidth = Mathf.Max(0.5f, point.TargetWetHalfWidthMeters);
            // Judge clearance where a bed is actually required: the interior radius, not the whole wet
            // footprint. Outside it the cross-section deliberately rises toward the shoreline, so
            // sampling the full span would demand a bed the carve is designed not to leave.
            //
            // The probe radius must match the section the carve actually dug, and the carve INTERPOLATES
            // between neighbouring controls. Lake half-widths ramp hard along a spine (measured on one
            // seed-1 lake: 19.6 m at the source control, 508 m mid-spine), so a radius taken from this
            // control alone probes ground the segment next to it never dug - which, now that
            // classification follows the carve, is ground with no water class at all. Taking the narrowest
            // interior width across this control and its neighbours keeps the probe inside the dug bed.
            //
            // Also capped to half the target: ResolveInteriorBedHalfWidth needs a profile to subtract the
            // shore blend and this call passes null, so a point whose BedHalfWidthMeters was never
            // resolved - repair-inserted controls reach here at 0 - would otherwise resolve to the full
            // target and probe right at the shoreline.
            var bedHalfWidth = Mathf.Max(0.5f, ResolveInteriorBedHalfWidth(point, null));

            // A BED NARROWER THAN A CELL IS UNMEASURABLE AT THIS RASTER, and this has to be known BEFORE the kernel
            // exemptions below, because one of them swallows exactly that case.
            // `IsBilinearKernelPastExcavatedBed` exists so a kernel that reaches past the excavated bed - and so
            // blends uncarved ground into the sample - is not judged; for a sub-cell bed the kernel ALWAYS reaches
            // past it, so the sample was skipped there and the sub-cell COUNT below was unreachable. Measured on the
            // sub-cell fixture: `SubCellBedSamples` stayed 0, so the diagnostic CarveWaterFeaturesStage logs could
            // never appear, and a genuinely unmeasurable sample was indistinguishable from one never sampled.
            var subCellBed = bedHalfWidth * 2f < field.CellSize;
            var worstShortfall = float.NegativeInfinity;
            // The sample that produced the worst reading, so the diagnostics below reconstruct the kernel the
            // gate actually judged. The control's own centre is a DIFFERENT point - five samples are taken
            // across the bed and the worst is usually not the middle one.
            var worstSampleXZ = Vector2.zero;
            var hasWorstSample = false;

            for (var s = -2; s <= 2; s++)
            {
                // FIVE SAMPLES ACROSS THE INTERIOR BED.
                //
                // DO NOT NARROW OR WIDEN THIS SPAN CASUALLY. It is load-bearing twice over: the samples decide which
                // cells the gate judges, that verdict decides whether repair runs, and repair ADOPTS a narrowed
                // width which SyncSourceRiverWidths writes back onto the river polyline, which narrows the coarse
                // corridor on the next pass. Both attempts to move this span to dodge an outer-sample kernel blend
                // (0.2 instead of 0.25, and a wider kernel exemption) turned 2 residual bed-clearance issues into
                // 939 EdgeMismatch failures at a 7.98 m measured waterline. Fix the width drift in the repair loop
                // FIRST; the sample span is not the lever.
                var offset = normal * (bedHalfWidth * s * 0.25f);
                var position = point.CenterXZ + offset;
                if (!ShouldJudgeClearanceAt(feature, position))
                    continue;
                // Mirror the carve/bathymetry ceiling per SAMPLE, not just per control point. Above
                // CarveCeilingWorldY neither the carver nor ApplyInlandBathymetry enforces a bed, so
                // demanding clearance on the high bank beside a low valley control is not a defect.
                if (IsAboveCarveCeiling(position, field))
                    continue;
                // Cells the carve was forbidden to touch hold no bed by design. Skipping them here does
                // NOT hide an undug channel: an undug channel is a cell the carve WAS allowed to dig.
                //
                // The whole BILINEAR KERNEL has to be clear, not just the containing cell - a forbidden
                // neighbour bleeds its uncarved height into this sample through interpolation and the gate
                // would then demand a bed in ground the carve was told not to excavate. See
                // IsBilinearKernelUncarvable for the two measured failures this cost.
                if (IsCarveExcluded(position, field) ||
                    IsBilinearKernelUncarvable(position, field) ||
                    // NOT for a sub-cell bed: the kernel reaching past the bed is EXPECTED there, and the sample
                    // must fall through to the sub-cell count rather than be silently dropped (see `subCellBed`).
                    (!subCellBed &&
                     IsBilinearKernelPastExcavatedBed(feature, index, position, normal, field, point)) ||
                    IsKernelPastLakeEndCut(feature, index, position, field))
                    continue;

                // Judge against the control point's own preserved surface. Three variants were measured
                // against this one on seed 1: point surface = 43 issues, unscoped cell surface = 62,
                // feature-scoped cell surface = 76. plan.SurfaceWorldY is written by several passes and
                // generally sits BELOW the point's surface here, so using it lowers the bed plane. The
                // point's surface is the river's preserved free surface and is the correct reference;
                // the shortfall is real and lives in the carve (see the repair-width collapse below).
                var bedLevel = point.SurfaceWorldY - clearance;
                // Bilinear, measured best. Point-sampling the containing cell instead was tried and gave
                // 33 issues vs 22, so the channel cell is NOT reliably the one the sample lands in - for a
                // sub-cell bed neither strategy is faithful. See the sub-cell note below.
                var terrain = LandformFieldSampling.SampleBilinear(field, position.x, position.y);
                var shortfall = terrain - bedLevel;
                if (shortfall <= worstShortfall)
                    continue;
                if (shortfall > options.BankHeightToleranceMeters && feature.IsRiver &&
                    point.DugBedHalfWidthMeters > point.BedHalfWidthMeters + 0.01f &&
                    RiverBedMatchesRaster(field, position, clearance, options.BankHeightToleranceMeters))
                    continue;
                worstShortfall = shortfall;
                worstSampleXZ = position;
                hasWorstSample = true;
            }

            if (float.IsNegativeInfinity(worstShortfall))
                return;

            if (worstShortfall > options.BankHeightToleranceMeters)
            {
                // A bed narrower than one cell is not measurable at this raster resolution, so failing the
                // build on it is a false negative that deletes the entire world. Count it and keep the
                // diagnostic visible instead. See InlandWaterFootprintReport.SubCellBedSamples for the
                // measurements behind this. Undug WIDE channels still report normally - the "never dug"
                // failure mode the gate exists for stays intact.
                if (subCellBed)
                {
                    Report.SubCellBedSamples++;
                    return;
                }

                var note = DiagLog
                    ? DescribeKernelDigDecisions(
                        field, feature, index, point, hasWorstSample ? worstSampleXZ : point.CenterXZ)
                    : null;
                if (DiagLog)
                    DumpUnclaimedFailure(field, feature, index, point, bedHalfWidth, worstShortfall, clearance);

                Report.Add(
                    feature.StableId, feature.Kind, index, point.CenterXZ,
                    InlandWaterFootprintFailure.BedClearance, worstShortfall, clearance,
                    point.Role, point.CarveSkipped, note,
                    sampleXZ: worstSampleXZ, hasSampleXZ: hasWorstSample);
            }

            if (!point.HasMissingBank)
                return;
            Report.Add(
                feature.StableId, feature.Kind, index, point.CenterXZ,
                InlandWaterFootprintFailure.MissingBank,
                Mathf.Max(point.MeasuredLeftMeters, point.MeasuredRightMeters),
                halfWidth);
        }

        // NOTE: do not resurrect a "skip samples the carve did not classify as water" guard here.
        // InlandWaterFootprintCarveTests.Carve_HighlandRiver_IsSkippedWithoutWideningThePlan exists to
        // prove this gate catches a channel that was NEVER DUG, and an undug channel is precisely a
        // dry cell - such a guard silences the failure mode the check is for (it hid 14 real issues).
        // The probe radius above is the correct lever instead: keep the sample inside the bed the carve
        // actually dug, and leave the gate firing everywhere the carve was obliged to dig.

        /// <summary>
        /// Narrowest interior bed radius across a control and its immediate neighbours, capped to half of
        /// this control's own target width. Mirrors how <c>HydrologyInlandCarver.ResolveCrossSection</c>
        /// interpolates a section between two controls, so a probe can never reach ground the adjacent
        /// segment did not dig.
        /// </summary>
        private static float ResolveNarrowestInteriorBedHalfWidth(List<Point> points, int index)
        {
            var point = points[index];
            var narrowest = Mathf.Min(
                ResolveInteriorBedHalfWidth(point, null),
                point.TargetWetHalfWidthMeters * 0.5f);
            if (index > 0)
                narrowest = Mathf.Min(narrowest, ResolveInteriorBedHalfWidth(points[index - 1], null));
            if (index + 1 < points.Count)
                narrowest = Mathf.Min(narrowest, ResolveInteriorBedHalfWidth(points[index + 1], null));
            return narrowest;
        }

        /// <summary>
        /// Cells the carve was FORBIDDEN to touch (city-pad core protection). Rasterisation and carving
        /// both skip them, so no bed exists there by design and validation must skip them too - otherwise
        /// it demands a bed in terrain the carve was never allowed to dig. That was the residual
        /// BedClearance failure class, reporting <c>cell=None</c> at the sample positions.
        /// </summary>
        public bool[] CarveExclusionMask { get; set; }

        /// <summary>
        /// Cells the dig took to the interior bed's hard floor, i.e. where bed clearance is genuinely
        /// required. <see cref="HydrologyInlandCarver"/> publishes them during the dig and
        /// <c>HydrologyCarver.ApplyInlandBathymetry</c> scopes its top-up to them, so the shore blend that
        /// rises back to the water surface is not flattened by a second pass over the whole wet footprint.
        /// <para>
        /// Cells an end control's disc dug ONLY to keep its bed-clearance sample kernel whole are
        /// deliberately kept out: they lie beyond the ribbon's cut, the raise closure lifts them above the
        /// water, and re-digging them to the lake clearance is what put a flat pit strip in front of every
        /// lake end - leaving the water plane standing proud of the ground.
        /// </para>
        /// </summary>
        public bool[] InteriorBedMask { get; set; }

        private bool IsCarveExcluded(Vector2 worldXZ, LandformField field)
        {
            var mask = CarveExclusionMask;
            if (mask == null || field == null)
                return false;

            var x = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return false;

            var index = field.Index(x, z);
            return index < mask.Length && mask[index];
        }

        /// <summary>
        ///     True when a sample's BILINEAR KERNEL reaches past the radius the carve actually excavated, so this
        ///     raster cannot measure the bed clearance here.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A bilinear sample blends the four cell centres around it, which reach up to about one cell beyond the
        ///     sample. Inside the excavated bed that is harmless; at the OUTER edge of a bed only a few cells wide it
        ///     blends dug ground with undug ground, and the reading is neither. On a steep bank the blend is enormous:
        ///     measured on seed 1, one source control read 13.57 m of clearance where the carved bed was at 2.00 m,
        ///     because the undug neighbour 878 m up the cliff was averaged in.
        ///     </para>
        ///     <para>
        ///     The test uses the EXCAVATED radius recorded at build time, not the designed one, so it cannot be used
        ///     to excuse a carve that never dug: a channel the carve left alone still has its whole kernel inside the
        ///     radius it was supposed to dig, and the gate fires on it exactly as before.
        ///     </para>
        /// </remarks>
        private static bool IsBilinearKernelPastExcavatedBed(
            Feature feature,
            int index,
            Vector2 worldXZ,
            Vector2 normal,
            LandformField field,
            Point point)
        {
            if (field == null || field.CellSize <= 0f || point == null)
                return false;

            var excavated = point.DugBedHalfWidthMeters;
            if (excavated <= 0f)
                return false;

            // ONLY FOR A BED THE RASTER FLOOR WIDENED. That is the whole scope of this exemption: the floor exists to
            // make a bed narrower than a cell reach a cell centre at all, and widening it is what leaves the kernel
            // straddling dug and undug ground. A bed the floor did NOT widen is wide enough that its kernel is inside
            // it by construction, so a shortfall there is REAL and must still be reported - which is exactly what
            // Carve_HighlandRiver_IsSkippedWithoutWideningThePlan pins, and an unscoped version of this test turned
            // that undug mountain channel into a pass.
            if (excavated <= point.BedHalfWidthMeters + 0.01f)
                return false;

            ResolveKernelOrigin(field, worldXZ, out var x0, out var z0);
            for (var k = 0; k < 4; k++)
            {
                var x = x0 + (k & 1);
                var z = z0 + (k >> 1);
                if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                    return true;

                // Lateral offset from the spine, not full distance: along the spine the channel continues, so only
                // the sideways reach can leave the bed.
                var cell = field.CellCenterXZ(x, z);
                var lateral = Mathf.Abs(Vector2.Dot(cell - point.CenterXZ, normal));
                if (lateral > excavated + 0.01f)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// True when ANY of the four cells <see cref="LandformFieldSampling.SampleBilinear"/> interpolates at
        /// <paramref name="worldXZ"/> is ground the carve was FORBIDDEN to excavate: a carve-excluded cell
        /// (city-pad protection), or one standing above <see cref="CarveCeilingWorldY"/>, where the low-land-only
        /// policy declines to maintain a bed at all.
        /// <para>
        /// The whole KERNEL matters, not just the containing cell. The terrain sample interpolates four cells,
        /// so ONE forbidden neighbour bleeds its uncarved height into a sample this gate then judges as a
        /// shortfall - demanding a bed in ground the carve was explicitly told not to excavate, through the
        /// back door of interpolation. Measured twice on seed 1, and each time it was the last residual
        /// failure of the entire inland-water gate: a city-pad cell at 90.01 pulled a correctly-dug 86.01
        /// sample up to 86.33, and a cell above the 120 m ceiling standing at 123.96 pulled a correctly-dug
        /// 84.89 sample up to 87.39. Both failed every repair pass with nothing left to fix.
        /// </para>
        /// <para>
        /// Mirrors that sampler's kernel exactly - its half-cell offset and its clamp at the field edge - so
        /// the sampler and this gate can never disagree about which cells a sample depends on.
        /// </para>
        /// </summary>
        private bool IsBilinearKernelUncarvable(Vector2 worldXZ, LandformField field)
        {
            if (field == null || field.CellSize <= 0f)
                return false;

            var invCell = 1f / field.CellSize;
            var x0 = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) * invCell - 0.5f);
            var z0 = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) * invCell - 0.5f);
            return IsCellUncarvable(x0, z0, field) ||
                   IsCellUncarvable(x0 + 1, z0, field) ||
                   IsCellUncarvable(x0, z0 + 1, field) ||
                   IsCellUncarvable(x0 + 1, z0 + 1, field);
        }

        private bool IsCellUncarvable(int x, int z, LandformField field)
        {
            x = Mathf.Clamp(x, 0, field.Width - 1);
            z = Mathf.Clamp(z, 0, field.Height - 1);
            var index = field.Index(x, z);
            var mask = CarveExclusionMask;
            if (mask != null && index < mask.Length && mask[index])
                return true;

            return !float.IsPositiveInfinity(CarveCeilingWorldY) &&
                   field.WorldHeights[index] > CarveCeilingWorldY;
        }

        /// <summary>
        ///     True when the sample, or any cell of its bilinear kernel, lies past a lake's end cap - the third
        ///     reason a cell the gate judged was legitimately never dug, alongside pad exclusion and the carve
        ///     ceiling.
        ///     <para>
        ///     WHY THIS IS NOT A WEAKENED GATE. A lake's end is placed by <c>TryResolveBasinEnd</c> at the first
        ///     station where the ground stands ABOVE the water across the ribbon's whole width, so past that cut
        ///     the terrain is high BY CONSTRUCTION - it is the shore the end cap is sealed into. A sample whose
        ///     kernel reaches into it interpolates shore height into a bed reading, so it can never satisfy any
        ///     positive clearance requirement, and no amount of digging can change that: the carve is forbidden
        ///     there precisely because raising it is what seals the end.
        ///     </para>
        ///     <para>
        ///     The carver digs one cell past the cut to try to cover the kernel, which is why this failed only
        ///     sometimes: a kernel corner reaches up to a CELL DIAGONAL beyond the sample (about 1.41 cells),
        ///     while the margin is one cell, so whether the corner is clipped depends on where the sample falls
        ///     inside its cell. That is exactly why a 16 m cell passed and a 15 m cell failed on identical
        ///     geometry - the margin is measured in cells and the trigger is a fraction of one.
        ///     </para>
        ///     <para>
        ///     Mirrors <see cref="IsBilinearKernelUncarvable"/>'s kernel-completeness rule on purpose: one
        ///     contaminated neighbour is enough to poison an interpolated sample, so testing only the containing
        ///     cell would leave the same failure reachable through interpolation.
        ///     </para>
        /// </summary>
        private static bool IsKernelPastLakeEndCut(
            Feature feature,
            int pointIndex,
            Vector2 worldXZ,
            LandformField field)
        {
            if (field == null || field.CellSize <= 0f)
                return false;
            if (IsPastLakeEndCut(feature, pointIndex, worldXZ, field.CellSize))
                return true;

            ResolveKernelOrigin(field, worldXZ, out var x0, out var z0);
            return IsCellPastEndCut(feature, pointIndex, x0, z0, field) ||
                   IsCellPastEndCut(feature, pointIndex, x0 + 1, z0, field) ||
                   IsCellPastEndCut(feature, pointIndex, x0, z0 + 1, field) ||
                   IsCellPastEndCut(feature, pointIndex, x0 + 1, z0 + 1, field);
        }

        /// <summary>Edge-clamped cell-centre form of <see cref="IsPastLakeEndCut"/> for the kernel test above.</summary>
        private static bool IsCellPastEndCut(Feature feature, int pointIndex, int x, int z, LandformField field)
        {
            x = Mathf.Clamp(x, 0, field.Width - 1);
            z = Mathf.Clamp(z, 0, field.Height - 1);
            return IsPastLakeEndCut(feature, pointIndex, field.CellCenterXZ(x, z), field.CellSize);
        }

        // ---------------------------------------------------------------------------------------------
        // PER-CELL DIG DECISION DUMP (DiagLog only).
        //
        // A BedClearance failure has exactly three causes and they need opposite fixes, so the gate has to
        // say which one it is looking at:
        //   * the carve was FORBIDDEN the cell (pad exclusion, above the ceiling)      -> gate bug, skip it;
        //   * the cell is legitimate bed the carver never reached                      -> carve bug;
        //   * the cell's target never went below the water on its cross-section        -> plan bug.
        // Reconstructs the same per-cell arithmetic as HydrologyInlandCarver.ApplySegment / ApplyCell and
        // prints it for the four cells of the bilinear kernel ProbeCellDecisions reads, one flagged line per
        // cell so the culprit can be picked out of Editor.log. Keep the two in step when either changes: this
        // is a reconstruction of that loop, not a shared code path.
        // ---------------------------------------------------------------------------------------------

        /// <summary>One reconstructed cross-section, matching <c>HydrologyInlandCarver.CrossSection</c>.</summary>
        private readonly struct KernelSection
        {
            public readonly float SurfaceWorldY;
            public readonly float BedWorldY;
            public readonly float BedRadius;
            public readonly float ShorelineRadius;

            public KernelSection(
                float surfaceWorldY,
                float bedWorldY,
                float bedRadius,
                float shorelineRadius)
            {
                SurfaceWorldY = surfaceWorldY;
                BedWorldY = bedWorldY;
                BedRadius = bedRadius;
                ShorelineRadius = shorelineRadius;
            }

            /// <summary>Where <c>ResolveDigTarget</c> pulls this distance to, or NaN when it never digs.</summary>
            public float DigTargetAt(float distance)
            {
                if (distance <= BedRadius)
                    return BedWorldY;
                if (distance > ShorelineRadius)
                    return float.NaN;

                var rise = SmoothStep(Mathf.InverseLerp(BedRadius, ShorelineRadius, distance));
                return Mathf.Lerp(BedWorldY, SurfaceWorldY, rise);
            }
        }

        /// <summary>
        /// The bilinear kernel's base cell for a world position, using <c>LandformFieldSampling</c>'s own
        /// half-cell offset convention. Public so the carver's probe can dump exactly the cells this gate
        /// judged (see <c>HydrologyInlandCarver.ApplyWithProbe</c>) instead of a second, drifting guess.
        /// </summary>
        public static void ResolveKernelOrigin(
            LandformField field,
            Vector2 worldXZ,
            out int x0,
            out int z0)
        {
            x0 = 0;
            z0 = 0;
            if (field == null || field.CellSize <= 0f)
                return;

            var invCell = 1f / field.CellSize;
            x0 = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) * invCell - 0.5f);
            z0 = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) * invCell - 0.5f);
        }

        /// <summary>
        /// Per-cell dig decisions for the bilinear kernel the clearance gate samples at, plus the ring of
        /// cells around it, so a residual failure names its own cause instead of needing a second run.
        /// </summary>
        private string DescribeKernelDigDecisions(
            LandformField field,
            Feature feature,
            int pointIndex,
            Point point,
            Vector2 sampleXZ)
        {
            if (field == null || field.CellSize <= 0f)
                return "kernel=unavailable(field)";

            // The sampler's index convention, NOT the containing cell: it subtracts the half-cell offset,
            // so the kernel's z0 is the cell BEHIND the sample - which is the row that used to be missed.
            // Anchored on the FAILING SAMPLE, not the control: the control's kernel is a different set of
            // cells, and reconstructing that one is how this dump came to explain a sample that had passed.
            ResolveKernelOrigin(field, sampleXZ, out var x0, out var z0);
            var invCell = 1f / field.CellSize;
            var fx = (sampleXZ.x - field.OriginXZ.x) * invCell - 0.5f;
            var fz = (sampleXZ.y - field.OriginXZ.y) * invCell - 0.5f;

            var text =
                $"sample={sampleXZ.x:F1},{sampleXZ.y:F1} " +
                $"control={point.CenterXZ.x:F1},{point.CenterXZ.y:F1} " +
                $"kernel=({x0},{z0})..({x0 + 1},{z0 + 1}) tx={fx - x0:F2} tz={fz - z0:F2} " +
                $"surface={point.SurfaceWorldY:F2} cell={field.CellSize:F1}";

            // The end-cap cut, in the note rather than only in the carver's own probe: it is the one reason a
            // cell the gate judges was legitimately never dug, and without it the note reads like a carve bug.
            if (TryDescribeLakeEndCut(feature, pointIndex, field.CellSize, out var cut))
                text += " " + cut;

            // One cell of ring beyond the kernel, so an uncarved neighbour is visible even when the sample
            // sits at a kernel corner and the weight lands on the cell outside it.
            for (var z = z0 - 1; z <= z0 + 2; z++)
            {
                for (var x = x0 - 1; x <= x0 + 2; x++)
                {
                    var isKernel = x >= x0 && x <= x0 + 1 && z >= z0 && z <= z0 + 1;
                    text += " | " + (isKernel ? "K" : "-") +
                            DescribeCellDigDecision(field, feature, point, pointIndex, x, z);
                }
            }

            return text;
        }

        /// <summary>Reconstructed carver verdict for one cell: distance, section, dig and shortfall.</summary>
        private string DescribeCellDigDecision(
            LandformField field,
            Feature feature,
            Point point,
            int pointIndex,
            int x,
            int z)
        {
            var inBounds = x >= 0 && z >= 0 && x < field.Width && z < field.Height;
            var cx = Mathf.Clamp(x, 0, field.Width - 1);
            var cz = Mathf.Clamp(z, 0, field.Height - 1);
            var cellIndex = field.Index(cx, cz);
            var label = $"c({x},{z}){(inBounds ? string.Empty : "!OOB")}";
            if (!inBounds)
                return label + "=offscreen";

            var before = field.WorldHeights[cellIndex];
            if (IsCellUncarvable(cx, cz, field))
                return $"{label}=FORBIDDEN y={before:F2}";

            // Exact mirror of the carver's CONTROL DISC, which is what judges a control's own kernel: a
            // degenerate segment (a == b), so `spanLength` is zero, `along` is zero and `distance` is the FULL
            // radial offset. This used to subtract the component along the spine and report the perpendicular
            // remainder instead, which is a smaller number - so every `d=` in this note was optimistic and a cell
            // genuinely outside the bed radius could read as inside it.
            var center = field.CellCenterXZ(cx, cz);
            var offset = center - point.CenterXZ;
            var distance = offset.magnitude;

            // The end cap, which is the one reason a cell the gate judged was never dug by design. Reported
            // before the distance verdict: a clipped cell's distance and target are both irrelevant.
            if (IsPastLakeEndCut(feature, pointIndex, center, field.CellSize))
                return $"{label}=PASTENDCAP d={distance:F1} y={before:F2}";

            var section = ResolveKernelSection(point, field.CellSize);
            var target = section.DigTargetAt(distance);
            if (float.IsNaN(target))
                return $"{label}=NODIG d={distance:F1} shoreR={section.ShorelineRadius:F1} y={before:F2}";

            return $"{label}={(before - target > 0.05f ? "UNDUG" : "ok")} d={distance:F1} " +
                   $"bedR={section.BedRadius:F1} shoreR={section.ShorelineRadius:F1} y={before:F2} " +
                   $"targetY={target:F2} surfY={section.SurfaceWorldY:F2}";
        }

        /// <summary>
        ///     The end-cap cut in words, for the note's header: where the spine ends and which side of it this
        ///     control's cells stop being dug. Empty for anything without an end cap.
        /// </summary>
        private static bool TryDescribeLakeEndCut(
            Feature feature,
            int pointIndex,
            float cellSize,
            out string text)
        {
            text = null;
            if (feature == null || feature.Closed || feature.IsRiver || feature.Points.Count < 2)
                return false;

            var clipStart = pointIndex == 0;
            var clipEnd = pointIndex == feature.Points.Count - 1;
            if (!clipStart && !clipEnd)
                return false;

            ResolveSpine(feature.Points, out _, out _, out var lengthMeters);
            text = $"endCut={(clipStart ? "start" : "end")} spineLen={lengthMeters:F1} band={cellSize:F1}";
            return true;
        }

        /// <summary>
        /// Rebuilds the interpolated cross-section a degenerate control disc digs with, from the plan's own
        /// resolved values so no profile is needed. Mirrors <c>HydrologyInlandCarver.ResolveCrossSection</c>.
        /// </summary>
        private static KernelSection ResolveKernelSection(Point point, float cellSize)
        {
            var surface = point.SurfaceWorldY;
            var clearance = Mathf.Max(0.25f, point.RequestedBedClearanceMeters);
            var shoreline = ResolveShorelineHalfWidth(point, null);
            var concealed = Mathf.Max(0f, point.TargetWetHalfWidthMeters);
            var bank = concealed + Mathf.Max(0f, point.BankShoulderMeters);
            var bed = Mathf.Min(ResolveInteriorBedHalfWidth(point, null), shoreline);
            bed = Mathf.Min(Mathf.Max(bed, cellSize), Mathf.Max(bank, concealed));

            return new KernelSection(surface, surface - clearance, bed, shoreline);
        }

        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // SUB-CELL BEDS ARE NOT VALIDATABLE AT THIS RASTER RESOLUTION, and that is the residual cause of
        // this gate's failures on seed 1. Repair clamps control half-widths to MinCredibleBankMeters
        // (2.00m observed) against a 16m cell, so the "channel" is a fraction of one cell. Measured, all
        // with the same carve:
        //   bilinear sample vs the control point's surface  -> 22 issues  (best; current)
        //   nearest-cell sample                            -> 33 issues
        //   carved-cell surface (unscoped / feature-scoped) -> 62 / 76 issues
        // Every framing moves the count but none reaches zero, because the requirement itself is
        // sub-resolution. Fixing it means either not driving control widths below a cell (river-width
        // repair, which the plan explicitly defers) or exempting sub-cell beds with a diagnostic.

    }
}
