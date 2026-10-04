#if UNITY_EDITOR
// PlayTestProfilerSeries.cs
// Per-frame series for a NAMED marker, so a Profiler screenshot can be reconciled column-for-column.
//
// WHY THIS EXISTS. A whole-window MEAN and a Profiler Selection Highlight are different statistics of the
// same data, and nothing in the report made that visible. Measured on ZombieManager.Update: p50 = 0.0023 ms,
// max = 87-101 ms, whole-window mean = 0.50 ms. A mean over any window is therefore a statement about
// whether a spike is INSIDE the window, not about the marker's cost - which is exactly why a 24-frame
// screenshot reading 41 ms and an 826-frame window reading 0.50 ms can both be correct and still look like a
// contradiction. The cumulative total and call count emitted here are the numbers a screenshot actually
// shows, so the two views can be lined up instead of argued about.
//
// IT ALSO PROVES THE VARIANCE IS REAL. If every sampled frame carries the same value, the marker is not
// spiky and the mean IS meaningful; if one frame carries most of the total, the mean is an artefact. The
// histogram and the "top frames" table answer that directly, without a second run.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor.Profiling;

namespace Zombera.Editor.PlayTest
{
    /// <summary>One marker's per-frame readings plus the cumulative totals a screenshot would show.</summary>
    internal sealed class PlayTestMarkerSeries
    {
        /// <summary>Frames included in the top-frames table.</summary>
        private const int TopFrames = 12;

        private readonly string _marker;
        private readonly List<int> _frameIndices = new(1024);
        private readonly List<double> _selfMs = new(1024);
        private readonly List<double> _totalMs = new(1024);
        private readonly List<double> _calls = new(1024);

        public PlayTestMarkerSeries(string marker) => _marker = marker;

        public int Count => _selfMs.Count;

        /// <summary>Sum of self time over every sampled frame. This is what a Profiler selection totals.</summary>
        public double SelfTotalMs { get; private set; }

        /// <summary>Sum of total (inclusive) time over every sampled frame.</summary>
        public double TotalTotalMs { get; private set; }

        /// <summary>Sum of call counts over every sampled frame.</summary>
        public double CallsTotal { get; private set; }

        /// <summary>Frames in which the marker ran at all. A marker absent from a frame is not a 0 ms reading.</summary>
        public int FramesPresent { get; private set; }

        public double SelfMaxMs { get; private set; }
        public int SelfMaxFrame { get; private set; } = -1;

        public double SelfMinMs { get; private set; } = double.PositiveInfinity;

        public void Record(int frameIndex, double selfMs, double totalMs, double calls)
        {
            _frameIndices.Add(frameIndex);
            _selfMs.Add(selfMs);
            _totalMs.Add(totalMs);
            _calls.Add(calls);

            SelfTotalMs += selfMs;
            TotalTotalMs += totalMs;
            CallsTotal += calls;

            if (selfMs > 0d)
            {
                FramesPresent++;
                if (selfMs < SelfMinMs) SelfMinMs = selfMs;
            }

            if (selfMs <= SelfMaxMs) return;

            SelfMaxMs = selfMs;
            SelfMaxFrame = frameIndex;

            // The frame carrying the largest INCLUSIVE total is usually the spike, and when it differs sharply
            // from the largest SELF value the cost is in a CHILD rather than in this marker - which redirects the
            // investigation instead of ending it. Measured: ZombieManager.Update's worst frame read self 0.034 ms
            // against total 89.524 ms, so the 89.5 ms belonged to a child sample, not to Update itself.
            if (totalMs > SelfMaxTotalMs)
            {
                SelfMaxTotalMs = totalMs;
                SelfMaxTotalFrame = frameIndex;
            }
        }

        /// <summary>Largest inclusive (total) time seen in any one frame.</summary>
        public double SelfMaxTotalMs { get; private set; }

        /// <summary>Frame carrying that largest inclusive time.</summary>
        public int SelfMaxTotalFrame { get; private set; } = -1;

