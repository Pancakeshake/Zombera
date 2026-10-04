#if UNITY_EDITOR
// PlayTestMarkerRender.cs
// Turns marker samples into the markers.txt text.
//
// Split out of PlayTestMarkerSampler so the sampler stays a sampler (resolve, record, dispose) and the report
// stays a report. The sampler hands over a plain snapshot, so nothing here can mutate or dispose a recorder.
//
// THE NUMBER THAT MATTERS IS PER-FRAME, NOT THE TOTAL. profile-gameplay.txt reports `selfMsTotal`, a SUM over
// the sampled frames, so a 25 s window and a 5 s window differ by 5x before any code change is considered.
// AGENTS.md records that this already produced one fabricated "5x win" in this project, so every table leads
// with the per-frame figure and prints the raw total only as context.
//
// IT REFUSES TO PRINT A REPORT IT CANNOT TRUST. The first live run of the sampler printed 20 markers all
// reporting byte-identical values with p50 == p95 == max. That is one GLOBAL counter read under 20 labels, not
// 20 measurements, and it was presented as a normal table. Several markers sharing a series is physically
// implausible, so this version WITHHOLDS the tables and names the likely cause instead.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Editor.PlayTest
{
    /// <summary>A read-only snapshot of one sampling window, handed to the renderer.</summary>
    internal readonly struct PlayTestMarkerSnapshot
    {
        public readonly string RunId;
        public readonly int Frames;
        public readonly int LanesResolved;
        public readonly int LaneCount;
        public readonly bool Truncated;
        public readonly bool[] LaneValid;
        public readonly List<double>[] LaneValues;
        public readonly string[] Labels;
        public readonly string[] ResolvedNames;
        public readonly bool[] IsControl;

        /// <summary>Per-lane count of frames whose reading was non-zero. All-zero means never read.</summary>
        public readonly int[] NonZeroFrameCounts;

        /// <summary>Per-lane largest reading seen, so a lane that only ever read 0 is provable.</summary>
        public readonly double[] LanePeakValues;

        public PlayTestMarkerSnapshot(
            string runId,
            int frames,
            int lanesResolved,
            int laneCount,
            bool truncated,
            bool[] laneValid,
            List<double>[] laneValues,
            string[] labels,
            string[] resolvedNames,
            bool[] isControl,
            int[] nonZeroFrameCounts = null,
            double[] lanePeakValues = null)
        {
            RunId = runId;
            Frames = frames;
            LanesResolved = lanesResolved;
            LaneCount = laneCount;
            Truncated = truncated;
            LaneValid = laneValid;
            LaneValues = laneValues;
            Labels = labels;
            ResolvedNames = resolvedNames;
            IsControl = isControl;
            NonZeroFrameCounts = nonZeroFrameCounts;
            LanePeakValues = lanePeakValues;
        }
    }

    /// <summary>Renders a marker snapshot as text. Pure: never touches a recorder.</summary>
    internal static class PlayTestMarkerRender
    {
        /// <summary>
        ///     Metrics per marker. ONE, because ProfilerRecorder exposes exactly one time per marker - see the
        ///     Metric enum in PlayTestMarkerSampler for the measurements behind the two removed columns.
        /// </summary>
        public const int MetricsPerMarker = 1;

        private const int TopRows = 40;

        /// <summary>ProfilerRecorder reports marker time in nanoseconds; the report presents milliseconds.</summary>
        private const double NanosecondsPerMillisecond = 1_000_000d;

        /// <summary>Lane index for (marker, metric). Must match the sampler's own addressing.</summary>
        private static int Lane(int specIndex, int metric) => specIndex * MetricsPerMarker + metric;

        public static string Build(PlayTestMarkerSnapshot snapshot)
        {
            var builder = new StringBuilder(16 * 1024);

            builder.AppendLine("runId=" + (snapshot.RunId ?? string.Empty));
            builder.AppendLine("source=PlayTestMarkerSampler (ProfilerRecorder, live)");
            builder.AppendLine("framesSampled=" + snapshot.Frames.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("lanesResolved=" + snapshot.LanesResolved.ToString(CultureInfo.InvariantCulture) +
                               "/" + snapshot.LaneCount.ToString(CultureInfo.InvariantCulture) +
                               "  (lanes = marker x metric; Total/Self/Calls per marker)");
            builder.AppendLine("truncated=" + (snapshot.Truncated ? "true (sample cap reached)" : "false"));
            builder.AppendLine();
            builder.AppendLine("HOW TO READ THIS");
            builder.AppendLine("  perFrame is the comparable number. 'total' is a SUM over framesSampled, so it is NOT");
            builder.AppendLine("  comparable between windows of different length - compare per-frame or per-call only.");
            builder.AppendLine();
            AppendResolvedNames(builder, snapshot);
            AppendLaneHealth(builder, snapshot);
            builder.AppendLine();

            if (snapshot.Frames <= 0 || snapshot.LanesResolved <= 0)
            {
                builder.AppendLine("(no samples: either no marker resolved, or the window never ticked)");
                AppendUnresolved(builder, snapshot);
                return builder.ToString();
            }

            if (LooksLikeOneSharedSeries(snapshot, out var duplicateCount, out var sample))
            {
                builder.AppendLine("!!! REPORT WITHHELD: " + duplicateCount.ToString(CultureInfo.InvariantCulture) +
                                   " markers reporting IDENTICAL total-time values across all " +
                                   snapshot.Frames.ToString(CultureInfo.InvariantCulture) + " frames.");
                builder.AppendLine("    That is the signature of ONE value being read under every label, not of many");
                builder.AppendLine("    markers being measured. No per-marker data is reported because none was");
                builder.AppendLine("    measured. The repeated series is printed below so the cause is visible rather");
                builder.AppendLine("    than guessed - an ALL-ZERO series means the recorders captured nothing (markers");
                builder.AppendLine("    never executed, or the profiler was not collecting), which is a different fault");
                builder.AppendLine("    from one shared non-zero counter.");
                builder.AppendLine("    repeated series (first 12 frames): " + sample);
                AppendUnresolved(builder, snapshot);
                return builder.ToString();
            }

            AppendTable(builder, snapshot, "marker time per frame (the only metric this API provides)");

            builder.AppendLine("NOTE: no Self column and no Calls column, and both omissions are measured rather than");
            builder.AppendLine("  oversights. StartNew's only selector is the marker NAME - there is no counter-name");
            builder.AppendLine("  parameter - so a 'Self' lane resolved the same counter as Total and printed an identical");
            builder.AppendLine("  column, which is exactly how the bogus Calls column presented itself. Call counts are");
            builder.AppendLine("  NOT available from ProfilerRecorder at all; profile-tree.txt reports them per sample via");
            builder.AppendLine("  HierarchyFrameDataView.columnCalls. Per-marker GC does not exist either ('GC.Alloc' is");
            builder.AppendLine("  global and resolves under any category) - use gcAllocInFrameBytes in frames.txt.");
            builder.AppendLine();

            AppendUnresolved(builder, snapshot);

            return builder.ToString();
        }

        /// <summary>
        ///     True when EVERY marker that produced data carries an identical total-time series.
        /// </summary>
        /// <remarks>
        ///     The garbage this detects had a precise shape: the resolver returned one shared counter for every
        ///     marker, so all of them printed one identical series (20 markers reporting 38,400 B with
        ///     p50 == p95 == max; then 7 markers identical across 62 frames).
        ///
        ///     It deliberately tests TOTAL time, not calls. Identical call counts are legitimate - two markers
        ///     invoked once per frame both report exactly 1 - so a guard keyed on calls false-positives on
        ///     perfectly good data. Identical total MILLISECONDS across many distinct methods is not plausible.
        ///     The &gt;= 3 bound keeps that from firing on two markers that happened to coincide.
        /// </remarks>
        private static bool LooksLikeOneSharedSeries(
            PlayTestMarkerSnapshot snapshot,
            out int duplicateCount,
            out string sample)
        {
            duplicateCount = 0;
            sample = "(none)";

            if (snapshot.LaneValid == null || snapshot.Frames <= 1)
                return false;

            var seen = new Dictionary<string, (int Count, List<double> Series)>(StringComparer.Ordinal);
            var lanesWithData = 0;

            for (var s = 0; s < snapshot.Labels.Length; s++)
            {
                var lane = Lane(s, 0);
                if (!snapshot.LaneValid[lane])
                    continue;

                var list = snapshot.LaneValues?[lane];
                if (list == null || list.Count < 2)
                    continue;

                lanesWithData++;
                var key = string.Join(",", list.ConvertAll(v => v.ToString("F3", CultureInfo.InvariantCulture)));

                if (seen.TryGetValue(key, out var existing))
                    seen[key] = (existing.Count + 1, existing.Series);
                else
                    seen[key] = (1, list);
            }

            if (lanesWithData < 3 || seen.Count != 1)
                return false;

            duplicateCount = lanesWithData;

            foreach (var pair in seen)
            {
                var series = pair.Value.Series;
                var head = new List<string>();
                for (var i = 0; i < series.Count && i < 12; i++)
                    head.Add(series[i].ToString("F4", CultureInfo.InvariantCulture));

                sample = string.Join(" ", head) + (series.Count > 12 ? " ..." : string.Empty);
            }

            return true;
        }

        private static void AppendTable(
            StringBuilder builder,
            PlayTestMarkerSnapshot snapshot,
            string title)
        {
            builder.AppendLine("--- " + title + " ---");
            builder.AppendLine("  Values are MILLISECONDS. ProfilerRecorder reports nanoseconds, converted here so the");
            builder.AppendLine("  column heading and the numbers agree.");

            var rows = new List<(string Label, double Sum, double Mean, double P50, double P95, double Max, int N, bool Control)>(snapshot.Labels.Length);

            for (var s = 0; s < snapshot.Labels.Length; s++)
            {
                var lane = Lane(s, 0);
                if (!snapshot.LaneValid[lane])
                    continue;

                var list = snapshot.LaneValues?[lane];
                if (list == null || list.Count == 0)
                    continue;

                var sorted = new List<double>(list);
                sorted.Sort();

                var sum = 0d;
                for (var i = 0; i < sorted.Count; i++)
                    sum += sorted[i];

                rows.Add((
                    snapshot.Labels[s],
                    sum / NanosecondsPerMillisecond,
                    sum / sorted.Count / NanosecondsPerMillisecond,
                    Percentile(sorted, 0.50) / NanosecondsPerMillisecond,
                    Percentile(sorted, 0.95) / NanosecondsPerMillisecond,
                    sorted[sorted.Count - 1] / NanosecondsPerMillisecond,
                    sorted.Count,
                    snapshot.IsControl != null && s < snapshot.IsControl.Length && snapshot.IsControl[s]));
            }

            if (rows.Count == 0)
            {
                builder.AppendLine("  (none resolved)");
                builder.AppendLine();
                return;
            }

            rows.Sort((a, b) => b.Sum.CompareTo(a.Sum));

            builder.AppendLine("  msPerFrame   totalMs      p50          p95          max          n     marker");
            var shown = Math.Min(TopRows, rows.Count);
            for (var i = 0; i < shown; i++)
            {
                var r = rows[i];
                builder.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "  {0,-12:F4} {1,-12:F2} {2,-12:F4} {3,-12:F4} {4,-12:F4} {5,-6} {6}{7}",
                    r.Mean, r.Sum, r.P50, r.P95, r.Max, r.N, r.Label,
                    r.Control ? "   [control]" : string.Empty));
            }

            if (rows.Count > shown)
                builder.AppendLine("  (" + (rows.Count - shown).ToString(CultureInfo.InvariantCulture) + " more below the cut)");

            builder.AppendLine();
        }

        private static void AppendResolvedNames(StringBuilder builder, PlayTestMarkerSnapshot snapshot)
        {
            builder.AppendLine("--- label -> engine marker resolution ---");
            builder.AppendLine("  A label is a QUERY, not a name: the engine spells a managed marker as");
            builder.AppendLine("  \"<assembly>.dll!<Namespace>::<Method>() [Invoke]\". A null here means the label matched");
            builder.AppendLine("  nothing or matched several, so that marker was NOT measured (which is not zero).");

            for (var s = 0; s < snapshot.Labels.Length; s++)
            {
                var resolved = snapshot.ResolvedNames != null && s < snapshot.ResolvedNames.Length
                    ? snapshot.ResolvedNames[s]
                    : null;

                builder.AppendLine("  " + snapshot.Labels[s] + "  ->  " + (resolved ?? "<unresolved>"));
            }
        }

        private static void AppendLaneHealth(StringBuilder builder, PlayTestMarkerSnapshot snapshot)
        {
            if (snapshot.NonZeroFrameCounts == null || snapshot.LanePeakValues == null)
                return;

            builder.AppendLine();
            builder.AppendLine("--- lane health (proves whether a zero is real) ---");
            builder.AppendLine("  nonZeroFrames = frames in which this reading was > 0. A lane with 0 here read");
            builder.AppendLine("  NOTHING for the whole window: that is a broken reading, NOT a free marker. If every");
            builder.AppendLine("  lane shows 0, the recorders are valid but never populated - a different fault from a");
            builder.AppendLine("  marker that genuinely costs nothing.");

            for (var s = 0; s < snapshot.Labels.Length; s++)
            {
                var lane = Lane(s, 0);
                if (!snapshot.LaneValid[lane])
                    continue;

                builder.AppendLine("  " + snapshot.Labels[s]);
                builder.AppendLine("      nonZeroFrames=" +
                                   snapshot.NonZeroFrameCounts[lane].ToString(CultureInfo.InvariantCulture) +
                                   "/" + snapshot.Frames.ToString(CultureInfo.InvariantCulture) +
                                   "  peak=" + snapshot.LanePeakValues[lane].ToString("F4", CultureInfo.InvariantCulture));
            }
        }

        private static void AppendUnresolved(StringBuilder builder, PlayTestMarkerSnapshot snapshot)
        {
            builder.AppendLine("--- markers that did not resolve ---");

            var any = false;
            for (var s = 0; s < snapshot.Labels.Length; s++)
            {
                var resolved = snapshot.ResolvedNames != null && s < snapshot.ResolvedNames.Length
                    ? snapshot.ResolvedNames[s]
                    : null;

                if (resolved != null)
                    continue;

                any = true;
                builder.AppendLine("  " + snapshot.Labels[s]);
            }

            if (!any)
            {
                builder.AppendLine("(none - every configured marker resolved)");
                return;
            }

            builder.AppendLine("These labels found no live marker. That is NOT a measurement of zero: the scope may");
            builder.AppendLine("not have executed, or its catalogue name may differ. PlayTestMarkerDiagnose lists");
            builder.AppendLine("what the engine actually exposes.");
        }

        private static double Percentile(List<double> sorted, double fraction)
        {
            if (sorted.Count == 0)
                return 0d;

            var index = (int)Math.Round((sorted.Count - 1) * fraction);
            if (index < 0)
                index = 0;
            if (index >= sorted.Count)
                index = sorted.Count - 1;

            return sorted[index];
        }
    }
}
#endif
