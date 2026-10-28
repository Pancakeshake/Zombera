#if UNITY_EDITOR
// PlayTestProfilerDump.GameplayWindow.cs
// HOW. The window is start = 10 frames after the LAST frame with CPU time >= 500 ms in the first 40% of
// the capture's range (range start when none), end = range end - 15. The slowest 12 frames INSIDE it use
// the existing expansion/ranking/classification paths, and a RawFrameDataView table reports one row per
// requested marker across every frame of the window (nested same-name once).
// IDS ARE NOT TRUSTED. GetMarkerId returns invalidMarkerId for BeginSample(string) names in a loaded
// player capture, so a marker whose id is invalid is resolved per frame from GetSampleName and the
// sample's own id is cached (once per distinct id) for the rest of that frame.
// MaxFramesScanned plus per-frame/total sample budgets bound it, and a hit reports Exhausted (AGENTS 9.3).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace Zombera.Editor.PlayTest
{
    public static partial class PlayTestProfilerDump
    {
        private const double GameplayLoadStallMs = 500d;          // load/join stall threshold
        private const double GameplayLoadSearchFraction = 0.40d;  // searched share of the capture range
        private const int GameplayLoadSettleFrames = 10;          // frames skipped after the last stall
        private const int GameplayShutdownGuardFrames = 15;       // frames dropped from the end
        private const int GameplayMaxSamplesPerFrame = 2000000;   // per-frame marker-table budget
        private const int GameplayMaxSamplesTotal = 40000000;     // whole-table sample budget
        private const double GameplayMarkerBudgetSeconds = 95d;   // wall-clock share for the marker table
        private const int GameplayMaxMarkers = 24;                // bounds the per-sample id match
        private const string GameplayFileName = "profile-tree-gameplay.txt"; // NOT profile-tree.txt

        /// <summary>Queues a windowed dump; markersCsv is comma-separated EXACT names, null skips the table.</summary>
        public static string DumpGameplay(string runId, string markersCsv = null)
        {
            if (string.IsNullOrWhiteSpace(runId))
                return "REFUSED: no runId supplied.";
            var runDirectory = PlayTestReportWriter.RunDirectory(runId);
            var rawPath = Path.Combine(runDirectory, "capture.raw");
            if (!File.Exists(rawPath))
                return "REFUSED: no capture.raw in " + runDirectory +
                       " (arm a run with ArmDeepCapture first, or use DumpResident on a hand recording).";
            if (EditorJobQueue.IsRunning)
                return "REFUSED: editor job '" + EditorJobQueue.RunningJobName + "' is already running.";
            if (!EditorJobQueue.TryBegin(
                    "playtest: gameplay profile dump " + runId,
                    () => RunGameplay(runId, rawPath, markersCsv),
                    out var error))
                return "REFUSED: " + error;
            return "QUEUED gameplay profile dump for " + runId + " -> " + GameplayOutputPath(runId) +
                   " (progress in artifacts/jobs/last-job.txt)";
        }
        private static string GameplayOutputPath(string runId) => Path.Combine(PlayTestReportWriter.RunDirectory(runId), GameplayFileName);
        private static EditorJobResult RunGameplay(string runId, string rawPath, string markersCsv)
        {
            _focus = null; // a null focus makes the reused AppendSlowFrames expand from the root
            var watch = Stopwatch.StartNew();
            var notes = new List<string>();
            var truncated = false;
            try
            {
                // keepExistingData:false so stale frame indices from an earlier dump cannot leak in.
                if (!ProfilerDriver.LoadProfile(rawPath, false))
                    return EditorJobResult.Failure("ProfilerDriver.LoadProfile refused '" + rawPath + "'.");
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure(
                    "loading the capture threw: " + exception.GetType().Name + ": " + exception.Message);
            }
            var frames = CollectFrames(notes);
            if (frames.Count == 0)
                return EditorJobResult.Failure("the capture loaded but exposed no frames.");
            var measured = MeasureFrames(frames, watch, ref truncated);
            if (measured.Count == 0)
                return EditorJobResult.Failure("no frame produced a readable timeline.");
            var windowInfo = SelectGameplayWindow(frames, measured);
            var window = measured.FindAll(
                frame => frame.FrameIndex >= windowInfo.Start && frame.FrameIndex <= windowInfo.End);
            if (window.Count > MaxFramesScanned)
            {
                window.RemoveRange(MaxFramesScanned, window.Count - MaxFramesScanned);
                truncated = true;
            }
            if (window.Count == 0)
                return EditorJobResult.Failure(
                    "the gameplay window is empty (" + windowInfo.Start + ".." + windowInfo.End + " out of " +
                    windowInfo.RangeStart + ".." + windowInfo.RangeEnd + ").");
            window.Sort((left, right) => right.TotalMs.CompareTo(left.TotalMs));
            var markers = ParseMarkers(markersCsv, notes);
            var builder = new StringBuilder();
            AppendGameplayHeader(builder, runId, rawPath, frames.Count, measured, window, windowInfo, truncated, notes);
            var markerScan = markers.Count == 0
                ? new MarkerScanResult(markers, window.Count) : ScanMarkers(window, markers, watch);
            AppendMarkerTable(builder, markerScan, window.Count, markers);
            var buckets = new Dictionary<string, double>(StringComparer.Ordinal);
            AppendSlowFrames(builder, window, buckets, watch, ref truncated);
            AppendBuckets(builder, buckets);
            try
            {
                PlayTestReportWriter.WriteRunFile(runId, GameplayFileName, builder.ToString());
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("could not write the report: " + exception.Message);
            }
            watch.Stop();
            var slowest = window[0];
            return EditorJobResult.Success(
                "frames=" + frames.Count + " window=" + windowInfo.Start + ".." + windowInfo.End +
                " windowFrames=" + window.Count + " expanded=" + Math.Min(MaxFramesExpanded, window.Count) +
                " markers=" + markers.Count +
                (markerScan.Exhausted ? " markersExhausted=" + markerScan.ExhaustedReason : string.Empty) +
                " slowestFrame=" + slowest.FrameIndex +
                " slowestMs=" + slowest.TotalMs.ToString("F1", CultureInfo.InvariantCulture) +
                (truncated ? " PARTIAL" : string.Empty) + " wallMs=" + watch.ElapsedMilliseconds +
                " -> " + GameplayOutputPath(runId));
        }

        /// <summary>The chosen window plus every input the rule used, for the header.</summary>
        private sealed class GameplayWindow
        {
            public int RangeStart, RangeEnd, SearchEnd, Start, End;
            public int LastLoadStallFrame = -1;
            public double LastLoadStallMs;
            public bool Clamped;
        }

        /// <summary>start = 10 frames after the last >=500 ms frame in the first 40%; end = range end - 15.</summary>
        private static GameplayWindow SelectGameplayWindow(List<int> frames, List<FrameCost> measured)
        {
            var window = new GameplayWindow { RangeStart = frames[0], RangeEnd = frames[frames.Count - 1] };
            window.SearchEnd = window.RangeStart +
                               (int)((window.RangeEnd - window.RangeStart) * GameplayLoadSearchFraction);
            for (var i = 0; i < measured.Count; i++)
            {
                var frame = measured[i];
                if (frame.FrameIndex > window.SearchEnd)
                    break;
                if (frame.TotalMs < GameplayLoadStallMs)
                    continue;
                window.LastLoadStallFrame = frame.FrameIndex;
                window.LastLoadStallMs = frame.TotalMs;
            }
            window.Start = window.LastLoadStallFrame < 0 ? window.RangeStart
                : window.LastLoadStallFrame + GameplayLoadSettleFrames;
            window.End = window.RangeEnd - GameplayShutdownGuardFrames;
            if (window.End >= window.Start)
                return window;
            // Too short for the settle + shutdown guards: use the readable range and say so in the header,
            // rather than writing an empty report.
            window.Clamped = true;
            window.Start = window.RangeStart;
            window.End = window.RangeEnd;
            return window;
        }

        private static void AppendGameplayHeader(
            StringBuilder builder, string runId, string rawPath, int frameCount, List<FrameCost> measured,
            List<FrameCost> window, GameplayWindow windowInfo, bool truncated, List<string> notes)
        {
            var inv = CultureInfo.InvariantCulture;
            var stallFrame = windowInfo.LastLoadStallFrame;
            builder.AppendLine("runId=" + runId + " capture=" + rawPath + " captureBytes=" +
                               new FileInfo(rawPath).Length.ToString(inv));
            builder.AppendLine("framesInCapture=" + frameCount + " framesMeasured=" + measured.Count +
                               " thread=main(" + MainThreadIndex + ") partial=" + truncated);
            builder.AppendLine("mode=gameplay window (load/join and shutdown frames excluded)");
            builder.AppendLine("expandedFrames=" + Math.Min(MaxFramesExpanded, window.Count) +
                               " (slowest first, INSIDE the window) focus=<whole frame>");
            builder.AppendLine("windowRule=start=(last frame with CPU>=" + GameplayLoadStallMs.ToString("F1", inv) +
                               "ms in first " + (GameplayLoadSearchFraction * 100d).ToString("F0", inv) +
                               "% of range)+" + GameplayLoadSettleFrames + "; end=rangeEnd-" + GameplayShutdownGuardFrames);
            builder.AppendLine("frameIndexRange=" + windowInfo.RangeStart + ".." + windowInfo.RangeEnd +
                               " loadStallSearchEndIndex=" + windowInfo.SearchEnd);
            builder.AppendLine("lastLoadStallFrame=" + (stallFrame >= 0 ? stallFrame.ToString(inv) : "<none>") +
                               " lastLoadStallMs=" + (stallFrame >= 0 ? windowInfo.LastLoadStallMs.ToString("F1", inv) : "n/a"));
            builder.AppendLine("windowStartIndex=" + windowInfo.Start + " rule=" +
                               (stallFrame < 0 ? "rangeStart (no load stall found)" : "lastLoadStallFrame+" + GameplayLoadSettleFrames));
            builder.AppendLine("windowEndIndex=" + windowInfo.End + " rule=rangeEnd-" + GameplayShutdownGuardFrames +
                               " windowClampedForShortCapture=" + windowInfo.Clamped + " windowFrames=" + window.Count);
            for (var i = 0; i < notes.Count; i++)
                builder.AppendLine("note=" + notes[i]);
            builder.AppendLine();
            builder.AppendLine("=== frame ranking INSIDE the window (slowest first, top 30) ===");
            for (var i = 0; i < Math.Min(30, window.Count); i++)
                builder.AppendLine("  frame " + window[i].FrameIndex + "  " + window[i].TotalMs.ToString("F1", inv) +
                                   "ms  gpu=" + window[i].GpuMs.ToString("F2", inv) + "ms  samples=" + window[i].SampleCount +
                                   "  thread='" + window[i].ThreadName + "'");
            builder.AppendLine();
            builder.AppendLine("# Ranked by frameTimeMs inside the window. Children below " +
                               (ChildSignificance * 100d).ToString("F0", inv) + "% of their parent are omitted.");
            builder.AppendLine();
        }

        private enum MarkerFrameOutcome
        {
            Complete,
            Unreadable,
            FrameSampleBudget,
            TotalSampleBudget,
            TimeBudget
        }

        /// <summary>Compact per-marker totals; Values[m] holds one entry per frame-with-marker.</summary>
        private sealed class MarkerScanResult
        {
            public readonly int[] FramesWithMarker;
            public readonly long[] Calls;
            public readonly double[] TotalMs;
            public readonly double[] MaxMs;
            public readonly int[] FrameOfMax;
            public readonly double[][] Values;
            public readonly bool[] NameSeen;
            public int FramesScanned, FramesUnreadable;
            public long SamplesScanned;
            public bool Exhausted;
            public string ExhaustedReason;
            public MarkerScanResult(List<string> names, int framesInWindow)
            {
                FramesWithMarker = new int[names.Count];
                Calls = new long[names.Count];
                TotalMs = new double[names.Count];
                MaxMs = new double[names.Count];
                FrameOfMax = new int[names.Count];
                Values = new double[names.Count][];
                NameSeen = new bool[names.Count];
                for (var i = 0; i < names.Count; i++)
                {
                    FrameOfMax[i] = -1;
                    Values[i] = new double[framesInWindow];
                }
            }
        }

        private static List<string> ParseMarkers(string markersCsv, List<string> notes)
        {
            var markers = new List<string>(8);
            if (string.IsNullOrWhiteSpace(markersCsv))
            {
                notes.Add("markers=<none supplied>; marker table skipped");
                return markers;
            }
            var parts = markersCsv.Split(',');
            foreach (var part in parts)
            {
                var name = part.Trim();
                if (name.Length == 0 || markers.Contains(name))
                    continue;
                if (markers.Count >= GameplayMaxMarkers)
                {
                    notes.Add("markersTruncatedAt=" + GameplayMaxMarkers);
                    break;
                }
                markers.Add(name);
            }
            return markers;
        }

        /// <summary>Reads every frame of the window once and records one marker's outermost sample.</summary>
        private static MarkerScanResult ScanMarkers(
            List<FrameCost> window, List<string> markerNames, Stopwatch watch)
        {
            var scan = new MarkerScanResult(markerNames, window.Count);
            var markerIds = new int[markerNames.Count];
            var frameMs = new double[markerNames.Count];
            var frameCalls = new long[markerNames.Count];
            var active = new List<(int Slot, double EndMs)>(64);
            for (var i = 0; i < window.Count; i++)
            {
                var stopReason = MarkerStopReason(scan, watch);
                if (stopReason != null)
                {
                    scan.Exhausted = true;
                    scan.ExhaustedReason = stopReason;
                    break;
                }
                scan.FramesScanned++;
                var outcome = ScanMarkerFrame(window[i].FrameIndex, markerNames, markerIds, frameMs, frameCalls,
                    active, scan, watch, ref scan.SamplesScanned);
                if (outcome != MarkerFrameOutcome.Complete)
                {
                    if (outcome == MarkerFrameOutcome.Unreadable)
                    {
                        scan.FramesUnreadable++;
                        continue;
                    }
                    scan.Exhausted = true;
                    scan.ExhaustedReason = DescribeOutcome(outcome);
                    break;
                }
                CommitFrame(scan, window[i].FrameIndex, frameMs, frameCalls);
            }
            return scan;
        }

        private static string MarkerStopReason(MarkerScanResult scan, Stopwatch watch)
        {
            if (scan.FramesScanned >= MaxFramesScanned)
                return "MaxFramesScanned=" + MaxFramesScanned;
            return scan.SamplesScanned >= GameplayMaxSamplesTotal ||
                   watch.Elapsed.TotalSeconds > GameplayMarkerBudgetSeconds
                ? "total sample/time budget" : null;
        }

        private static void CommitFrame(MarkerScanResult scan, int frameIndex, double[] frameMs, long[] frameCalls)
        {
            for (var m = 0; m < frameCalls.Length; m++)
            {
                if (frameCalls[m] == 0)
                    continue;
                var at = scan.FramesWithMarker[m];
                scan.FramesWithMarker[m] = at + 1;
                scan.Calls[m] += frameCalls[m];
                scan.TotalMs[m] += frameMs[m];
                scan.Values[m][at] = frameMs[m];
                if (frameMs[m] <= scan.MaxMs[m])
                    continue;
                scan.MaxMs[m] = frameMs[m];
                scan.FrameOfMax[m] = frameIndex;
            }
        }

        private static string DescribeOutcome(MarkerFrameOutcome outcome) => outcome switch
        {
            MarkerFrameOutcome.FrameSampleBudget => "per-frame sample budget=" + GameplayMaxSamplesPerFrame,
            MarkerFrameOutcome.TotalSampleBudget => "total sample budget=" + GameplayMaxSamplesTotal,
            MarkerFrameOutcome.TimeBudget => "marker time budget=" + GameplayMarkerBudgetSeconds + "s",
            _ => outcome.ToString()
        };

        /// <summary>Reads one frame's flat array; a budget-cut frame is never committed as a partial value.</summary>
        private static MarkerFrameOutcome ScanMarkerFrame(int frameIndex, List<string> markerNames, int[] markerIds,
            double[] frameMs, long[] frameCalls, List<(int Slot, double EndMs)> active, MarkerScanResult scan,
            Stopwatch watch, ref long samplesScanned)
        {
            Array.Clear(frameMs, 0, frameMs.Length);
            Array.Clear(frameCalls, 0, frameCalls.Length);
            active.Clear();
            try
            {
                using var view = ProfilerDriver.GetRawFrameDataView(frameIndex, MainThreadIndex);
                if (view == null || !view.valid)
                    return MarkerFrameOutcome.Unreadable;
                var count = view.sampleCount;
                if (count > GameplayMaxSamplesPerFrame)
                    return MarkerFrameOutcome.FrameSampleBudget;
                if (samplesScanned + count > GameplayMaxSamplesTotal)
                    return MarkerFrameOutcome.TotalSampleBudget;
                for (var m = 0; m < markerIds.Length; m++)
                    markerIds[m] = view.GetMarkerId(markerNames[m]);
                return ScanSamples(
                    view, count, markerNames, markerIds, frameMs, frameCalls, active, scan, watch,
                    ref samplesScanned);
            }
            catch (Exception)
            {
                return MarkerFrameOutcome.Unreadable;
            }
        }

        /// <summary>Counts outermost samples; an id that does not match is resolved by GetSampleName.</summary>
        private static MarkerFrameOutcome ScanSamples(
            RawFrameDataView view, int count, List<string> markerNames, int[] markerIds, double[] frameMs,
            long[] frameCalls, List<(int Slot, double EndMs)> active, MarkerScanResult scan, Stopwatch watch,
            ref long samplesScanned)
        {
            var idSlots = new Dictionary<int, int>(64);
            for (var s = 0; s < count; s++)
            {
                samplesScanned++;
                if ((s & 0xFFFF) == 0 && watch.Elapsed.TotalSeconds > GameplayMarkerBudgetSeconds)
                    return MarkerFrameOutcome.TimeBudget;
                var slot = ResolveSlot(view, s, markerNames, markerIds, idSlots, scan);
                if (slot >= 0)
                    RecordMarkerSample(view, s, slot, frameMs, frameCalls, active);
            }
            return MarkerFrameOutcome.Complete;
        }

        /// <summary>Id first; on a miss compare GetSampleName and cache the sample's own id for this frame.</summary>
        private static int ResolveSlot(RawFrameDataView view, int sampleIndex, List<string> markerNames,
            int[] markerIds, Dictionary<int, int> idSlots, MarkerScanResult scan)
        {
            var sampleId = view.GetSampleMarkerId(sampleIndex);
            var slot = MatchMarker(markerIds, sampleId);
            if (slot >= 0)
                return slot;
            slot = MatchByName(view, sampleIndex, sampleId, markerNames, idSlots);
            if (slot < 0)
                return -1;
            scan.NameSeen[slot] = true;
            if (sampleId > 0)
                markerIds[slot] = sampleId; // usable for the rest of this frame
            return slot;
        }
        /// <summary>Name fallback; a positive sample id is cached so each distinct id costs one name only.</summary>
        private static int MatchByName(RawFrameDataView view, int sampleIndex, int sampleId,
            List<string> markerNames, Dictionary<int, int> idSlots)
        {
            if (sampleId > 0 && idSlots.TryGetValue(sampleId, out var cached))
                return cached;
            var name = view.GetSampleName(sampleIndex);
            var slot = -1;
            for (var m = 0; m < markerNames.Count; m++)
            {
                if (!string.Equals(markerNames[m], name, StringComparison.Ordinal))
                    continue;
                slot = m;
                break;
            }
            if (sampleId > 0)
                idSlots[sampleId] = slot;
            return slot;
        }
        /// <summary>Adds one matched sample; only the outermost same-name sample contributes.</summary>
        private static void RecordMarkerSample(RawFrameDataView view, int sampleIndex, int slot, double[] frameMs,
            long[] frameCalls, List<(int Slot, double EndMs)> active)
        {
            var start = view.GetSampleStartTimeMs(sampleIndex);
            var end = start + view.GetSampleTimeMs(sampleIndex);
            while (active.Count > 0 && start >= active[active.Count - 1].EndMs)
                active.RemoveAt(active.Count - 1);
            var nested = false;
            for (var a = active.Count - 1; a >= 0 && !nested; a--)
                nested = active[a].Slot == slot;
            if (!nested)
            {
                frameMs[slot] += end - start;
                frameCalls[slot]++;
            }
            active.Add((slot, end));
        }
        private static int MatchMarker(int[] markerIds, int sampleMarkerId) =>
            sampleMarkerId <= 0 ? -1 : Array.IndexOf(markerIds, sampleMarkerId);
        /// <summary>One header line: per marker, id, name fallback, or none (marker never seen in the window).</summary>
        private static string DescribeResolutions(MarkerScanResult scan, List<string> markers)
        {
            var text = new StringBuilder(64);
            for (var i = 0; i < markers.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(markers[i]).Append('=')
                    .Append(scan.FramesWithMarker[i] == 0 ? "none" : scan.NameSeen[i] ? "name fallback" : "id");
            return text.ToString();
        }

        private static void AppendMarkerTable(
            StringBuilder builder, MarkerScanResult scan, int windowFrames, List<string> markers)
        {
            var inv = CultureInfo.InvariantCulture;
            builder.AppendLine();
            builder.AppendLine("=== gameplay marker table (every frame in the window) ===");
            builder.AppendLine("# RawFrameDataView, main thread. timeMs is INCLUSIVE outermost-same-name time;");
            builder.AppendLine("# nested same-name samples count once, and a frame WITHOUT the marker is not a 0.");
            if (markers.Count == 0)
            {
                builder.AppendLine("(no markers supplied; pass markersCsv to fill this table)");
                return;
            }
            builder.AppendLine("framesInWindow=" + windowFrames + " framesScanned=" + scan.FramesScanned +
                               " framesUnreadable=" + scan.FramesUnreadable);
            builder.AppendLine("samplesScanned=" + scan.SamplesScanned + " sampleBudgetPerFrame=" + GameplayMaxSamplesPerFrame +
                               " sampleBudgetTotal=" + GameplayMaxSamplesTotal);
            builder.AppendLine("Exhausted=" + scan.Exhausted +
                               (scan.Exhausted ? " reason=" + scan.ExhaustedReason : string.Empty));
            builder.AppendLine("resolution=" + DescribeResolutions(scan, markers));
            builder.AppendLine();
            builder.AppendLine("marker".PadRight(46) + "frames".PadLeft(7) + "calls".PadLeft(9) + "totalMs".PadLeft(12) +
                               "meanMs".PadLeft(11) + "maxMs".PadLeft(10) + "frameMax".PadLeft(10) + "p95Ms".PadLeft(10));
            for (var i = 0; i < scan.FramesWithMarker.Length; i++)
            {
                var frames = scan.FramesWithMarker[i];
                var mean = frames > 0 ? scan.TotalMs[i] / frames : 0d;
                builder.AppendLine(markers[i].PadRight(46) +
                                   frames.ToString(inv).PadLeft(7) +
                                   scan.Calls[i].ToString(inv).PadLeft(9) +
                                   scan.TotalMs[i].ToString("F2", inv).PadLeft(12) +
                                   mean.ToString("F4", inv).PadLeft(11) +
                                   scan.MaxMs[i].ToString("F3", inv).PadLeft(10) +
                                   (scan.FrameOfMax[i] >= 0 ? scan.FrameOfMax[i].ToString(inv) : "n/a")
                                   .PadLeft(10) +
                                   Percentile95(scan.Values[i], frames).ToString("F3", inv).PadLeft(10));
            }
            builder.AppendLine();
        }

        /// <summary>Nearest-rank p95 over the frames in which the marker actually ran.</summary>
        private static double Percentile95(double[] values, int count)
        {
            if (count <= 0)
                return 0d;
            Array.Sort(values, 0, count);
            var rank = (int)Math.Ceiling(count * 0.95d) - 1;
            return values[Math.Max(0, Math.Min(rank, count - 1))];
        }
    }
}
#endif
