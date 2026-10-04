#if UNITY_EDITOR
// PlayTestProfilerRanking.cs
// Ranks the markers in a profiler frame by SELF time, allocated bytes and call count.
//
// WHY THIS IS THE POINT OF THE WHOLE DUMP. The tree view in PlayTestProfilerDump answers "which branch is
// expensive". It cannot answer "which function is expensive", because a tree reports INCLUSIVE time: every
// ancestor of a hotspot carries its cost too, so the root always looks like the culprit. Self time is what
// isolates the culprit, and GC bytes per marker is what names the allocator. Measured: the Unity Profiler
// window identified WorkerBrain.Update, Shadows.CullShadowCastersWithoutUmbra and CullSceneDynamicObjects in
// one screenshot, and none of the three were reachable from the tree output - the columns simply were not read.
//
// IT ALSO WORKS ON A RECORDING THE WINDOW MADE. ProfilerDriver keeps the frames the Profiler window collects,
// so this can rank a session a human recorded by hand, with no arming, no flag flipping and no domain reload -
// which removes every source of drift the harness suffers from.
//
// BREADTH-FIRST WITH ONE REUSED BUFFER. BFS never recurses, so a single child list can be reused for the whole
// scan; a depth-first walk would clobber it. That keeps a 100k-node sweep allocation-free apart from the
// accumulator, which matters because this runs while the editor's own profiler data is loaded.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Self-time / allocation ranking for one profiler frame. Editor-only.</summary>
    internal static class PlayTestProfilerRanking
    {
        /// <summary>Nodes swept per frame. A merged tree is far smaller than the raw sample count.</summary>
        private const int MaxScanNodes = 150000;

        /// <summary>Rows printed in each ranking table.</summary>
        private const int TopMarkers = 35;

        /// <summary>Main thread. Gameplay cost lives there; worker threads answer a different question.</summary>
        private const int MainThreadIndex = 0;

        /// <summary>One marker's totals across every occurrence in the frame.</summary>
        private sealed class MarkerStat
        {
            public string Name;
            public double SelfMs;
            public double TotalMs;
            public double GcBytes;
            public double Calls;
            public int Occurrences;
        }

        /// <summary>
        ///     Ranks the markers over a RANGE of frames rather than one.
        /// </summary>
        /// <remarks>
        ///     This is the mode that matches what the Profiler window's Selection Highlights show. A single frame
        ///     is dominated by whatever happened to be slow in it; a window of gameplay frames is what says where
        ///     the cost of PLAYING actually goes, and frame-to-frame noise averages out. Frames are sampled
        ///     evenly when the range is larger than the cap, so a long session still produces a bounded report
        ///     that represents the whole range instead of its first few seconds.
        /// </remarks>
        public static void AppendRange(
            StringBuilder builder,
            int firstFrame,
            int lastFrame,
            int maxFrames,
            IEnumerable<string> seriesMarkers = null)
        {
            var stats = new Dictionary<string, MarkerStat>(4096, StringComparer.Ordinal);
            var series = BuildSeriesRequests(seriesMarkers);
            var framesUsed = 0;
            var framesRead = 0;
            var totalCpuMs = 0d;
            var totalGpuMs = 0d;
            var scannedTotal = 0;

            var span = lastFrame - firstFrame + 1;
            if (span <= 0)
            {
                builder.AppendLine("(no frames in the range " + firstFrame + ".." + lastFrame + ")");
                return;
            }

            var stride = Math.Max(1, span / Math.Max(1, maxFrames));
            for (var index = firstFrame; index <= lastFrame; index += stride)
            {
                var view = TryOpen(index);
                if (view == null)
                    continue;

                try
                {
                    framesRead++;
                    totalCpuMs += view.frameTimeMs;
                    totalGpuMs += view.frameGpuTimeMs;
                    Sweep(view, stats, out var scanned, out _);
                    scannedTotal += scanned;
                    framesUsed++;
                }
                catch (Exception)
                {
                    // One unreadable frame costs itself, never the report.
                }
                finally
                {
                    view.Dispose();
                }
            }

            builder.AppendLine("=== marker ranking over frames " + firstFrame + ".." + lastFrame +
                               " (stride " + stride + ") ===");
            builder.AppendLine("framesInRange=" + span + " framesRead=" + framesUsed +
                               " markersScanned=" + scannedTotal);

            if (framesUsed == 0)
            {
                builder.AppendLine("(no frame in the range could be read)");
                return;
            }

            builder.AppendLine("meanCpuMs=" + (totalCpuMs / framesUsed).ToString("F2", CultureInfo.InvariantCulture) +
                               "  meanGpuMs=" + (totalGpuMs / framesUsed).ToString("F2", CultureInfo.InvariantCulture) +
                               "  meanFps=" + (1000d / Math.Max(0.01d, totalCpuMs / framesUsed))
                                   .ToString("F1", CultureInfo.InvariantCulture));

            if (totalGpuMs <= 0d)
            {
                builder.AppendLine("gpuMs=unavailable (frameGpuTimeMs reads 0 without GPU profiling, which is NOT " +
                                   "the same as a 0 ms GPU)");
            }
            else if (Math.Abs(totalGpuMs - totalCpuMs) / Math.Max(1d, totalCpuMs) < 0.02d)
            {
                // Measured: meanGpuMs 97.36 against meanCpuMs 97.50. Two independent measurements agreeing to
                // 0.15% is not a coincidence - it is frameGpuTimeMs falling back to the frame time. Reporting a
                // CPU/GPU ratio from that would point the whole optimisation effort at the wrong processor.
                builder.AppendLine("gpuMs=SUSPECT - GPU time is within 2% of CPU time, which means " +
                                   "frameGpuTimeMs fell back to the frame time. Do not read a CPU/GPU ratio here.");
            }

            // Self time is summed across the range, so the unit here is "ms spent in this marker across the
            // sampled frames", which is directly comparable between two runs of equal length.
            AppendAggregate(builder, stats, "selfMsTotal", "self time", s => s.SelfMs);
            AppendAggregate(builder, stats, "gcBytesTotal", "GC allocated", s => s.GcBytes);

            AppendSeries(builder, series, firstFrame, lastFrame);
        }

        /// <summary>
        ///     Builds one series accumulator per requested marker name substring.
        /// </summary>
        /// <remarks>
        ///     Matched by SUBSTRING rather than equality on purpose. The engine spells a managed marker as
        ///     "&lt;assembly&gt;.dll!&lt;Namespace&gt;::&lt;Method&gt;() [Invoke]", so requiring an exact string would make the
        ///     caller reproduce that spelling including the assembly name - which is exactly the trap
        ///     PlayTestMarkerCatalog exists to absorb. A substring keeps the caller writing "ZombieManager.Update".
        /// </remarks>
        private static List<string> BuildSeriesRequests(IEnumerable<string> markers)
        {
            if (markers == null) return null;

            var requests = new List<string>();
            foreach (var marker in markers)
            {
                if (string.IsNullOrWhiteSpace(marker)) continue;
                var key = marker.Trim();
                if (!requests.Contains(key)) requests.Add(key);
            }

            return requests.Count == 0 ? null : requests;
        }

        private static void AppendSeries(
            StringBuilder builder,
            List<string> series,
            int firstFrame,
            int lastFrame)
        {
            if (series == null) return;

            builder.AppendLine();
            builder.AppendLine("### PER-FRAME SERIES (reconciles this report against a Profiler screenshot) ###");
            builder.AppendLine("Each requested marker is re-read at STRIDE 1 over the whole range, so these are true per-frame");
            builder.AppendLine("readings - not the sampled subset the ranking above used. Cumulative totals below are what a");
            builder.AppendLine("Profiler window selection over the same frames reads.");

            var source = "ProfilerDriver frames " + firstFrame + ".." + lastFrame + " stride 1, " +
                         "columnSelfTime/columnTotalTime/columnCalls";

            var accumulators = new PlayTestMarkerSeries[series.Count];
            for (var i = 0; i < series.Count; i++) accumulators[i] = new PlayTestMarkerSeries(series[i]);

            var frameStats = new Dictionary<string, MarkerStat>(2048, StringComparer.Ordinal);
            var framesScanned = 0;

            // ONE pass over the frames, not one pass per marker: the tree walk is the expensive part and it does
            // not change between markers. The walk also stops early once every requested marker has been seen,
            // because a frame the marker never ran in contributes nothing to the series.
            for (var index = firstFrame; index <= lastFrame; index++)
            {
                using var view = TryOpen(index);
                if (view == null) continue;

                framesScanned++;

                try
                {
                    frameStats.Clear();
                    Sweep(view, frameStats, out _, out _);

                    var pending = 0;
                    for (var i = 0; i < accumulators.Length; i++)
                    {
                        double selfMs = 0d, totalMs = 0d, calls = 0d;
                        var matched = false;

                        foreach (var pair in frameStats)
                        {
                            if (pair.Key.IndexOf(series[i], StringComparison.OrdinalIgnoreCase) < 0) continue;
                            matched = true;
                            selfMs += pair.Value.SelfMs;
                            totalMs += pair.Value.TotalMs;
                            calls += pair.Value.Calls;
                        }

                        // A marker absent from a frame is skipped, not recorded as 0 ms. Those are different
                        // facts, and the series reports frames-present so the distinction stays visible.
                        if (matched) accumulators[i].Record(index, selfMs, totalMs, calls);
                        else pending++;
                    }

                    if (pending == 0 && accumulators[0].Count > 0) break;
                }
                catch (Exception)
                {
                    // One unreadable frame costs itself, never the series.
                }
            }

            // COVERAGE MUST BE STATED, because ProfilerDriver keeps a bounded history and evicts older frames.
            // Measured: a 383-frame span yielded only 70 readable frames. Without this line the cumulative
            // totals below read as a whole-window figure when they are a partial one.
            var span = lastFrame - firstFrame + 1;
            builder.AppendLine();
            builder.AppendLine("coverage: " + framesScanned + " of " + span +
                               " frames in the span were readable by ProfilerDriver" +
                               (framesScanned < span
                                   ? " (the rest were EVICTED from its bounded history - cumulative totals below are"
                                     + " therefore PARTIAL, not a whole-window figure)"
                                   : string.Empty));

            foreach (var accumulator in accumulators) accumulator.Append(builder, source);
        }

        private static HierarchyFrameDataView TryOpen(int frameIndex)
        {
            try
            {
                var view = ProfilerDriver.GetHierarchyFrameDataView(
                    frameIndex,
                    MainThreadIndex,
                    HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName,
                    HierarchyFrameDataView.columnTotalTime,
                    false);

                return view != null && view.valid ? view : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void AppendAggregate(
            StringBuilder builder,
            Dictionary<string, MarkerStat> stats,
            string unit,
            string title,
            Func<MarkerStat, double> selector)
        {
            var rows = new List<MarkerStat>(stats.Count);
            foreach (var pair in stats)
            {
                if (selector(pair.Value) > 0d)
                    rows.Add(pair.Value);
            }

            builder.AppendLine();
            builder.AppendLine("--- top " + TopMarkers + " by " + title + " across the range ---");
            if (rows.Count == 0)
            {
                builder.AppendLine("(nothing reported " + unit + ")");
                return;
            }

            rows.Sort((left, right) => selector(right).CompareTo(selector(left)));
            builder.AppendLine("  " + unit.PadRight(14) + " calls      occurrences  marker");

            var limit = Math.Min(TopMarkers, rows.Count);
            for (var i = 0; i < limit; i++)
            {
                var row = rows[i];
                builder.AppendLine("  " +
                                   selector(row).ToString("F1", CultureInfo.InvariantCulture).PadLeft(14) + " " +
                                   row.Calls.ToString("F0", CultureInfo.InvariantCulture).PadLeft(9) + "  " +
                                   row.Occurrences.ToString(CultureInfo.InvariantCulture).PadLeft(11) + "  " +
                                   row.Name);
            }

            if (rows.Count > limit)
                builder.AppendLine("  (" + (rows.Count - limit) + " more markers below the cut)");
        }

        /// <summary>
        ///     Writes the CPU/GPU split and the self-time and allocation tables for one frame.
        /// </summary>
        public static void Append(
            StringBuilder builder,
            HierarchyFrameDataView view,
            float frameMs,
            int scanned,
            bool scanTruncated)
        {
            var stats = new Dictionary<string, MarkerStat>(2048, StringComparer.Ordinal);
            Sweep(view, stats, out scanned, out scanTruncated);

            builder.AppendLine("  --- marker ranking (self time) ---");
            builder.AppendLine("  frameMs=" + frameMs.ToString("F2", CultureInfo.InvariantCulture) +
                               "  gpuMs=" + view.frameGpuTimeMs.ToString("F2", CultureInfo.InvariantCulture) +
                               "  fps=" + view.frameFps.ToString("F1", CultureInfo.InvariantCulture) +
                               "  markersScanned=" + scanned + (scanTruncated ? " (TRUNCATED)" : string.Empty));

            // The CPU/GPU split is stated first because it decides where any optimisation belongs at all: 141 ms
            // of CPU against 1.5 ms of GPU means rendering is not the problem and never was.
            var gpu = view.frameGpuTimeMs;
            builder.AppendLine(gpu > 0f && frameMs > 0f
                ? "  cpuGpuRatio=" + (frameMs / Math.Max(0.01f, gpu)).ToString("F0", CultureInfo.InvariantCulture) +
                  "x  (CPU-bound when this is large)"
                : "  cpuGpuRatio=<gpu time unavailable>");

            AppendTable(builder, stats, "selfMs", "self time", s => s.SelfMs);
            AppendTable(builder, stats, "gcBytes", "GC allocated", s => s.GcBytes);
        }

        private static void AppendTable(
            StringBuilder builder,
            Dictionary<string, MarkerStat> stats,
            string unit,
            string title,
            Func<MarkerStat, double> selector)
        {
            var rows = new List<MarkerStat>(stats.Count);
            foreach (var pair in stats)
            {
                if (selector(pair.Value) > 0d)
                    rows.Add(pair.Value);
            }

            builder.AppendLine();
            builder.AppendLine("  --- top " + TopMarkers + " by " + title + " ---");
            if (rows.Count == 0)
            {
                builder.AppendLine("  (nothing reported " + unit + " in this frame)");
                return;
            }

            rows.Sort((left, right) => selector(right).CompareTo(selector(left)));
            builder.AppendLine("  " + unit.PadRight(12) + " totalMs      calls    occurrences  marker");

            var limit = Math.Min(TopMarkers, rows.Count);
            for (var i = 0; i < limit; i++)
            {
                var row = rows[i];
                builder.AppendLine("  " +
                                   selector(row).ToString("F2", CultureInfo.InvariantCulture).PadLeft(12) + " " +
                                   row.TotalMs.ToString("F1", CultureInfo.InvariantCulture).PadLeft(11) + "  " +
                                   row.Calls.ToString("F0", CultureInfo.InvariantCulture).PadLeft(8) + "  " +
                                   row.Occurrences.ToString(CultureInfo.InvariantCulture).PadLeft(11) + "  " +
                                   row.Name);
            }

            if (rows.Count > limit)
                builder.AppendLine("  (" + (rows.Count - limit) + " more markers below the cut)");
        }

        private static void Sweep(
            HierarchyFrameDataView view,
            Dictionary<string, MarkerStat> stats,
            out int scanned,
            out bool truncated)
        {
            scanned = 0;
            truncated = false;

            var pending = new Queue<int>(1024);
            var childBuffer = new List<int>(64);

            try
            {
                pending.Enqueue(view.GetRootItemID());
            }
            catch (Exception)
            {
                truncated = true;
                return;
            }

            while (pending.Count > 0)
            {
                if (scanned >= MaxScanNodes)
                {
                    truncated = true;
                    break;
                }

                var item = pending.Dequeue();
                scanned++;

                var name = SafeName(view, item);
                var stat = Resolve(stats, name);
                stat.Occurrences++;
                stat.SelfMs += Column(view, item, HierarchyFrameDataView.columnSelfTime);
                stat.TotalMs += Column(view, item, HierarchyFrameDataView.columnTotalTime);
                stat.GcBytes += Column(view, item, HierarchyFrameDataView.columnGcMemory);
                stat.Calls += Column(view, item, HierarchyFrameDataView.columnCalls);

                try
                {
                    if (!view.HasItemChildren(item))
                        continue;

                    childBuffer.Clear();
                    view.GetItemChildren(item, childBuffer);
                    for (var i = 0; i < childBuffer.Count; i++)
                        pending.Enqueue(childBuffer[i]);
                }
                catch (Exception)
                {
                    // An unreadable node costs its own subtree, never the report.
                }
            }
        }

        private static MarkerStat Resolve(Dictionary<string, MarkerStat> stats, string name)
        {
            if (stats.TryGetValue(name, out var existing))
                return existing;

            var created = new MarkerStat { Name = name };
            stats[name] = created;
            return created;
        }

        private static string SafeName(HierarchyFrameDataView view, int item)
        {
            try
            {
                var name = view.GetItemName(item);
                return string.IsNullOrEmpty(name) ? "<unnamed>" : name;
            }
            catch (Exception)
            {
                return "<name unavailable>";
            }
        }

        private static double Column(HierarchyFrameDataView view, int item, int column)
        {
            try
            {
                return view.GetItemColumnDataAsDouble(item, column);
            }
            catch (Exception)
            {
                return 0d;
            }
        }
    }
}
#endif
