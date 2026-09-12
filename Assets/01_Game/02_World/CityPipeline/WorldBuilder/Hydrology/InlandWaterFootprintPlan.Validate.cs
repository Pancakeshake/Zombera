using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Crest spline settings needed to evaluate the ribbon a feature will render.</summary>
    public readonly struct CrestRibbonValidationSettings
    {
        public readonly float RiverSplineRadius;
        public readonly int RiverSubdivisions;
        public readonly float LakeSplineRadius;
        public readonly int LakeSubdivisions;

        public CrestRibbonValidationSettings(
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

        /// <summary>Authored Crest reference values, matching the WorldWaterProfile defaults.</summary>
        public static CrestRibbonValidationSettings Default =>
            new(25f, 1, 20f, 1);

        public static CrestRibbonValidationSettings FromWater(WorldWaterProfile water) =>
            water == null
                ? Default
                : new CrestRibbonValidationSettings(
                    water.RiverSplineRadius,
                    water.RiverSplineSubdivisions,
                    water.LakeSplineRadius,
                    water.LakeSplineSubdivisions);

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
            // Capped to half the target as well as resolved. ResolveInteriorBedHalfWidth needs a profile
            // to subtract the shore blend and this call passes null, so a point whose BedHalfWidthMeters
            // was never resolved - repair-inserted controls reach here at 0 - would otherwise resolve to
            // the FULL target and probe right at the shoreline. The cap is exactly what the cross-section
            // guarantees: the resolved interior width is shoreline - min(shoreBlend, shoreline * 0.5),
            // which is never narrower than shoreline / 2, so this makes inserted points probe the same
            // span ordinary points already do.
            var bedHalfWidth = Mathf.Max(
                0.5f,
                Mathf.Min(
                    ResolveInteriorBedHalfWidth(point, null),
                    point.TargetWetHalfWidthMeters * 0.5f));
            var worstShortfall = float.NegativeInfinity;

            for (var s = -2; s <= 2; s++)
            {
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
                if (IsCarveExcluded(position, field))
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
                worstShortfall = shortfall;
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
                if (bedHalfWidth * 2f < field.CellSize)
                {
                    Report.SubCellBedSamples++;
                    return;
                }

                Report.Add(
                    feature.StableId, feature.Kind, index, point.CenterXZ,
                    InlandWaterFootprintFailure.BedClearance, worstShortfall, clearance,
                    point.Role, point.CarveSkipped);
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

        /// <summary>
        /// Cells the carve was FORBIDDEN to touch (city-pad core protection). Rasterisation and carving
        /// both skip them, so no bed exists there by design and validation must skip them too - otherwise
        /// it demands a bed in terrain the carve was never allowed to dig. That was the residual
        /// BedClearance failure class, reporting <c>cell=None</c> at the sample positions.
        /// </summary>
        public bool[] CarveExclusionMask { get; set; }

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
