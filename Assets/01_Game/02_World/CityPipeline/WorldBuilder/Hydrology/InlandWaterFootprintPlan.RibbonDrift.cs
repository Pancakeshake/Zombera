using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Carved-waterline width-drift repair for <see cref="InlandWaterFootprintPlan"/>: inserts
    /// controls where the carved bed drifted away from the rendered Crest ribbon and adopts the
    /// measured bed width on the owning control. The uphill-overshoot fixpoint lives in the companion
    /// <c>InlandWaterFootprintPlan.RibbonRepair.cs</c>.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// Inserts controls where the carved waterline drifted from the rendered ribbon. Runs before
        /// the uphill fixpoint so the width repair still sees the soft dig depth the prior validate
        /// measured.
        /// </summary>
        private int RepairDriftedWidths(
            LandformField field,
            WaterRibbonValidationSettings crest,
            in InlandWaterFootprintOptions options)
        {
            var inserted = 0;
            var sampler = new WaterRibbonSampler();
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature?.Points == null || feature.Points.Count < 2)
                    continue;

                // RIVERS ONLY. This repair exists to make the ribbon follow the carved waterline, and for a
                // lake it fights both remaining ingredients of the lake recipe at once:
                //   * it SHRINKS the owning control to the measured bed (AdoptControlHalfWidth below), which is
                //     what broke the uniform half-width - measured 64.4 m against 616.0 m on seed 1;
                //   * it INSERTS a control at the drifted position, which re-creates the off-axis zig-zag the
                //     straight spine was adopted to remove. Measured: those inserts landed up to 63 m off-axis,
                //     in bed the straight carve never dug, and their bed-clearance shortfall DIVERGED across the
                //     repair passes (1.44 -> 2.97 -> 3.49 -> 3.67 m) until the stage failed closed.
                // Nothing is lost by leaving a lake alone: the insert is only queued when the measured channel
                // is NARROWER than the rendered ribbon, and only that direction is a failure. A lake whose
                // ribbon is wider than its carved bed is the buried edge the design is aiming for.
                if (!feature.IsRiver)
                    continue;

                if (!TrySampleRenderedRibbon(feature, crest, sampler, buildEdges: false))
                    continue;

                inserted += InsertDriftedControls(field, feature, sampler, options);
            }

            return inserted;
        }

        private int InsertDriftedControls(
            LandformField field,
            Feature feature,
            WaterRibbonSampler sampler,
            in InlandWaterFootprintOptions options)
        {
            var inserts = new List<RibbonInsert>();
            CollectDriftedControls(field, feature, sampler, options, inserts);
            return ApplyRepairInserts(feature, inserts, MaxRibbonRepairInserts);
        }

        private void CollectDriftedControls(
            LandformField field,
            Feature feature,
            WaterRibbonSampler sampler,
            in InlandWaterFootprintOptions options,
            List<RibbonInsert> inserts)
        {
            for (var i = 0; i < sampler.Count; i++)
            {
                var center = sampler.Center(i);
                var origin = new Vector2(center.x, center.z);
                // Inserting controls for undug runoff or an ocean/lake-owned cell would chase an
                // edge that was never carved.
                if (IsRibbonSampleSkipped(feature, sampler, i, origin, field))
                    continue;

                var normal = ResolveRibbonNormal(sampler, i);
                var clearance = ResolveRibbonClearance(feature, sampler, i, options);
                var surfaceY = center.y;
                var crossingTarget = surfaceY;
                var halfWidth = sampler.HalfWidthMeters(i);
                var reach = Mathf.Max(halfWidth * 2f, halfWidth + options.MaximumBankExtensionMeters);
                var step = Mathf.Max(0.25f, reach / EdgeValidationSamplesPerSide);

                var left = FindBankCrossing(field, origin, normal, 1f, reach, step, crossingTarget);
                var right = FindBankCrossing(field, origin, normal, -1f, reach, step, crossingTarget);
                if (!IsOwnedRibbonCrossing(origin, normal, 1f, left))
                    left = (false, 0f);
                if (!IsOwnedRibbonCrossing(origin, normal, -1f, right))
                    right = (false, 0f);

                var centerHeight = LandformFieldSampling.SampleBilinear(field, origin.x, origin.y);
                var softLeft = (found: false, distance: 0f);
                var softRight = (found: false, distance: 0f);
                TryResolveSoftBanks(
                    field, origin, normal, centerHeight, surfaceY, reach, step, options,
                    ref softLeft, ref softRight);
                DiscardIncredibleBanks(ref softLeft, ref softRight);
                if (softLeft.found && !IsOwnedRibbonCrossing(origin, normal, 1f, softLeft))
                    softLeft = (false, 0f);
                if (softRight.found && !IsOwnedRibbonCrossing(origin, normal, -1f, softRight))
                    softRight = (false, 0f);
                if (InteriorBedMask == null)
                    PreferNearerSoftBanks(softLeft, softRight, ref left, ref right, options.LateralToleranceMeters);
                if (!left.found)
                    left = softLeft;
                if (!right.found)
                    right = softRight;

                if (!left.found && !right.found)
                    continue;
                if (!left.found)
                    left = (true, right.distance);
                if (!right.found)
                    right = (true, left.distance);

                var measuredHalf = (left.distance + right.distance) * 0.5f;
                if (measuredHalf < MinCredibleBankMeters)
                    continue;

                // An intentionally concealed edge does not call for new controls. Inserting one also
                // changes the bed datum after excavation, even when the width floor prevents any repair.
                if (InteriorBedMask != null &&
                    measuredHalf + options.LateralToleranceMeters >= ResolveRibbonOpening(feature, sampler, i))
                    continue;

                var bedLevel = surfaceY - clearance;
                var waterlineOffset = ResolveRibbonWaterlineOffset(
                    field, feature, sampler, i, origin, normal, bedLevel, options);
                var predictedHalf = halfWidth + waterlineOffset;
                if (Mathf.Abs(measuredHalf - predictedHalf) <= options.LateralToleranceMeters)
                    continue;

                // Adopt the carved bed half-width on the owning control so the next carve digs the
                // same span Crest will render — inserts alone cannot shrink SourceIndex widths.
                var bedHalf = Mathf.Max(MinCredibleBankMeters, measuredHalf - waterlineOffset);
                if (bedHalf >= halfWidth - options.LateralToleranceMeters)
                    continue;
                var control = ResolveControlIndex(i, sampler);
                var adopted = ResolveAdoptableHalfWidth(feature, control, bedHalf, field.CellSize);
                AdoptControlHalfWidth(feature, control, adopted, options);

                inserts.Add(new RibbonInsert(
                    control + 1,
                    origin + normal * ((left.distance - right.distance) * 0.5f),
                    adopted,
                    surfaceY));
            }
        }

        /// <summary>
        ///     The half-width actually adopted, never below the RIM FLOOR.
        ///     <para>
        ///     <c>HydrologyInlandCarver.ResolveRaiseTarget</c> returns 0 for every distance at or inside
        ///     <c>raiseStart = max(BedRadius, ShorelineRadius)</c>, and the carver's BedRadius is floored at ONE
        ///     CELL so a sub-cell channel still reaches a cell centre. Adopting the measured bed verbatim can
        ///     therefore put the rendered extent at or below the bed, which suppresses the bank raise across the
        ///     whole cross-section: the control keeps its dug bed and gets NO rim, so the water stands proud and
        ///     spills. Measured on seed 1 with 279 perimeter failures: 210 were this, with a rendered half-width
        ///     of 1.04 m against a 4.74 m bed.
        ///     </para>
        ///     <para>
        ///     The floor clears BOTH quantities the guard compares - the plan's interior bed radius and the
        ///     carver's one-cell rasterisation floor - plus a rim's worth so the raise has somewhere to peak.
        ///     </para>
        /// </summary>
        private static float ResolveAdoptableHalfWidth(
            Feature feature, int controlIndex, float bedHalfWidth, float cellSize)
        {
            if (feature?.Points == null || controlIndex < 0 || controlIndex >= feature.Points.Count)
                return bedHalfWidth;

            var point = feature.Points[controlIndex];
            var rim = Mathf.Max(MinCredibleBankMeters, point.ConcealedEdgeMeters);
            // Floor at the AUTHORED width as well as clearing the bed: the ribbon renders the authored width
            // whatever this repair measures, so adopting a narrower one leaves the water over undug ground.
            var floor = Mathf.Max(
                Mathf.Max(bedHalfWidth, Mathf.Max(0f, point.BedHalfWidthMeters), cellSize) + rim,
                point.AuthoredWetHalfWidthMeters);
            return Mathf.Max(bedHalfWidth, floor);
        }

        private static void AdoptControlHalfWidth(
            Feature feature,
            int controlIndex,
            float halfWidth,
            in InlandWaterFootprintOptions options)
        {
            if (feature?.Points == null || feature.Points.Count == 0)
                return;
            if (halfWidth < MinCredibleBankMeters)
                return;
            if (controlIndex < 0 || controlIndex >= feature.Points.Count)
                return;

            // Same profile floor as the carve-side fit. Ribbon drift is the second repair path that can shrink
            // a control, so leaving it unfloored would let this path collapse an ordinary control to a hairline
            // even after the fit was fixed - the two must agree on the minimum ordinary width.
            var floor = options.MinimumWetHalfWidthMeters;
            if (floor > 0f && !IsConstrainedEndpoint(feature.Points[controlIndex]))
                halfWidth = Mathf.Max(halfWidth, Mathf.Max(MinCredibleBankMeters, floor));

            CapNeighbourhoodHalfWidth(feature, controlIndex, halfWidth, options);
            feature.Points[controlIndex].TargetWetHalfWidthMeters = halfWidth;
        }
    }
}
