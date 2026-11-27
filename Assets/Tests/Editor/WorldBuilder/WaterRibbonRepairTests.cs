#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>Ribbon-side repair contract: uphill overshoot flattening and drift insertion.</summary>
    public sealed class WaterRibbonRepairTests
    {
        [Test]
        public void RepairRenderedRibbon_FlattensUphillOvershootRun()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(16, 16, 16f, 0f);
            // THE REPAIR LOOP RUNS WITH THE DRAW-TIME CLAMP OFF: CarveWaterFeaturesStage brackets its passes
            // with ClampRiverDownhill = false, because repair works on the CONTROL curve the bed is cut from
            // and the clamp is a render / final-gate concern. With it on, this 0 -> 10 -> 0 river is already
            // drawn as a level pool, so there is no overshoot left for repair to flatten. Run the fixture in
            // the loop's own state (and restore it) so the defect the repair exists for is still exercised.
            var previousClamp = WaterRibbonSampler.ClampRiverDownhill;
            WaterRibbonSampler.ClampRiverDownhill = false;
            try
            {
                var river = WorldBuilderTestFixtures.CreateRiver(
                    61, new[] { new Vector2(0f, 0f), new Vector2(100f, 0f) }, 8f);
                var plan = WorldBuilderTestFixtures.CreateWaterPlan(4, 1, 16f, new[] { river });
                var footprint = plan.EnsureFootprintPlan(profile);
                Assert.IsTrue(footprint.TryGetFeature(river.StableId, out var feature));

                Assert.IsTrue(footprint.InsertPoint(river.StableId, 1, new Vector2(50f, 0f), 4f, 0f));
                Assert.AreEqual(3, feature.Points.Count);
                feature.Points[0].SurfaceWorldY = 0f;
                feature.Points[1].SurfaceWorldY = 10f;
                feature.Points[2].SurfaceWorldY = 0f;

                var options = new InlandWaterFootprintOptions(0f, 1000f, 8f, 8f, 0.25f, 0.9f, 0.5f, 32f, 2);
                var crest = WaterRibbonValidationSettings.Default;

                var before = footprint.ValidateRenderedRibbon(field, options, crest);
                var overshootBefore = before.CountOf(InlandWaterFootprintFailure.UphillOvershoot);
                Assert.Greater(overshootBefore, 0, before.Describe());

                var peakBefore = PeakSurface(feature);
                var repaired = footprint.RepairRenderedRibbon(field, options, crest);

                // RepairRenderedRibbon reports flattened height runs through FlattenedRuns; ExtendedBanks
                // belongs to the carve-side fit (FitToCarvedField) and is always 0 here.
                Assert.Greater(repaired.FlattenedRuns, 0, repaired.Describe());
                Assert.AreEqual(
                    0,
                    repaired.CountOf(InlandWaterFootprintFailure.UphillOvershoot),
                    "One repair call must leave no uphill overshoot behind. " + repaired.Describe());
                Assert.Less(PeakSurface(feature), peakBefore,
                    "The uphill run must be flattened down to its downstream height.");
            }
            finally
            {
                WaterRibbonSampler.ClampRiverDownhill = previousClamp;
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void RepairRenderedRibbon_LongSteppedRiver_ConvergesInOneCallWithoutRaisingWater()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            // Ground far below every water surface, so the width-drift pass stays inert and this
            // exercises the uphill-overshoot fixpoint on its own.
            var field = WorldBuilderTestFixtures.CreateFlatLandforms(96, 8, 16f, -600f);
            try
            {
                // Long, sparsely controlled river whose free surface steps down every few controls. A
                // step makes the cubic ribbon dip and climb back out by a few tenths of a metre — the
                // small overshoots that used to survive every bounded stage pass. The spacing bound
                // keeps the adaptive pass from collapsing the straight test river to two controls.
                const int controlCount = 40;
                const int controlsPerStep = 8;
                const float spacingMeters = 32f;
                const float stepMeters = 96f;
                var points = new Vector2[controlCount];
                for (var i = 0; i < controlCount; i++)
                    points[i] = new Vector2(32f + spacingMeters * i, 64f);

                var river = WorldBuilderTestFixtures.CreateRiver(82, points, 8f, 2f);
                var plan = WorldBuilderTestFixtures.CreateWaterPlan(96, 8, 16f, new[] { river });
                var options = new InlandWaterFootprintOptions(
                    minPointSpacingMeters: 0f,
                    maxPointSpacingMeters: spacingMeters,
                    lateralToleranceMeters: 8f,
                    widthToleranceMeters: 8f,
                    heightToleranceMeters: 0.25f,
                    bankHeightToleranceMeters: 0.25f,
                    minimumBedClearanceMeters: 0.5f,
                    maximumBankExtensionMeters: 32f,
                    repairPassLimit: 2);
                var crest = WaterRibbonValidationSettings.Default;
                var footprint = plan.EnsureFootprintPlan(profile, options);
                Assert.IsTrue(footprint.TryGetFeature(river.StableId, out var feature));
                Assert.Greater(feature.Points.Count, 40, "The stepped river must keep many controls.");

                for (var i = 0; i < feature.Points.Count; i++)
                {
                    feature.Points[i].SurfaceWorldY = -5f - stepMeters * (i / controlsPerStep);
                    feature.Points[i].BankShoulderMeters = 0f;
                }

                var controlsBefore = new List<InlandWaterFootprintPlan.Point>(feature.Points);
                var heightsBefore = new float[controlsBefore.Count];
                for (var i = 0; i < controlsBefore.Count; i++)
                    heightsBefore[i] = controlsBefore[i].SurfaceWorldY;

                var before = footprint.ValidateRenderedRibbon(field, options, crest);
                Assert.Greater(
                    before.CountOf(InlandWaterFootprintFailure.UphillOvershoot), 0,
                    Breakdown(before) +
                    " [subdivisions=" + crest.SubdivisionsFor(feature.Kind) +
                    " sampleSpacingMeters=" +
                    WaterRibbonSampler.ResolveSpacingMeters(crest.SubdivisionsFor(feature.Kind)).ToString("F3") +
                    " stepMeters=" + stepMeters.ToString("F1") +
                    " firstSurface=" + feature.Points[0].SurfaceWorldY.ToString("F2") +
                    " lastSurface=" + feature.Points[feature.Points.Count - 1].SurfaceWorldY.ToString("F2") +
                    " fieldY=" + LandformFieldSampling.SampleBilinear(field, 640f, 64f).ToString("F2") + "]");
                for (var i = 0; i < before.Issues.Count; i++)
                {
                    var issue = before.Issues[i];
                    if (issue.Failure != InlandWaterFootprintFailure.UphillOvershoot)
                        continue;
                    Assert.Greater(
                        issue.MeasuredMeters,
                        InlandWaterFootprintPlan.RibbonUphillToleranceMeters,
                        issue.Describe());
                    Assert.Less(
                        issue.MeasuredMeters, 1.5f,
                        "The regression must reproduce SMALL overshoots. " + issue.Describe());
                }

                var repaired = footprint.RepairRenderedRibbon(field, options, crest, before);

                // Only when the first call did NOT converge, so a converging first call leaves the later
                // insertion-bound assertions measuring exactly one call. The answer distinguishes a fixpoint that
                // ran out of its `repairPassLimit` budget (a second call clears it) from one that stopped making
                // progress (it does not), and those need opposite fixes.
                var residual = repaired.CountOf(InlandWaterFootprintFailure.UphillOvershoot);
                var afterASecondCall = residual == 0
                    ? 0
                    : footprint.RepairRenderedRibbon(field, options, crest)
                        .CountOf(InlandWaterFootprintFailure.UphillOvershoot);

                Assert.AreEqual(
                    0,
                    residual,
                    "One repair call must converge. " + repaired.Describe() +
                    " [afterASecondCall=" + afterASecondCall + "]");
                for (var i = 0; i < controlsBefore.Count; i++)
                {
                    Assert.LessOrEqual(
                        controlsBefore[i].SurfaceWorldY,
                        heightsBefore[i] + 0.0001f,
                        $"Repair must never raise the water surface (control {i}).");
                }

                Assert.LessOrEqual(
                    repaired.InsertedPoints, 256, "Repair must stay inside its insert bound.");
                Assert.LessOrEqual(
                    feature.Points.Count - controlsBefore.Count,
                    256,
                    "Repair must stay inside its control-insertion bound.");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void RepairRenderedRibbon_InsertsControlsWhereCarvedWaterlineIsWider()
        {
            var profile = WorldBuilderTestFixtures.CreateInlandWaterHydrologyProfile();
            var field = CreateTrenchField(centreZ: 128f, trenchHalfWidth: 40f, bedY: -5f, landY: 20f);
            try
            {
                var river = WorldBuilderTestFixtures.CreateRiver(
                    63, new[] { new Vector2(30f, 128f), new Vector2(130f, 128f) }, 32f);
                var plan = WorldBuilderTestFixtures.CreateWaterPlan(16, 16, 16f, new[] { river });
                var footprint = plan.EnsureFootprintPlan(profile);
                Assert.IsTrue(footprint.TryGetFeature(river.StableId, out var feature));
                var controlsBefore = feature.Points.Count;
                Assert.AreEqual(2, controlsBefore);

                var options = InlandWaterFootprintOptions.Default;
                var crest = WaterRibbonValidationSettings.Default;

                // THE FIXTURE *IS* THE CONDITION; a validation failure is not the precondition.
                //
                // This test's subject is that ribbon repair INSERTS CONTROLS where the carved waterline is wider than
                // the rendered ribbon, and the field above builds exactly that: a bed 40 m either side of the spine
                // against a 16 m ribbon half-width (a 32 m river). It used to first assert that validation reported
                // MissingBank or EdgeMismatch for it. That is the part that changed, and it changed deliberately:
                // only a channel NARROWER than the ribbon is a failure now, because every repair path in the loop is
                // shrink-only (CapFeatureHalfWidth / AdoptControlHalfWidth / InsertDriftedControls) and the carve only
                // ever digs deeper - so a WIDER channel cannot be refilled by any bounded pass, and raising
                // EdgeMismatch for it failed the stage on a condition the loop could never have changed.
                const float trenchHalfWidth = 40f;
                const float ribbonHalfWidth = 16f;
                Assert.Greater(trenchHalfWidth, ribbonHalfWidth,
                    "the fixture must build a carved channel WIDER than the ribbon, or it proves nothing");

                var repaired = footprint.RepairRenderedRibbon(field, options, crest);
                Assert.Greater(repaired.InsertedPoints + repaired.ExtendedBanks, 0, Breakdown(repaired));
                Assert.Greater(feature.Points.Count, controlsBefore,
                    "Drift repair must add control points to the feature.");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        private static float PeakSurface(InlandWaterFootprintPlan.Feature feature)
        {
            var peak = float.NegativeInfinity;
            for (var i = 0; i < feature.Points.Count; i++)
                peak = Mathf.Max(peak, feature.Points[i].SurfaceWorldY);
            return peak;
        }

        /// <summary>
        ///     Every failure kind's count, not just the total.
        /// </summary>
        /// <remarks>
        ///     <c>Describe()</c> reports "no footprint issues" for an EMPTY report, which is exactly the state these
        ///     tests guard against - so a bare <c>Describe()</c> in the message says only that something is missing
        ///     and nothing about which judgment stopped firing. The per-kind breakdown is what separates "the
        ///     validator ran and disagreed about the kind" from "the validator produced nothing at all".
        /// </remarks>
        private static string Breakdown(InlandWaterFootprintReport report)
        {
            var text = new System.Text.StringBuilder(report.Describe());
            text.Append(" [issues=").Append(report.Issues.Count);
            foreach (InlandWaterFootprintFailure kind in
                     System.Enum.GetValues(typeof(InlandWaterFootprintFailure)))
                text.Append(' ').Append(kind).Append('=').Append(report.CountOf(kind));
            text.Append(']');
            return text.ToString();
        }

        private static LandformField CreateTrenchField(
            float centreZ,
            float trenchHalfWidth,
            float bedY,
            float landY)
        {
            var field = new LandformField(16, 16, 16f, Vector2.zero);
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var cellZ = field.CellCenterXZ(x, z).y;
                    field.WorldHeights[field.Index(x, z)] =
                        Mathf.Abs(cellZ - centreZ) <= trenchHalfWidth ? bedY : landY;
                }
            }

            return field;
        }
    }
}
#endif
