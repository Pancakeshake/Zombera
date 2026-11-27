using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Final-validation mode for <see cref="InlandWaterFootprintPlan.RepairRenderedRibbon"/>.
    /// The repair loop re-carves and re-validates after every pass, so an intermediate pass does not
    /// consume its post-repair ribbon report. Only the final pass needs it; the 4-argument overload
    /// always validates.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        ///     Repairs the rendered ribbon. <paramref name="validateFinal"/> false skips the post-repair
        ///     ribbon scan on an intermediate pass; the returned report then carries the repair counts
        ///     only and must not be used as a validation verdict.
        /// </summary>
        public InlandWaterFootprintReport RepairRenderedRibbon(
            LandformField field,
            InlandWaterFootprintOptions options,
            WaterRibbonValidationSettings crest,
            InlandWaterFootprintReport priorReport,
            bool validateFinal) =>
            RepairRenderedRibbonCore(field, options, crest, priorReport, validateFinal);

        private InlandWaterFootprintReport RepairRenderedRibbonCore(
            LandformField field,
            InlandWaterFootprintOptions options,
            WaterRibbonValidationSettings crest,
            InlandWaterFootprintReport priorReport,
            bool validateFinal)
        {
            var resolved = options.Normalized();
            AdoptEdgeMismatchWidths(priorReport);

            // Width drift first: it must run while soft dig-depth still matches the prior validate.
            var inserted = RepairDriftedWidths(field, crest, resolved);

            var flattened = 0;
            var overshootInserts = 0;
            var initial = MeasureUphillOvershoots(field, resolved, crest);
            var current = initial;
            for (var sweep = 0; sweep < MaxRibbonRepairSweeps; sweep++)
            {
                if (current.Count == 0)
                    break;

                var budget = MaxRibbonRepairInserts - overshootInserts;
                if (budget <= 0)
                    break;

                var sweepResult = RepairUphillOvershoots(field, resolved, crest, budget);
                flattened += sweepResult.Lowered;
                overshootInserts += sweepResult.Inserted;
                if (sweepResult.Lowered == 0 && sweepResult.Inserted == 0)
                    break;

                // Re-sample after every sweep: the loop's progress measure is the freshly measured
                // defect set, never the sample the sweep was derived from.
                var measured = MeasureUphillOvershoots(field, resolved, crest);
                if (IsWorseThan(measured, current))
                    break;
                current = measured;
            }

            // Repair INSERTS controls - width drift first, then overshoot fixes - with heights taken from
            // the sampled spline, and that can leave an uphill step: a control sitting higher than the one
            // upstream of it. The invariant that guarantees water runs downhill (an upstream control is
            // never lower than the one downstream of it) is established once, when the river feature is
            // built, and nothing re-applied it after repair. Re-establish it here, before measuring. It is
            // O(n), cannot oscillate the way an iterative sweep can, and the next carve pass re-digs to the
            // corrected surfaces. Measured: the overshoot sweeps alone left 2 controls at 0.35 m and 0.82 m
            // against a 0.25 m tolerance, and MORE passes made one of them worse.
            EnforceDownhillHeights();
            // The caller's repair loop re-carves and re-validates on every pass, so an intermediate pass
            // does not consume this report: its own next ValidateCarvedField clears it. Only the LAST pass
            // needs the post-repair ribbon report, and skipping the others removes a full ribbon scan from
            // every intermediate pass without changing the returned final report or the gate.
            var report = validateFinal
                ? ValidateRenderedRibbon(field, resolved, crest)
                : new InlandWaterFootprintReport();
            report.InsertedPoints = inserted + overshootInserts;
            report.FlattenedRuns = flattened;
            if (inserted > 0 || overshootInserts > 0 || flattened > 0)
            {
                // A skipped pass has no post-repair issue count. Keep the prior count for the log rather
                // than mutating the caller's report, which the next pass clears and revalidates.
                var postRepairOvershoots = validateFinal
                    ? report.CountOf(InlandWaterFootprintFailure.UphillOvershoot)
                    : priorReport?.CountOf(InlandWaterFootprintFailure.UphillOvershoot) ?? 0;
                Debug.Log(
                    $"[InlandWaterFootprint] RepairRenderedRibbon overshoots {initial.Count}→" +
                    $"{postRepairOvershoots} " +
                    $"lowered={flattened} inserted={overshootInserts} driftInserts={inserted} " +
                    $"excess={current.ExcessMeters:F2}m");
            }

            return report;
        }
    }
}