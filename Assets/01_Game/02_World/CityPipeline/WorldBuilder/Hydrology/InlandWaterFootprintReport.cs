using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Concrete reasons a water footprint can fail validation.</summary>
    public enum InlandWaterFootprintFailure : byte
    {
        None = 0,

        /// <summary>
        /// No waterline crossing within reach because the channel was never dug (see bed clearance).
        /// Open floodplain (terrain never rises within reach on a dug bed) is not a failure.
        /// </summary>
        MissingBank = 1,

        /// <summary>
        /// The carved channel is narrower than the rendered ribbon, so the ribbon edge would hang
        /// over dry bank. Only this direction is reported: repair can only shrink the plan and the
        /// carve only digs, so a channel <i>wider</i> than the ribbon (a graded bank shoulder, or a
        /// leftover from an earlier wider pass) is not repairable and must not fail the build.
        /// </summary>
        EdgeMismatch = 2,

        /// <summary>Terrain inside the wet footprint is not deep enough below the surface.</summary>
        BedClearance = 3,

        /// <summary>Cubic spline interpolation rises above the upstream sample (water runs uphill).</summary>
        UphillOvershoot = 4,

        /// <summary>A control point could not be placed or retained for a valid feature.</summary>
        DegenerateGeometry = 5,

        /// <summary>
        /// An exposed rendered spline edge has terrain below the configured bank freeboard, so the
        /// Crest ribbon ends in open air instead of buried in land.
        /// </summary>
        BankFreeboard = 6,

        /// <summary>
        /// The waterline fit measured a wet half-width below the resolved profile minimum at an ORDINARY
        /// river control, so it kept the authored width instead of adopting the measurement. Reported
        /// rather than applied, because silently collapsing here is what made rivers render as hairlines
        /// inside an oversized trench. Constrained endpoints (source, mouth, confluence, lake boundary)
        /// are exempt and do not raise this.
        /// </summary>
        WidthBelowMinimum = 7
    }

    /// <summary>One feature-localised failure, carrying the id and world position for diagnostics.</summary>
    public readonly struct InlandWaterFootprintIssue
    {
        public readonly ulong StableId;
        public readonly InlandWaterFootprintPlan.FeatureKind Kind;
        public readonly int PointIndex;
        public readonly Vector2 WorldXZ;
        public readonly InlandWaterFootprintFailure Failure;
        public readonly float MeasuredMeters;
        public readonly float LimitMeters;

        /// <summary>
        /// Control-point role at the failure. Load-bearing for triage: an <c>Inserted</c> point was
        /// added by repair AFTER the last carve, so it can demand a bed nothing ever dug - a repair
        /// artefact rather than a carve defect, and the two need opposite fixes.
        /// </summary>
        public readonly InlandWaterFootprintPlan.PointRole Role;

        public readonly bool CarveSkipped;

        /// <summary>
        ///     The exact position inside the control's cross-section that produced the worst reading, when the
        ///     failure came from a SAMPLED position rather than from the control itself (BedClearance samples five
        ///     positions across the bed; the span faults are judged at the control).
        ///     <para>
        ///     Kept separate from <see cref="WorldXZ"/> because the two are NOT the same point, and treating them
        ///     as one made a real failure unreadable: the kernel dump and the carver's probe both reconstructed
        ///     their cells at the CONTROL, so the cells printed belonged to a sample that had not failed. That is
        ///     how a cell 40 m above the water came to sit in the dump next to a gate reading of 0.84 m. The dump
        ///     now follows the sample that actually failed.
        ///     </para>
        /// </summary>
        public readonly Vector2 SampleXZ;

        /// <summary>True when <see cref="SampleXZ"/> is meaningful; false when the control itself was judged.</summary>
        public readonly bool HasSampleXZ;

        /// <summary>
        ///     Optional triage detail for one sample, rendered by <see cref="Describe"/>. For
        ///     <see cref="InlandWaterFootprintFailure.BedClearance"/> it carries the numbers the gate and the
        ///     carver each used, because "the bed is 2.68 m too high" is not actionable on its own: the cause
        ///     is either a carve that never dug, a gate probing outside the dug bed, or an uncarvable kernel
        ///     cell — and those need opposite fixes.
        /// </summary>
        public readonly string Note;

        public InlandWaterFootprintIssue(
            ulong stableId,
            InlandWaterFootprintPlan.FeatureKind kind,
            int pointIndex,
            Vector2 worldXZ,
            InlandWaterFootprintFailure failure,
            float measuredMeters,
            float limitMeters,
            InlandWaterFootprintPlan.PointRole role = InlandWaterFootprintPlan.PointRole.None,
            bool carveSkipped = false,
            string note = null,
            Vector2 sampleXZ = default,
            bool hasSampleXZ = false)
        {
            StableId = stableId;
            Kind = kind;
            PointIndex = pointIndex;
            WorldXZ = worldXZ;
            Failure = failure;
            MeasuredMeters = measuredMeters;
            LimitMeters = limitMeters;
            Role = role;
            CarveSkipped = carveSkipped;
            Note = note;
            SampleXZ = sampleXZ;
            HasSampleXZ = hasSampleXZ;
        }

        public string Describe() =>
            $"{(Kind == InlandWaterFootprintPlan.FeatureKind.River ? "river" : "lake")} {StableId} " +
            $"point {PointIndex} {Failure} measured {MeasuredMeters:F2}m limit {LimitMeters:F2}m " +
            $"at ({WorldXZ.x:F1}, {WorldXZ.y:F1})" +
            $"{(HasSampleXZ ? $" sample=({SampleXZ.x:F1}, {SampleXZ.y:F1})" : string.Empty)}" +
            $"{(Role == InlandWaterFootprintPlan.PointRole.None ? string.Empty : $" role={Role}")}" +
            $"{(CarveSkipped ? " carveSkipped" : string.Empty)}" +
            $"{(string.IsNullOrEmpty(Note) ? string.Empty : " [" + Note + "]")}";
    }

    /// <summary>Accumulated fit/validation diagnostics for one footprint plan.</summary>
    public sealed class InlandWaterFootprintReport
    {
        private readonly List<InlandWaterFootprintIssue> _issues = new();

        public IReadOnlyList<InlandWaterFootprintIssue> Issues => _issues;

        public bool IsClean => _issues.Count == 0;

        /// <summary>Repair pass that produced this report (1-based).</summary>
        public int Pass { get; internal set; }

        /// <summary>Control points inserted while repairing this pass.</summary>
        public int InsertedPoints { get; internal set; }

        /// <summary>
        /// Bed samples NOT gated because the bed was narrower than one cell. Repair can clamp a control's
        /// half-width to MinCredibleBankMeters (2.00m observed) against a 16m cell, and a sub-cell bed
        /// cannot be validated faithfully at that raster resolution - every sampling strategy was measured
        /// (bilinear 22 issues, nearest-cell 33, carved-cell reference 62/76) and none reaches zero. Such
        /// samples are counted here and reported instead of failing the whole world.
        /// </summary>
        public int SubCellBedSamples { get; internal set; }

        /// <summary>Control points whose bank was extended to force a re-carve.</summary>
        public int ExtendedBanks { get; internal set; }

        /// <summary>Control heights flattened to remove an irreducible uphill interpolation run.</summary>
        public int FlattenedRuns { get; internal set; }

        public void Clear()
        {
            _issues.Clear();
            InsertedPoints = 0;
            ExtendedBanks = 0;
            FlattenedRuns = 0;
            SubCellBedSamples = 0;
        }

        public void Add(in InlandWaterFootprintIssue issue) => _issues.Add(issue);

        public void Add(
            ulong stableId,
            InlandWaterFootprintPlan.FeatureKind kind,
            int pointIndex,
            Vector2 worldXZ,
            InlandWaterFootprintFailure failure,
            float measuredMeters,
            float limitMeters,
            InlandWaterFootprintPlan.PointRole role = InlandWaterFootprintPlan.PointRole.None,
            bool carveSkipped = false,
            string note = null,
            Vector2 sampleXZ = default,
            bool hasSampleXZ = false) =>
            _issues.Add(new InlandWaterFootprintIssue(
                stableId, kind, pointIndex, worldXZ, failure, measuredMeters, limitMeters,
                role, carveSkipped, note, sampleXZ, hasSampleXZ));

        /// <summary>
        ///     How many issues carry a note containing <paramref name="marker"/>.
        ///     <para>
        ///     For triage of a failure with hundreds of instances: <see cref="Describe"/> prints only the first
        ///     few, and issue order is by feature and point, so a sample of four says nothing about which cause
        ///     dominates. Counting verdict markers across the whole report is what makes the distribution visible.
        ///     </para>
        /// </summary>
        public int CountNotesContaining(string marker)
        {
            if (string.IsNullOrEmpty(marker))
                return 0;

            var count = 0;
            for (var i = 0; i < _issues.Count; i++)
            {
                var note = _issues[i].Note;
                if (!string.IsNullOrEmpty(note) &&
                    note.IndexOf(marker, System.StringComparison.Ordinal) >= 0)
                    count++;
            }

            return count;
        }

        public int CountOf(InlandWaterFootprintFailure failure)
        {            var count = 0;
            for (var i = 0; i < _issues.Count; i++)
            {
                if (_issues[i].Failure == failure)
                    count++;
            }

            return count;
        }

        /// <summary>
        ///     Largest measured shortfall for one failure class.
        ///     <para>
        ///     Severity, not a sample. <see cref="Describe"/> prints the FIRST few issues, and issue order is
        ///     by feature and point, so two runs can show completely different first-five lists while having
        ///     the same worst case - or the same first five and wildly different worst cases. Comparing
        ///     "the first 5 BankFreeboard lines" between two configurations is not a comparison.
        ///     </para>
        /// </summary>
        public float MaxMeasuredOf(InlandWaterFootprintFailure failure)
        {
            var max = 0f;
            for (var i = 0; i < _issues.Count; i++)
            {
                if (_issues[i].Failure == failure && _issues[i].MeasuredMeters > max)
                    max = _issues[i].MeasuredMeters;
            }

            return max;
        }

        public string Describe(int maxIssues = 4)
        {
            if (_issues.Count == 0)
                return "no footprint issues";

            var text = $"{_issues.Count} footprint issue(s)";
            var limit = Mathf.Min(maxIssues, _issues.Count);
            for (var i = 0; i < limit; i++)
                text += "; " + _issues[i].Describe();
            if (_issues.Count > limit)
                text += $"; (+{_issues.Count - limit} more)";
            return text;
        }
    }
}