        public void Append(StringBuilder builder, string source)
        {
            builder.AppendLine();
            builder.AppendLine("=== marker series: " + _marker + " ===");
            builder.AppendLine("source=" + source);

            if (Count == 0)
            {
                builder.AppendLine("  NO SAMPLED FRAME contained this marker.");
                builder.AppendLine("  That is NOT a measurement of zero. Either the marker never ran, or its name");
                builder.AppendLine("  differs from what was asked for - check the resolution table in markers.txt.");
                return;
            }

            // The reconciliation block. These four numbers are what a Profiler window's selection shows, so a
            // screenshot can be compared against them directly rather than against a mean.
            builder.AppendLine();
            builder.AppendLine("--- what a Profiler selection over these frames would read ---");
            builder.AppendLine("  frames sampled      = " + Count.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("  frames where it ran = " + FramesPresent.ToString(CultureInfo.InvariantCulture) +
                               " (" + Percent(FramesPresent, Count) + " of sampled)");
            builder.AppendLine("  cumulative SELF ms  = " + SelfTotalMs.ToString("F2", CultureInfo.InvariantCulture) +
                               "   <- the 'Total' column summed over the selection");
            builder.AppendLine("  cumulative TOTAL ms = " + TotalTotalMs.ToString("F2", CultureInfo.InvariantCulture) +
                               "   <- inclusive time; >= self by definition");
            builder.AppendLine("  cumulative CALLS    = " + CallsTotal.ToString("F0", CultureInfo.InvariantCulture) +
                               "   <- Profiler 'Calls' where the source supplies it, else markers seen per frame");

            builder.AppendLine();
            builder.AppendLine("--- the same numbers as per-frame statistics ---");
            builder.AppendLine("  mean self ms/frame  = " +
                               (SelfTotalMs / Count).ToString("F4", CultureInfo.InvariantCulture) +
                               "   <- misleading when the marker is spiky; see the spread below");
            builder.AppendLine("  max self ms         = " + SelfMaxMs.ToString("F3", CultureInfo.InvariantCulture) +
                               "  at frame " + SelfMaxFrame.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("  min self ms (ran)   = " +
                               (FramesPresent > 0 ? SelfMinMs.ToString("F4", CultureInfo.InvariantCulture) : "n/a"));

            // A self/total gap means the cost sits in a CHILD sample, not in the named marker. Saying so here is
            // what turns "this marker is slow" into "look one level down", which is a different fix.
            if (SelfMaxTotalMs > SelfMaxMs * 2d && SelfMaxTotalMs > 1d)
            {
                builder.AppendLine("  max TOTAL ms        = " + SelfMaxTotalMs.ToString("F3", CultureInfo.InvariantCulture) +
                                   "  at frame " + SelfMaxTotalFrame.ToString(CultureInfo.InvariantCulture) +
                                   "   <- CHILD cost, not this marker's own");
                builder.AppendLine("  NOTE: the worst frame's inclusive time is " +
                                   (SelfMaxTotalMs / Math.Max(0.0001d, SelfMaxMs)).ToString("F0", CultureInfo.InvariantCulture) +
                                   "x its self time, so this marker is a CONTAINER for the cost. Attribute the");
                builder.AppendLine("        spike one level down before optimising anything here.");
            }

            // This ratio is the whole argument in one line: when it approaches 1, the mean describes a single
            // frame rather than a cost, and any comparison against a different window length is meaningless.
            var dominance = SelfTotalMs > 0d ? SelfMaxMs / SelfTotalMs : 0d;
            builder.AppendLine("  spike dominance     = " + dominance.ToString("P1", CultureInfo.InvariantCulture) +
                               " of the cumulative total is ONE frame");

            // A VERDICT FROM TOO FEW FRAMES IS WORSE THAN NO VERDICT. ProfilerDriver evicts old frames, so a
            // long run yields a SHORT series - measured, 70 readable frames out of a 383-frame span. One sample
            // is trivially "100% dominated", so without this guard the tool would state a confident conclusion
            // derived from a single frame.
            if (Count < 30)
            {
                builder.AppendLine("  VERDICT: WITHHELD - only " + Count.ToString(CultureInfo.InvariantCulture) +
                                   " frames were retained, which is too few to describe a distribution.");
                builder.AppendLine("           ProfilerDriver keeps a bounded history and evicts older frames, so a");
                builder.AppendLine("           long run produces a short series. Treat the cumulative totals above as");
                builder.AppendLine("           partial, and do not compare them against another run's window.");
                AppendTopFrames(builder);
                return;
            }

            if (dominance >= 0.20d)
            {
                builder.AppendLine("  VERDICT: the mean is an artefact. This marker is a rare spike, so a mean over");
                builder.AppendLine("           one window cannot be compared with a mean over another. Compare the");
                builder.AppendLine("           cumulative totals, or per-frame values, never the means.");
            }
            else
            {
                builder.AppendLine("  VERDICT: no single frame dominates, so the mean is a fair description of cost");
                builder.AppendLine("           and IS comparable between windows of equal length.");
            }

            AppendSpread(builder);
            AppendTopFrames(builder);
        }

        /// <summary>
        ///     A coarse distribution, so a mean can be read with the variance it hides.
        /// </summary>
        private void AppendSpread(StringBuilder builder)
        {
            builder.AppendLine();
            builder.AppendLine("--- spread of per-frame self ms ---");

            var cuts = new[] { 0.01d, 0.1d, 1d, 10d, double.PositiveInfinity };
            var buckets = new int[cuts.Length];
            var zeroFrames = 0;

            for (var i = 0; i < _selfMs.Count; i++)
            {
                var value = _selfMs[i];
                if (value <= 0d)
                {
                    zeroFrames++;
                    continue;
                }

                for (var b = 0; b < cuts.Length; b++)
                {
                    if (value > cuts[b]) continue;
                    buckets[b]++;
                    break;
                }
            }

            builder.AppendLine("  == 0 ms (marker absent)   " + zeroFrames.ToString(CultureInfo.InvariantCulture)
                .PadLeft(7) + "  frames");
            builder.AppendLine("  0    - 0.01 ms           " + buckets[0].ToString(CultureInfo.InvariantCulture)
                .PadLeft(7) + "  frames");
            builder.AppendLine("  0.01 - 0.1  ms           " + buckets[1].ToString(CultureInfo.InvariantCulture)
                .PadLeft(7) + "  frames");
            builder.AppendLine("  0.1  - 1    ms           " + buckets[2].ToString(CultureInfo.InvariantCulture)
                .PadLeft(7) + "  frames");
            builder.AppendLine("  1    - 10   ms           " + buckets[3].ToString(CultureInfo.InvariantCulture)
                .PadLeft(7) + "  frames");
            builder.AppendLine("  over 10 ms               " + buckets[4].ToString(CultureInfo.InvariantCulture)
                .PadLeft(7) + "  frames   <- these are the ones a screenshot catches");
        }

        private void AppendTopFrames(StringBuilder builder)
        {
            builder.AppendLine();
            builder.AppendLine("--- the " + TopFrames + " worst frames for this marker ---");

            var order = new List<int>(_selfMs.Count);
            for (var i = 0; i < _selfMs.Count; i++) order.Add(i);

            order.Sort((left, right) => _selfMs[right].CompareTo(_selfMs[left]));

            builder.AppendLine("  " + "frame".PadLeft(8) + "  " + "selfMs".PadLeft(10) + "  " +
                               "totalMs".PadLeft(10) + "  " + "calls".PadLeft(7) + "  " + "shareOfTotal".PadLeft(12));

            var limit = Math.Min(TopFrames, order.Count);
            for (var i = 0; i < limit; i++)
            {
                var index = order[i];
                var share = SelfTotalMs > 0d ? _selfMs[index] / SelfTotalMs : 0d;
                builder.AppendLine("  " +
                                   _frameIndices[index].ToString(CultureInfo.InvariantCulture).PadLeft(8) + "  " +
                                   _selfMs[index].ToString("F3", CultureInfo.InvariantCulture).PadLeft(10) + "  " +
                                   _totalMs[index].ToString("F3", CultureInfo.InvariantCulture).PadLeft(10) + "  " +
                                   _calls[index].ToString("F0", CultureInfo.InvariantCulture).PadLeft(7) + "  " +
                                   share.ToString("P1", CultureInfo.InvariantCulture).PadLeft(12));
            }
        }

        private static string Percent(int part, int whole)
            => whole <= 0 ? "n/a" : (part / (double)whole).ToString("P0", CultureInfo.InvariantCulture);
    }
}
#endif
