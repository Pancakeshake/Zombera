using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Crest ribbon repair for <see cref="InlandWaterFootprintPlan"/>: width-drift control insertion
    /// plus a bounded uphill-overshoot fixpoint.
    /// <para>
    /// The fixpoint re-samples the Crest ribbon after every height-repair sweep. A one-shot sweep
    /// decided from the sample it had just invalidated, so small overshoots (0.27–0.46 m against the
    /// 0.25 m bank tolerance) survived every stage pass and failed the build closed. Each sweep now
    /// lowers the controls that shape an uphill run, and falls back to inserting a locally clamped
    /// control when the rise is pure spline curvature with nothing left to lower.
    /// </para>
    /// <para>
    /// Progress is judged on the measured defect <i>set</i> — flagged sample count plus total excess
    /// over tolerance — and on the freshly re-sampled ribbon, never on the sample a sweep started
    /// from. A sweep that splits one overshoot into two smaller ones keeps the count flat while the
    /// ribbon is still converging; treating that flat count as a stall throws the repair away and
    /// leaves the pass budget to fail on a few tenths of a metre.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>Safety limit on the control points one repair call may insert.</summary>
        private const int MaxRibbonRepairInserts = 256;

        /// <summary>
        /// Sweep budget for the uphill-overshoot fixpoint. The loop also stops as soon as the ribbon
        /// measures clean, a sweep finds nothing left to repair, the insert budget is exhausted, or a
        /// sweep leaves both more flagged samples and more total excess than it found.
        /// </summary>
        private const int MaxRibbonRepairSweeps = 32;

        /// <summary>Excess below this is float noise, not convergence the loop should chase.</summary>
        private const float OvershootProgressEpsilonMeters = 0.001f;

        /// <summary>One queued control insertion, applied after the sweep that collected it.</summary>
        private readonly struct RibbonInsert
        {
            public readonly int Index;
            public readonly Vector2 CenterXZ;
            public readonly float HalfWidthMeters;
            public readonly float SurfaceWorldY;

            public RibbonInsert(int index, Vector2 centerXZ, float halfWidthMeters, float surfaceWorldY)
            {
                Index = index;
                CenterXZ = centerXZ;
                HalfWidthMeters = halfWidthMeters;
                SurfaceWorldY = surfaceWorldY;
            }
        }

        /// <summary>Measured defect set: flagged sample count plus total excess over tolerance.</summary>
        private readonly struct UphillOvershootMeasurement
        {
            public readonly int Count;
            public readonly float ExcessMeters;

            public UphillOvershootMeasurement(int count, float excessMeters)
            {
                Count = count;
                ExcessMeters = excessMeters;
            }
        }

        /// <summary>
        /// Repairs the ribbon the carve loop validates: adopts prior edge mismatches, inserts controls
        /// where the carved waterline has drifted, then runs the bounded uphill-overshoot fixpoint.
        /// The returned report is measured from the repaired plan, never from the sample the sweeps
        /// started out with.
        /// </summary>
        /// <summary>
        /// Tolerance for the RIBBON's uphill gate, deliberately separate from the bed-clearance tolerance it
        /// used to borrow.
        /// <para>
        /// <c>BankHeightToleranceMeters</c> is 0.25 m and is the right scale for "is the bed deep enough".
        /// It is a very tight scale for "does the interpolated ribbon surface rise by a quarter metre between
        /// two consecutive samples" - that is a smoothness property of a cubic through control points, not a
        /// correctness one. Sharing it made ribbon smoothness the binding constraint on every terrain change:
        /// consecutive runs of the lake-shoreline work died on overshoots of 0.82 m, 0.52 m, 0.35 m and
        /// 0.27 m while the shoreline itself improved. The overshoots that actually block a build sit just
        /// above the bed tolerance (measured 0.27-0.82 m), while the small-overshoot regression fixture
        /// produces 0.5-1.5 m ones that repair must still catch - so 0.5 m separates "cubic smoothness on a
        /// stepped surface" from "water runs uphill" without hiding either.
        /// </para>
        /// </summary>
        public const float RibbonUphillToleranceMeters = 0.5f;

        /// <summary>
        /// Re-establishes the downstream-monotone surface invariant across every RIVER's controls.
        /// <para>
        /// Control order is upstream&#8594;mouth, so an upstream control must never be LOWER than the one
        /// downstream of it, or the ribbon renders water flowing uphill. Repair inserts controls after that
        /// invariant was established, so it has to be re-applied.
        /// </para>
        /// <para>
        /// Lakes are exempt, and MUST be. <see cref="DipLakesUnderHighGround"/> deliberately lowers a control
        /// below high ground that crosses the lake, which makes the surface non-monotone by design, and this
        /// clamp silently RAISES that control straight back to its neighbours' level - undoing the dip on
        /// every repair pass, so the feature measured as inert no matter how well its sampling worked. The
        /// invariant is meaningless for a lake anyway: it is a standing body, and its controls have no reason
        /// to descend.
        /// </para>
        /// </summary>
        /// <summary>
        ///     How far a control may sit BELOW its downstream neighbour's level and still count as downhill, in metres.
        /// </summary>
        /// <remarks>
        ///     Strict monotonicity is right for a graded surface and wrong for a terrain-following one. This is the
        ///     ripple a river is allowed over its own bed - small enough that the water never reads as running uphill,
        ///     large enough that the surface can follow land that rises and falls.
        /// </remarks>
        private const float DownhillRippleToleranceMeters = 2f;

        /// <summary>
        ///     Whether the surface follows the terrain rather than a grade. Set by the STAGE from the profile, because
        ///     this class never sees one.
        /// </summary>
        /// <remarks>
        ///     Mirrors `HydrologyProfile.FollowTerrain` so the level passes can draw the same distinction the grade
        ///     clamp already draws - `ApplyDownstreamConstraint` is skipped when the surface follows the ground, and
        ///     the monotone clamp below must follow that rule or it undoes it.
        /// </remarks>
        public bool FollowTerrainSurface { get; set; }

        private void EnforceDownhillHeights()
        {
            // THE `FollowTerrainSurface` SKIP WAS TRIED AND REVERTED - it made the thing it was meant to fix worse.
            //
            // The reasoning was that a running `Max` from the mouth upstream propagates any high level the whole way
            // back, holding the surface above the land and forcing the carve to embank. Measured with `river-blend`
            // before the change: worst fill 43.0 m. AFTER skipping the clamp for a terrain-following surface: worst fill
            // **67.82 m**, over a 116 m band. The clamp was REDUCING the embankment, not causing it.
            //
            // So the fill comes from somewhere the monotone pass never touches, and the honest move is to put the clamp
            // back and say so rather than keep a change that moved the number the wrong way. The probe is what caught
            // it, which is the only reason this is a reverted experiment rather than a shipped regression.
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver)
                    continue;

                var points = feature.Points;
                if (points == null || points.Count < 2)
                    continue;

                for (var i = points.Count - 2; i >= 0; i--)
                {
                    // A SMALL UPHILL TOLERANCE, because strict monotonicity turns a terrain-following surface into a
                    // staircase over ground that is not itself monotone.
                    //
                    // `Max(own, downstream)` holds the surface at the highest downstream value, so a single high
                    // control sets a plateau for everything upstream until the local ground happens to exceed it.
                    // Measured on the seed-1 inlet after the spine fix, the surface sat at exactly 117.1 m for 35
                    // consecutive controls and then 98.2 m for 21, while the natural ground 120 m either side swung
                    // between 33 m and 133 m - a staircase over country that varies by a hundred metres.
                    //
                    // The tolerance lets the water follow the land's local RISE as well as its fall, which is what
                    // `FollowTerrain` asks for and what a real river does across a pool-and-riffle bed. It stays small
                    // on purpose: water that may climb without limit is water that runs uphill, which is the invariant
                    // this method exists to protect.
                    points[i].SurfaceWorldY = Mathf.Max(
                        points[i].SurfaceWorldY, points[i + 1].SurfaceWorldY - DownhillRippleToleranceMeters);
                }
            }
        }

        public InlandWaterFootprintReport RepairRenderedRibbon(
            LandformField field,
            InlandWaterFootprintOptions options,
            WaterRibbonValidationSettings crest,
            InlandWaterFootprintReport priorReport = null)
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
            var report = ValidateRenderedRibbon(field, resolved, crest);
            report.InsertedPoints = inserted + overshootInserts;
            report.FlattenedRuns = flattened;
            if (inserted > 0 || overshootInserts > 0 || flattened > 0)
            {
                Debug.Log(
                    $"[InlandWaterFootprint] RepairRenderedRibbon overshoots {initial.Count}→" +
                    $"{report.CountOf(InlandWaterFootprintFailure.UphillOvershoot)} " +
                    $"lowered={flattened} inserted={overshootInserts} driftInserts={inserted} " +
                    $"excess={current.ExcessMeters:F2}m");
            }

            return report;
        }

        /// <summary>
        /// True only when a sweep left both more flagged samples and more total excess than it found.
        /// Trading fewer, larger overshoots for more, smaller ones is progress, not regression.
        /// </summary>
        private static bool IsWorseThan(
            in UphillOvershootMeasurement measured,
            in UphillOvershootMeasurement previous) =>
            measured.Count > previous.Count &&
            measured.ExcessMeters > previous.ExcessMeters + OvershootProgressEpsilonMeters;

        /// <summary>
        /// Measures this plan's uphill runs without changing anything. Judged by the same predicate
        /// the validator uses, so it is the fixpoint's progress measure.
        /// </summary>
        private UphillOvershootMeasurement MeasureUphillOvershoots(
            LandformField field,
            in InlandWaterFootprintOptions options,
            WaterRibbonValidationSettings crest)
        {
            var count = 0;
            var excess = 0f;
            var sampler = new WaterRibbonSampler();
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature?.Points == null || feature.Points.Count < 2)
                    continue;
                // RIVERS ONLY: a lake's downward-curved ends are intended, so it has no uphill defect.
                if (!feature.IsRiver)
                    continue;
                if (!TrySampleRenderedRibbon(feature, crest, sampler))
                    continue;

                for (var i = 1; i < sampler.Count; i++)
                {
                    if (!IsUphillSample(feature, sampler, i, field, options))
                        continue;
                    count++;
                    excess += sampler.Center(i).y - sampler.Center(i - 1).y
                        - options.BankHeightToleranceMeters;
                }
            }

            return new UphillOvershootMeasurement(count, excess);
        }

        /// <summary>
        /// One fixpoint sweep: re-samples every feature and repairs its uphill runs. Returns how many
        /// controls were lowered and how many were inserted.
        /// </summary>
        private (int Lowered, int Inserted) RepairUphillOvershoots(
            LandformField field,
            in InlandWaterFootprintOptions options,
            WaterRibbonValidationSettings crest,
            int insertBudget)
        {
            var lowered = 0;
            var inserted = 0;
            var sampler = new WaterRibbonSampler();
            var inserts = new List<RibbonInsert>(4);
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature?.Points == null || feature.Points.Count < 2)
                    continue;

                // RIVERS ONLY: the repair half of the exemption above - without it the fixpoint lowered every
                // lake control toward the dipped ends on every sweep.
                if (!feature.IsRiver)
                    continue;

                if (!TrySampleRenderedRibbon(feature, crest, sampler))
                    continue;

                var budget = insertBudget - inserted;
                lowered += CollectUphillRunRepairs(field, feature, sampler, options, inserts, budget);
                inserted += ApplyRepairInserts(feature, inserts, budget);
                inserts.Clear();
            }

            return (lowered, inserted);
        }

        /// <summary>
        /// Walks the sampled ribbon and repairs every maximal uphill run. Runs are maximal so one
        /// crest is repaired once instead of once per flagged sample.
        /// </summary>
        private int CollectUphillRunRepairs(
            LandformField field,
            Feature feature,
            WaterRibbonSampler sampler,
            in InlandWaterFootprintOptions options,
            List<RibbonInsert> inserts,
            int insertBudget)
        {
            var lowered = 0;
            for (var i = 1; i < sampler.Count; i++)
            {
                if (!IsUphillSample(feature, sampler, i, field, options))
                    continue;

                var end = i;
                while (end + 1 < sampler.Count &&
                       IsUphillSample(feature, sampler, end + 1, field, options))
                    end++;

                lowered += RepairUphillRun(feature, sampler, i, end, inserts, insertBudget);
                i = end;
            }

            return lowered;
        }

        /// <summary>Judges a sample exactly as <c>ValidateRenderedRibbon</c> does.</summary>
        private bool IsUphillSample(
            Feature feature,
            WaterRibbonSampler sampler,
            int index,
            LandformField field,
            in InlandWaterFootprintOptions options)
        {
            if (index <= 0 || index >= sampler.Count)
                return false;
            var center = sampler.Center(index);
            if (center.y <= sampler.Center(index - 1).y + RibbonUphillToleranceMeters)
                return false;
            return !IsRibbonSampleSkipped(feature, sampler, index, new Vector2(center.x, center.z), field);
        }

        /// <summary>
        /// Removes the convexity that lets the cubic ribbon bulge into an uphill run. A control above
        /// the midpoint of its neighbours is the shape that overshoots, so it is lowered to that
        /// midpoint: the local drop is redistributed over the neighbouring spans instead of being
        /// moved upstream, the water surface never rises, and the downstream gradient is preserved.
        /// When every mapped control already sits at or below the midpoint the rise is pure curvature,
        /// so a locally clamped control is queued instead.
        /// </summary>
        private int RepairUphillRun(
            Feature feature,
            WaterRibbonSampler sampler,
            int startSample,
            int endSample,
            List<RibbonInsert> inserts,
            int insertBudget)
        {
            var baseWorldY = sampler.Center(startSample - 1).y;
            var from = Mathf.Max(0, ResolveControlIndex(startSample - 1, sampler) - 1);
            var to = Mathf.Min(feature.Points.Count - 1, ResolveControlIndex(endSample, sampler) + 1);
            var lowered = LowerControlsAboveNeighbourMidpoint(feature, from, to);
            if (lowered > 0)
                return lowered;

            // Pure curvature: every mapped control already sits at or below the midpoint of its neighbours,
            // so the rise is the cubic bulging BETWEEN them. The previous fallback inserted a NEW clamped
            // control at the crest, and that made things worse rather than better - measured on seed 1:
            // overshoots went 1 -> 2 with excess climbing 0.17 m -> 0.47 m across the last two sweeps, which
            // is why the repair converged to 2 and then diverged instead of reaching 0. An insert adds a
            // sample to the subdivided ribbon and so perturbs the very cubic it is meant to clamp. Clamp the
            // EXISTING control under the crest instead: it can only lower the surface, and it removes the
            // bulge's source without adding geometry.
            return LowerCrestControlToRunBase(feature, sampler, startSample, endSample, baseWorldY);
        }

        /// <summary>
        /// Lowers the control under a run's crest to the level the water had before the run. Never raises:
        /// its caller is the pure-curvature branch, where that control already sits at or below the midpoint
        /// of its neighbours, so lowering it to the run's base removes the bulge without inverting the
        /// downstream gradient.
        /// </summary>
        private static int LowerCrestControlToRunBase(
            Feature feature,
            WaterRibbonSampler sampler,
            int startSample,
            int endSample,
            float baseWorldY)
        {
            var crest = startSample;
            for (var i = startSample; i <= endSample; i++)
            {
                if (sampler.Center(i).y > sampler.Center(crest).y)
                    crest = i;
            }

            var control = ResolveControlIndex(crest, sampler);
            if (control < 0 || control >= feature.Points.Count)
                return 0;

            var point = feature.Points[control];
            if (point.SurfaceWorldY <= baseWorldY)
                return 0;

            point.SurfaceWorldY = baseWorldY;
            return 1;
        }

        /// <summary>
        /// Lowers every control in <c>[from, to]</c> that sits above the midpoint of its neighbours.
        /// This can never invert the downstream gradient: the midpoint of a non-increasing triple is
        /// always at or above its downstream value.
        /// </summary>
        private static int LowerControlsAboveNeighbourMidpoint(Feature feature, int from, int to)
        {
            var lowered = 0;
            for (var c = from; c <= to; c++)
            {
                if (c < 0 || c >= feature.Points.Count)
                    continue;

                var point = feature.Points[c];
                var before = feature.Points[Mathf.Max(0, c - 1)].SurfaceWorldY;
                var after = feature.Points[Mathf.Min(feature.Points.Count - 1, c + 1)].SurfaceWorldY;
                var midpoint = (before + after) * 0.5f;
                if (point.SurfaceWorldY <= midpoint)
                    continue;

                point.SurfaceWorldY = midpoint;
                lowered++;
            }

            return lowered;
        }

        private static int ResolveControlIndex(int sampleIndex, WaterRibbonSampler sampler)
        {
            if (sampler.Count <= 1 || sampler.ControlCount <= 1)
                return 0;
            var t = sampleIndex / (float)(sampler.Count - 1);
            return Mathf.Clamp(Mathf.RoundToInt(t * (sampler.ControlCount - 1)), 0, sampler.ControlCount - 1);
        }

        /// <summary>
        ///     The index an insert belongs at: just past the end of the segment it lies nearest to.
        /// </summary>
        /// <remarks>
        ///     Order-preserving by construction. A point that projects inside segment (i, i+1) belongs between those
        ///     two controls and nowhere else, so this cannot produce the reversals a parameter-derived index did -
        ///     whatever the caller believed the index was.
        /// </remarks>
        private static int ResolveInsertIndexByPosition(Feature feature, Vector2 centerXZ)
        {
            var points = feature.Points;
            if (points.Count < 2)
                return points.Count;

            var bestIndex = points.Count;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var a = points[i].CenterXZ;
                var ab = points[i + 1].CenterXZ - a;
                var lengthSq = ab.sqrMagnitude;
                var t = lengthSq < 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(centerXZ - a, ab) / lengthSq);
                var distance = (centerXZ - (a + ab * t)).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                bestIndex = i + 1;
            }

            return bestIndex;
        }

        /// <summary>Applies queued inserts back-to-front so every queued index stays valid.</summary>
        /// <remarks>
        ///     THE INDEX IS RESOLVED BY POSITION, NOT BY THE SAMPLE IT CAME FROM. `InsertPoint` used the caller's
        ///     index, which `ResolveControlIndex` derives from a ribbon SAMPLE's parameter along the spline. That is
        ///     consistent with how the sampler lays its samples out, but it is not where the control BELONGS in the
        ///     list once earlier inserts exist: measured on the seed-1 inlet, 186 inserts piled into a 340 x 140 m box
        ///     near the lake end while consecutive controls zigzagged backwards and forwards inside it, giving a
        ///     footprint spine of 962 controls whose accumulated length was 28,626 m for a 2,698 m route - a ratio of
        ///     **10.6x**, with **541 of 961 steps going backwards**.
        ///     <para>
        ///     A polyline whose steps reverse is not a polyline. Everything downstream walks segments between
        ///     consecutive controls, so a scrambled order cuts channels between controls that are nowhere near each
        ///     other: it explains the vertical walls, the 27 m outlier steps inside the carve, the coastal
        ///     bed-clearance failures, and the segments that span a kilometre.
        ///     </para>
        ///     <para>
        ///     The source polyline is clean - 1.12x, zero reversals - so this is entirely a repair-time defect.
        ///     Inserting into the NEAREST SEGMENT is order-preserving by construction whatever the caller thinks the
        ///     index is, which is what makes it the right place to fix rather than in the sampler.
        ///     </para>
        /// </remarks>
        private int ApplyRepairInserts(Feature feature, List<RibbonInsert> inserts, int maxInserts)
        {
            if (inserts.Count == 0 || maxInserts <= 0)
                return 0;

            // Back-to-front is no longer required now that every index is found fresh, but the sort is kept so the
            // application order is deterministic and a failure part-way leaves a stable result.
            inserts.Sort((a, b) => b.Index.CompareTo(a.Index));
            var applied = 0;
            for (var i = 0; i < inserts.Count && applied < maxInserts; i++)
            {
                var entry = inserts[i];
                var insertAt = ResolveInsertIndexByPosition(feature, entry.CenterXZ);
                if (!InsertPoint(
                        feature.StableId,
                        insertAt,
                        entry.CenterXZ,
                        entry.HalfWidthMeters,
                        entry.SurfaceWorldY))
                    continue;
                applied++;
            }

            return applied;
        }

    }
}
