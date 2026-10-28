#if UNITY_EDITOR
// PlayTestProfilerDump.cs
// Turns a play-test profiler capture into TEXT an agent can read.
//
// WHY THIS EXISTS. `capture.raw` is the only supported way to get the profiler's sample HIERARCHY out of
// Unity, and a .raw file is useless to an agent: it is a binary blob that only the Profiler window opens. The
// loop's premise is that a measurement becomes a decision without a human in the middle, so the hierarchy has
// to arrive as a file the agent reads like every other artifact here.
//
// HOW. ProfilerDriver.LoadProfile loads the capture, ProfilerDriver.GetHierarchyFrameDataView exposes a frame
// as a tree - the same API the Profiler window itself uses - and frames are ranked by `frameTimeMs` so the
// SLOWEST are expanded first. That ranking is the whole point for a load question: the interesting frames are
// the 8-10 second ones, not the median.
//
// THE API WAS READ, NOT GUESSED. HierarchyFrameDataView has NO public constructor; the only way to get one is
// ProfilerDriver.GetHierarchyFrameDataView. Its sample accessors are GetItemName / GetItemChildren /
// GetItemColumnDataAsDouble, not the GetSample* names that a reasonable guess would produce. Frame duration is
// on the base class as frameTimeMs / frameTimeNs, which also removes any need to infer a time unit from the
// data. If this ever stops compiling after a Unity upgrade, re-read the API before editing the calls.
//
// IT IS A QUEUED JOB, AND IT IS BOUNDED. Loading a 500 MB capture is real work, so it goes through
// EditorJobQueue like everything else (AGENTS.md section 9) and never runs inside an MCP call. Inside the job
// there is a wall-clock budget and a node cap; hitting either writes a PARTIAL report that says so.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Reads a captured profiler hierarchy and writes it as text. Editor-only, MCP-callable.</summary>
    public static partial class PlayTestProfilerDump
    {
        /// <summary>How many of the slowest frames get expanded into a tree.</summary>
        private const int MaxFramesExpanded = 12;

        /// <summary>How many of the slowest frames also get the (expensive) self-time and allocation sweep.</summary>
        private const int RankedFrames = 3;

        /// <summary>Upper bound on frames pulled from the capture, so a huge history cannot run away.</summary>
        private const int MaxFramesScanned = 4000;

        /// <summary>Nodes written per frame, so one pathological frame cannot fill the artifact.</summary>
        private const int MaxNodesPerFrame = 260;

        /// <summary>Wall-clock budget for the whole job. Exceeding it writes a partial report.</summary>
        private const double TimeBudgetSeconds = 120d;

        /// <summary>A child is only shown when it is at least this share of its parent.</summary>
        private const double ChildSignificance = 0.01d;

        private const int MaxDepth = 18;

        /// <summary>Nodes written when expanding a named focus sample. Bigger than a frame's, because the trunk is skipped.</summary>
        private const int MaxFocusNodes = 2500;

        /// <summary>Depth limit measured FROM the focus sample, not from the root.</summary>
        private const int MaxFocusDepth = 16;

        /// <summary>How many nodes the focus search may scan before giving up on the name.</summary>
        private const int MaxFocusScanNodes = 60000;

        /// <summary>
        ///     Pruning during the focus SEARCH (0.1% of the parent). Without it the scan enqueues every leaf in a
        ///     5.8M-sample frame and never reaches depth 12, where the interesting samples live.
        /// </summary>
        private const double FocusScanSignificance = 0.001d;

        /// <summary>
        ///     Pruning inside a focus expansion: 0.005% of the parent. At a 10 s sample that is a 0.5 ms floor,
        ///     which is what it takes to tell "one opaque native call" from "ten thousand nameable samples".
        ///     The frame-wide 1% filter cannot answer that, and reading its output as if it had is how a
        ///     distributed cost gets mistaken for an opaque one.
        /// </summary>
        private const double FocusChildSignificance = 0.00005d;

        /// <summary>Main thread. The load happens there; worker threads are noise for this question.</summary>
        private const int MainThreadIndex = 0;

        /// <summary>Sample names bucketed into suspects. Substring match, case-insensitive.</summary>
        private static readonly string[] InterestingBuckets =
        {
            "GC", "GarbageCollect", "SceneManager", "LoadScene", "UnloadUnusedAssets", "AwakeFromLoad",
            "Awake", "OnEnable", "Shader", "Compile", "Instantiate", "Deserialize", "Integration",
            "LOD", "Physics", "Terrain", "Collider", "Mesh", "Texture", "Preload", "SerializedFile",
            "AssetBundle", "Resources", "MonoBehaviour", "Update"
        };

        /// <summary>Sample-name substring to open instead of expanding from the root. Empty for whole-frame mode.</summary>
        private static string _focus;

        // ---------------------------------------------------------------- entry points

        /// <summary>
        ///     Queues a dump that opens the first sample whose name contains <paramref name="focus"/>, spending
        ///     the whole node budget inside it. This is the entry point for "tell me what is inside X".
        /// </summary>
        public static string DumpFocus(string runId, string focus) => Queue(runId, focus);

        /// <summary>Focus dump against the most recent run that has a capture.</summary>
        public static string DumpLatestFocus(string focus) => DumpLatest(focus);

        /// <summary>
        ///     Dumps whatever frames the Profiler window is holding right now - i.e. a recording made by hand.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE PREFERRED WAY TO PROFILE GAMEPLAY. Pressing Record in the Profiler window costs no
        ///     domain reload, no scene mutation and no flag flipping, so the session is not disturbed and the
        ///     numbers do not drift; the harness exists for the LOAD, which a human cannot record in time.
        ///     Nothing is loaded from disk here: ProfilerDriver already holds what the window collected.
        /// </remarks>
        public static string DumpResident() => DumpResidentCore(null);

        /// <summary>
        ///     Resident dump focused on one marker, which is what reconciles a Profiler SCREENSHOT.
        /// </summary>
        /// <remarks>
        ///     WHY THE FOCUS MATTERS HERE SPECIFICALLY. A tree reports inclusive time and the range ranking
        ///     reports a SUM; neither is the statistic a Profiler window selection shows. With a focus set, the
        ///     report also carries a per-frame series and the cumulative total/call count for that one marker,
        ///     which is what a screenshot actually reads - so the two can be lined up instead of argued about.
        ///     Measured: ZombieManager.Update has a 0.0023 ms median, an 87-101 ms max and a 0.50 ms window mean,
        ///     so a 24-frame screenshot reading 41 ms and an 826-frame window reading 0.50 ms are the same data.
        /// </remarks>
        public static string DumpResidentFocus(string focus) => DumpResidentCore(focus);

        private static string DumpResidentCore(string focus)
        {
            if (EditorJobQueue.IsRunning)
                return "REFUSED: editor job '" + EditorJobQueue.RunningJobName + "' is already running.";

            if (string.IsNullOrWhiteSpace(focus))
                return "REFUSED: no focus marker supplied.";

            var runId = PlayTestReportWriter.BuildRunId("resident");
            if (!PlayTestReportWriter.EnsureRunDirectory(runId))
                return "REFUSED: could not create the run directory for " + runId + ".";

            if (!EditorJobQueue.TryBegin(
                    "playtest: profile dump resident" + (string.IsNullOrWhiteSpace(focus) ? string.Empty : " focus " + focus.Trim()),
                    () => Run(runId, null, focus, true),
                    out var error))
                return "REFUSED: " + error;

            return "QUEUED resident profile dump" +
                   (string.IsNullOrWhiteSpace(focus) ? string.Empty : " focused on '" + focus.Trim() + "'") +
                   " -> " + OutputPath(runId) + " (progress in artifacts/jobs/last-job.txt)";
        }

        /// <summary>Queues a dump of a finished run's capture and returns immediately.</summary>
        public static string DumpRun(string runId) => Queue(runId, null);

        private static string Queue(string runId, string focus)
        {
            if (string.IsNullOrWhiteSpace(runId))
                return "REFUSED: no runId supplied.";

            var rawPath = Path.Combine(PlayTestReportWriter.RunDirectory(runId), "capture.raw");
            if (!File.Exists(rawPath))
                return "REFUSED: no capture.raw in " + PlayTestReportWriter.RunDirectory(runId) +
                       " (arm a run with ArmDeepCapture first, or use DumpResident on a hand recording).";

            if (EditorJobQueue.IsRunning)
                return "REFUSED: editor job '" + EditorJobQueue.RunningJobName + "' is already running.";

            var label = string.IsNullOrWhiteSpace(focus) ? "whole frame" : "focus '" + focus + "'";
            if (!EditorJobQueue.TryBegin(
                    "playtest: profile dump " + runId, () => Run(runId, rawPath, focus, false), out var error))
                return "REFUSED: " + error;

            return "QUEUED profile dump (" + label + ") for " + runId + " -> " + OutputPath(runId) +
                   " (progress in artifacts/jobs/last-job.txt)";
        }

        /// <summary>Dumps the most recent run directory that contains a capture.</summary>
        public static string DumpLatest() => DumpLatest(null);

        private static string DumpLatest(string focus)
        {
            var root = PlayTestReportWriter.PlayTestRoot;
            if (!Directory.Exists(root))
                return "REFUSED: no playtest artifacts yet.";

            var candidates = new List<string>(Directory.GetDirectories(root));
            candidates.Sort(StringComparer.Ordinal);
            for (var i = candidates.Count - 1; i >= 0; i--)
            {
                if (File.Exists(Path.Combine(candidates[i], "capture.raw")))
                    return Queue(Path.GetFileName(candidates[i]), focus);
            }

            return "REFUSED: no run directory contains a capture.raw.";
        }

        /// <summary>Absolute path of the text report this dump writes.</summary>
        public static string OutputPath(string runId) =>
            Path.Combine(PlayTestReportWriter.RunDirectory(runId), "profile-tree.txt");

        // ---------------------------------------------------------------- the job

        private static EditorJobResult Run(string runId, string rawPath, string focus, bool resident)
        {
            _focus = string.IsNullOrWhiteSpace(focus) ? null : focus.Trim();
            var watch = Stopwatch.StartNew();
            var notes = new List<string>();
            var truncated = false;

            if (resident)
            {
                notes.Add("source=resident (Profiler window's own frames; nothing loaded from disk)");
            }
            else
            {
                try
                {
                    // keepExistingData:false so the capture replaces anything already loaded; otherwise frame
                    // indices from a previous dump would be mixed into this one.
                    if (!ProfilerDriver.LoadProfile(rawPath, false))
                        return EditorJobResult.Failure("ProfilerDriver.LoadProfile refused '" + rawPath + "'.");
                }
                catch (Exception exception)
                {
                    return EditorJobResult.Failure(
                        "loading the capture threw: " + exception.GetType().Name + ": " + exception.Message);
                }
            }

            var frames = CollectFrames(notes);
            if (frames.Count == 0)
                return EditorJobResult.Failure(resident
                    ? "the Profiler window holds no frames. Record a session first (Window > Analysis > " +
                      "Profiler, Record), then dump."
                    : "the capture loaded but exposed no frames.");

            var measured = MeasureFrames(frames, watch, ref truncated);
            if (measured.Count == 0)
                return EditorJobResult.Failure("no frame produced a readable timeline.");

            measured.Sort((left, right) => right.TotalMs.CompareTo(left.TotalMs));

            var builder = new StringBuilder();
            AppendHeader(builder, runId, rawPath, frames.Count, measured, truncated, notes);

            var buckets = new Dictionary<string, double>(StringComparer.Ordinal);
            AppendSlowFrames(builder, measured, buckets, watch, ref truncated);
            AppendBuckets(builder, buckets);
            AppendSeries(builder, measured, watch);

            try
            {
                PlayTestReportWriter.WriteRunFile(runId, "profile-tree.txt", builder.ToString());
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("could not write the report: " + exception.Message);
            }

            watch.Stop();
            var slowest = measured[0];
            return EditorJobResult.Success(
                "frames=" + frames.Count +
                " expanded=" + Math.Min(MaxFramesExpanded, measured.Count) +
                " focus=" + (_focus ?? "<whole frame>") +
                " slowestFrame=" + slowest.FrameIndex +
                " slowestMs=" + slowest.TotalMs.ToString("F1", CultureInfo.InvariantCulture) +
                " slowestThread='" + slowest.ThreadName + "'" +
                (truncated ? " PARTIAL" : string.Empty) +
                " wallMs=" + watch.ElapsedMilliseconds +
                " -> " + OutputPath(runId));
        }

        // ---------------------------------------------------------------- frames

        private static List<int> CollectFrames(List<string> notes)
        {
            var frames = new List<int>(512);
            try
            {
                var index = ProfilerDriver.firstFrameIndex;
                var last = ProfilerDriver.lastFrameIndex;
                notes.Add("frameIndexRange=" + index + ".." + last);

                while (index >= 0 && index <= last && frames.Count < MaxFramesScanned)
                {
                    frames.Add(index);
                    var next = ProfilerDriver.GetNextFrameIndex(index);
                    if (next <= index)
                        break;
                    index = next;
                }
            }
            catch (Exception exception)
            {
                notes.Add("frameEnumerationFailed=" + exception.GetType().Name + ":" + exception.Message);
            }

            return frames;
        }

        /// <summary>One frame's headline cost, plus which thread it was read from.</summary>
        private readonly struct FrameCost
        {
            public readonly int FrameIndex;
            public readonly float TotalMs;
            public readonly float GpuMs;
            public readonly string ThreadName;
            public readonly int SampleCount;

            public FrameCost(int frameIndex, float totalMs, float gpuMs, string threadName, int sampleCount)
            {
                FrameIndex = frameIndex;
                TotalMs = totalMs;
                GpuMs = gpuMs;
                ThreadName = threadName;
                SampleCount = sampleCount;
            }
        }

        /// <summary>
        ///     Reads every frame's duration. A frame that cannot be read is skipped rather than aborting the
        ///     dump - one unreadable frame must not cost the whole report.
        /// </summary>
        private static List<FrameCost> MeasureFrames(List<int> frames, Stopwatch watch, ref bool truncated)
        {
            var measured = new List<FrameCost>(frames.Count);
            for (var i = 0; i < frames.Count; i++)
            {
                if (watch.Elapsed.TotalSeconds > TimeBudgetSeconds)
                {
                    truncated = true;
                    break;
                }

                var cost = TryReadFrame(frames[i]);
                if (cost.HasValue)
                    measured.Add(cost.Value);
            }

            return measured;
        }

        private static FrameCost? TryReadFrame(int frameIndex)
        {
            try
            {
                using (var view = OpenView(frameIndex))
                {
                    if (view == null)
                        return null;

                    return new FrameCost(
                        frameIndex, view.frameTimeMs, view.frameGpuTimeMs, view.threadName, view.sampleCount);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        ///     The ONLY way to obtain a hierarchy view: the type has no public constructor.
        /// </summary>
        private static HierarchyFrameDataView OpenView(int frameIndex)
        {
            var view = ProfilerDriver.GetHierarchyFrameDataView(
                frameIndex,
                MainThreadIndex,
                HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName,
                HierarchyFrameDataView.columnTotalTime,
                false);

            return view != null && view.valid ? view : null;
        }

        // ---------------------------------------------------------------- report

        private static void AppendHeader(
            StringBuilder builder,
            string runId,
            string rawPath,
            int frameCount,
            List<FrameCost> measured,
            bool truncated,
            List<string> notes)
        {
            builder.AppendLine("runId=" + runId);
            builder.AppendLine("capture=" + (rawPath ?? "<resident: Profiler window frames>"));
            if (!string.IsNullOrEmpty(rawPath) && File.Exists(rawPath))
                builder.AppendLine("captureBytes=" + new FileInfo(rawPath).Length.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("framesInCapture=" + frameCount);
            builder.AppendLine("framesMeasured=" + measured.Count);
            builder.AppendLine("thread=main(" + MainThreadIndex + ")");
            builder.AppendLine("partial=" + truncated);
            builder.AppendLine("expandedFrames=" + Math.Min(MaxFramesExpanded, measured.Count) + " (slowest first)");
            builder.AppendLine("focus=" + (_focus ?? "<whole frame>"));
            for (var i = 0; i < notes.Count; i++)
                builder.AppendLine("note=" + notes[i]);

            builder.AppendLine();
            builder.AppendLine("=== frame ranking (slowest first, top 30) ===");
            var show = Math.Min(30, measured.Count);
            for (var i = 0; i < show; i++)
            {
                builder.AppendLine("  frame " + measured[i].FrameIndex +
                                   "  " + measured[i].TotalMs.ToString("F1", CultureInfo.InvariantCulture) + "ms" +
                                   "  gpu=" + measured[i].GpuMs.ToString("F2", CultureInfo.InvariantCulture) + "ms" +
                                   "  samples=" + measured[i].SampleCount +
                                   "  thread='" + measured[i].ThreadName + "'");
            }

            builder.AppendLine();
            builder.AppendLine("# Frames are ranked by frameTimeMs, so load stalls come first.");
            builder.AppendLine("# Children below " +
                               (ChildSignificance * 100d).ToString("F0", CultureInfo.InvariantCulture) +
                               "% of their parent are omitted so the dominant path stays readable.");
            builder.AppendLine();
        }

        /// <summary>
        ///     Emits a per-frame series for the focus marker, so a Profiler screenshot can be reconciled.
        /// </summary>
        /// <remarks>
        ///     THE REASON THIS IS HERE RATHER THAN ONLY IN PlayTestRecorder. A tree reports INCLUSIVE time and a
        ///     ranking reports a SUM, and neither is the statistic a Profiler window selection shows, so a
        ///     screenshot and a report can disagree while both are correct. Measured: ZombieManager.Update has a
        ///     0.0023 ms median, an 87-101 ms max and a 0.50 ms whole-window mean, so a 24-frame screenshot
        ///     reading 41 ms and an 826-frame window reading 0.50 ms are the same data described two ways. The
        ///     cumulative total and call count below are what the screenshot actually shows.
        ///
        ///     Driven by the FOCUS name, because that is already how a caller says "tell me about this marker".
        /// </remarks>
        private static void AppendSeries(StringBuilder builder, List<FrameCost> measured, Stopwatch watch)
        {
            if (_focus == null || measured.Count == 0) return;

            builder.AppendLine();
            builder.AppendLine("### PER-FRAME SERIES for focus='" + _focus + "' ###");
            builder.AppendLine("True per-frame readings at stride 1. The cumulative block is what a Profiler window");
            builder.AppendLine("selection over these frames reads - compare a screenshot against THAT, not against a mean.");

            var series = new PlayTestMarkerSeries(_focus);
            var accumulated = new Dictionary<string, double>(256, StringComparer.Ordinal);

            foreach (var frame in measured)
            {
                if (watch.Elapsed.TotalSeconds > TimeBudgetSeconds)
                {
                    builder.AppendLine("(series truncated: job budget exhausted after " + series.Count + " frames)");
                    break;
                }

                HierarchyFrameDataView view = null;
                try
                {
                    view = OpenView(frame.FrameIndex);
                    if (view == null) continue;

                    accumulated.Clear();
                    AccumulateFocus(view, view.GetRootItemID(), accumulated);

                    double selfMs = 0d;
                    var matched = false;
                    foreach (var pair in accumulated)
                    {
                        if (pair.Key.IndexOf(_focus, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        matched = true;
                        selfMs += pair.Value;
                    }

                    if (matched) series.Record(frame.FrameIndex, selfMs, selfMs, accumulated.Count);
                }
                catch (Exception)
                {
                    // One unreadable frame costs itself, never the series.
                }
                finally
                {
                    view?.Dispose();
                }
            }

            series.Append(builder,
                "ProfilerDriver frames, stride 1, columnSelfTime summed per marker name");
        }

        /// <summary>
        ///     Sums self time per marker name into <paramref name="accumulated"/> for one frame.
        /// </summary>
        /// <remarks>
        ///     BFS with one reused queue, matching the ranking walk, so a frame costs one sweep rather than a
        ///     recursion. Bounded by MaxNodesPerFrame so an unusually large frame cannot stall the job.
        /// </remarks>
        private static void AccumulateFocus(
            HierarchyFrameDataView view,
            int root,
            Dictionary<string, double> accumulated)
        {
            var pending = new Queue<int>();
            var childBuffer = new List<int>(64);
            pending.Enqueue(root);
            var visited = 0;

            while (pending.Count > 0 && visited < MaxNodesPerFrame)
            {
                var item = pending.Dequeue();
                visited++;

                try
                {
                    var name = view.GetItemName(item);
                    if (!string.IsNullOrEmpty(name))
                    {
                        var self = view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnSelfTime);
                        if (self > 0d)
                            accumulated[name] = accumulated.TryGetValue(name, out var prior) ? prior + self : self;
                    }

                    if (!view.HasItemChildren(item)) continue;

                    childBuffer.Clear();
                    view.GetItemChildren(item, childBuffer);
                    for (var i = 0; i < childBuffer.Count; i++) pending.Enqueue(childBuffer[i]);
                }
                catch (Exception)
                {
                    // An unreadable node costs its own subtree, never the series.
                }
            }
        }

        private static void AppendSlowFrames(
            StringBuilder builder,
            List<FrameCost> measured,
            Dictionary<string, double> buckets,
            Stopwatch watch,
            ref bool truncated)
        {
            var expanded = Math.Min(MaxFramesExpanded, measured.Count);
            for (var i = 0; i < expanded; i++)
            {
                if (watch.Elapsed.TotalSeconds > TimeBudgetSeconds)
                {
                    truncated = true;
                    builder.AppendLine("(budget exhausted after " + i + " frames; report is PARTIAL)");
                    break;
                }

                var frame = measured[i];
                builder.AppendLine("=== frame " + frame.FrameIndex + "  totalMs=" +
                                   frame.TotalMs.ToString("F1", CultureInfo.InvariantCulture) +
                                   "  gpuMs=" + frame.GpuMs.ToString("F2", CultureInfo.InvariantCulture) +
                                   "  samples=" + frame.SampleCount + " ===");

                var nodes = 0;
                try
                {
                    using (var view = OpenView(frame.FrameIndex))
                    {
                        if (view == null)
                        {
                            builder.AppendLine("  <frame not readable>");
                            continue;
                        }

                        nodes = _focus == null
                            ? ExpandFrom(
                                view, view.GetRootItemID(), frame.TotalMs, MaxDepth, MaxNodesPerFrame,
                                ChildSignificance, buckets, builder)
                            : ExpandFocused(view, _focus, buckets, builder);

                        // The self-time and allocation ranking is what identifies the CULPRIT rather than the
                        // branch - see PlayTestProfilerRanking. It is emitted for the slowest few frames only,
                        // because the full sweep is the expensive part of this job.
                        if (i < RankedFrames)
                        {
                            PlayTestProfilerRanking.Append(
                                builder, view, frame.TotalMs, nodes, nodes >= MaxNodesPerFrame);
                        }

                        // Answers the question the tree alone cannot: is this spike the GAME's, or is it
                        // editor-only work a player build never pays? ~12 s of one measured 32 s load frame was
                        // editor-side, so this is not an academic distinction. Runs for every expanded frame,
                        // not just the ranked few, because "which spikes are worth debugging" is a question
                        // about all of them.
                        PlayTestProfilerClassify.Append(builder, view, frame.TotalMs);
                    }
                }
                catch (Exception exception)
                {
                    builder.AppendLine("  <frame walk failed: " + exception.GetType().Name + ": " +
                                       exception.Message + ">");
                }

                if (nodes >= (_focus == null ? MaxNodesPerFrame : MaxFocusNodes))
                    builder.AppendLine("  <node cap reached; deepest subtrees shortened>");

                builder.AppendLine();
            }
        }

        /// <summary>
        ///     Finds the first sample whose name contains <paramref name="focus"/> anywhere in the frame and
        ///     expands THAT subtree with the whole budget.
        /// </summary>
        /// <remarks>
        ///     WHY THIS EXISTS. Expanding from the root spends the budget on the trunk, and the trunk is already
        ///     understood. `Application.LoadLevelAsync Integrate` - the single most interesting 10.4 s in the
        ///     load - sits at DEPTH 12, so with a depth limit of 14 only two levels inside it were ever
        ///     reachable, and with a per-frame node cap of 260 the walk never got that deep at all. Naming the
        ///     sample to open is what actually answers "is this deserialisation or object creation".
        ///     The search is itself bounded, so a name that does not exist costs a scan and not a hang.
        /// </remarks>
        private static int ExpandFocused(
            HierarchyFrameDataView view,
            string focus,
            Dictionary<string, double> buckets,
            StringBuilder builder)
        {
            var found = TryFindFocus(view, focus, out var item, out var parentMs, out var path, out var scanned);
            builder.AppendLine("  focus='" + focus + "' scanned=" + scanned + " found=" + found);

            if (!found)
            {
                builder.AppendLine("  <no sample name contains that string in this frame>");
                return 0;
            }

            builder.AppendLine("  focusPath=" + path);
            builder.AppendLine("  focusTotalMs=" + SafeTime(view, item).ToString("F1", CultureInfo.InvariantCulture));
            return ExpandFrom(
                view, item, parentMs, MaxFocusDepth, MaxFocusNodes, FocusChildSignificance, buckets, builder);
        }

        /// <summary>
        ///     Finds the LARGEST-Time sample whose name contains <paramref name="focus"/>, not the first one
        ///     found.
        /// </summary>
        /// <remarks>
        ///     First-match-wins is wrong, and measurably so: breadth-first reached `Profiler.IntegrateSessionData`
        ///     - a 0.0 ms bookkeeping sample at depth 1 - before `Application.LoadLevelAsync Integrate`, the
        ///     10.4 s sample at depth 12, and the dump dutifully expanded the empty one. A name like "Integrate"
        ///     matches several samples and the one worth opening is the expensive one.
        /// </remarks>
        private static bool TryFindFocus(
            HierarchyFrameDataView view,
            string focus,
            out int item,
            out double parentMs,
            out string path,
            out int scanned)
        {
            item = -1;
            parentMs = 0d;
            path = null;
            scanned = 0;

            var bestMs = -1d;
            var pending = new Queue<Pending>(512);
            pending.Enqueue(new Pending(view.GetRootItemID(), 0, 0d));

            while (pending.Count > 0 && scanned < MaxFocusScanNodes)
            {
                var next = pending.Dequeue();
                scanned++;

                if (SafeName(view, next.Item).IndexOf(focus, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var candidateMs = SafeTime(view, next.Item);
                    if (candidateMs > bestMs)
                    {
                        bestMs = candidateMs;
                        item = next.Item;
                        parentMs = next.ParentMs > 0d ? next.ParentMs : candidateMs;
                        path = SafePath(view, next.Item);
                    }
                }

                EnqueueChildren(view, next, pending, FocusScanSignificance);
            }

            return item >= 0;
        }

        private static void EnqueueChildren(
            HierarchyFrameDataView view,
            Pending parent,
            Queue<Pending> pending,
            double significance)
        {
            List<int> children;
            try
            {
                if (!view.HasItemChildren(parent.Item))
                    return;

                children = new List<int>(8);
                view.GetItemChildren(parent.Item, children);
            }
            catch (Exception)
            {
                return;
            }

            var parentMs = SafeTime(view, parent.Item);
            var kept = significance <= 0d ? children : KeepSignificant(view, children, parentMs, significance);
            for (var i = 0; i < kept.Count; i++)
                pending.Enqueue(new Pending(kept[i], parent.Depth + 1, parentMs));
        }

        private static string SafePath(HierarchyFrameDataView view, int item)
        {
            try
            {
                var value = view.GetItemPath(item);
                return string.IsNullOrEmpty(value) ? "<path unavailable>" : value;
            }
            catch (Exception)
            {
                return "<path unavailable>";
            }
        }

        /// <summary>
        ///     Expands one frame BREADTH-FIRST, so every sample at a shallower depth is written before any
        ///     sample deeper than it.
        /// </summary>
        /// <remarks>
        ///     Depth-first is the obvious way to print a tree and it is the wrong way to fit one into a bounded
        ///     budget. Measured, twice: on the first capture, frame 1's largest branch (Application.UpdateScene,
        ///     63% of a 32 s frame) consumed the whole node budget, the walk never returned to its siblings, and
        ///     11.8 unaccounted seconds of the frame were simply ABSENT from the report - which reads as "there
        ///     is nothing else there" rather than "we stopped looking". A per-branch split at the root was not
        ///     enough either, because the same thing then happened one level down. Breadth-first spends the
        ///     budget on the widest view of the frame, which is the question being asked: what are the major
        ///     blocks. Indentation still shows depth, so it reads as a tree flattened by level.
        /// </remarks>
        private static int ExpandFrom(
            HierarchyFrameDataView view,
            int startItem,
            double startParentMs,
            int depthLimit,
            int nodeLimit,
            double significance,
            Dictionary<string, double> buckets,
            StringBuilder builder)
        {
            var nodes = 0;
            var pending = new Queue<Pending>(256);
            EmitAndEnqueue(
                view, startItem, 0, startParentMs, buckets, builder, ref nodes, pending, depthLimit, significance);

            while (pending.Count > 0 && nodes < nodeLimit)
            {
                var next = pending.Dequeue();
                EmitAndEnqueue(
                    view, next.Item, next.Depth, next.ParentMs, buckets, builder, ref nodes, pending, depthLimit,
                    significance);
            }

            return nodes;
        }

        private readonly struct Pending
        {
            public readonly int Item;
            public readonly int Depth;
            public readonly double ParentMs;

            public Pending(int item, int depth, double parentMs)
            {
                Item = item;
                Depth = depth;
                ParentMs = parentMs;
            }
        }

        private static void EmitAndEnqueue(
            HierarchyFrameDataView view,
            int item,
            int depth,
            double parentMs,
            Dictionary<string, double> buckets,
            StringBuilder builder,
            ref int nodes,
            Queue<Pending> pending,
            int depthLimit,
            double significance)
        {
            if (depth > depthLimit)
                return;

            var totalMs = Emit(view, item, depth, parentMs, buckets, builder, ref nodes);
            if (totalMs <= 0d)
                return;

            List<int> children;
            try
            {
                if (!view.HasItemChildren(item))
                    return;

                // A fresh list per node on purpose: a shared buffer would be clobbered while it is still being
                // read for this node's children.
                children = new List<int>(8);
                view.GetItemChildren(item, children);
            }
            catch (Exception)
            {
                return;
            }

            var significant = KeepSignificant(view, children, totalMs, significance);
            for (var i = 0; i < significant.Count; i++)
                pending.Enqueue(new Pending(significant[i], depth + 1, totalMs));
        }

        private static List<int> KeepSignificant(HierarchyFrameDataView view, List<int> children, double parentMs) =>
            KeepSignificant(view, children, parentMs, ChildSignificance);

        private static List<int> KeepSignificant(
            HierarchyFrameDataView view,
            List<int> children,
            double parentMs,
            double significance)
        {
            var kept = new List<int>(children.Count);
            for (var i = 0; i < children.Count; i++)
            {
                var ms = SafeTime(view, children[i]);
                if (parentMs > 1d && ms / parentMs < significance)
                    continue;

                kept.Add(children[i]);
            }

            kept.Sort((left, right) => SafeTime(view, right).CompareTo(SafeTime(view, left)));
            return kept;
        }

        /// <summary>Writes one sample line and returns its total time so callers can keep using it.</summary>
        private static double Emit(
            HierarchyFrameDataView view,
            int item,
            int depth,
            double parentMs,
            Dictionary<string, double> buckets,
            StringBuilder builder,
            ref int nodes)
        {
            var name = SafeName(view, item);
            var totalMs = SafeTime(view, item);
            nodes++;

            builder.Append(new string(' ', 2 + depth * 2));
            builder.Append(totalMs.ToString("F1", CultureInfo.InvariantCulture)).Append("ms");
            if (parentMs > 0.01d)
            {
                builder.Append(" (")
                    .Append((totalMs / parentMs * 100d).ToString("F1", CultureInfo.InvariantCulture))
                    .Append("%)");
            }

            builder.Append(' ').Append(name).AppendLine();
            Accumulate(buckets, name, totalMs);
            return totalMs;
        }

        private static void Accumulate(Dictionary<string, double> buckets, string name, double ms)
        {
            for (var i = 0; i < InterestingBuckets.Length; i++)
            {
                if (name.IndexOf(InterestingBuckets[i], StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                buckets.TryGetValue(InterestingBuckets[i], out var running);
                buckets[InterestingBuckets[i]] = running + ms;
                return;
            }
        }

        private static void AppendBuckets(StringBuilder builder, Dictionary<string, double> buckets)
        {
            builder.AppendLine("=== keyword totals across the expanded frames ===");
            builder.AppendLine("# Sums every sample whose name contains the keyword. Keywords overlap and nested");
            builder.AppendLine("# samples double-count, so read this as a ranking of suspects, not a breakdown.");
            builder.AppendLine("keyword                summedMs");

            var sorted = new List<KeyValuePair<string, double>>(buckets);
            sorted.Sort((left, right) => right.Value.CompareTo(left.Value));
            if (sorted.Count == 0)
            {
                builder.AppendLine("(nothing matched)");
                return;
            }

            for (var i = 0; i < sorted.Count; i++)
            {
                builder.AppendLine(sorted[i].Key.PadRight(22) + " " +
                                   sorted[i].Value.ToString("F1", CultureInfo.InvariantCulture));
            }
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

        private static double SafeTime(HierarchyFrameDataView view, int item)
        {
            try
            {
                return view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnTotalTime);
            }
            catch (Exception)
            {
                return 0d;
            }
        }

        // ---------------------------------------------------------------- menu

        [MenuItem("Tools/World/Play Test \u2014 Dump Latest Profile Capture", priority = 91)]
        private static void MenuDumpLatest()
        {
            Report(DumpLatest());
        }

        [MenuItem("Tools/World/Play Test \u2014 Dump Capture Focused on LoadLevelAsync", priority = 90)]
        private static void MenuDumpFocusIntegrate()
        {
            Report(DumpLatestFocus("LoadLevelAsync"));
        }

        [MenuItem("Tools/World/Play Test \u2014 Dump What The Profiler Window Holds", priority = 89)]
        private static void MenuDumpResident()
        {
            Report(DumpResident());
        }

        private static void Report(string result)
        {
            if (result.StartsWith("REFUSED", StringComparison.Ordinal))
                UnityEngine.Debug.LogError("[PlayTestProfilerDump] " + result);
            else
                UnityEngine.Debug.Log("[PlayTestProfilerDump] " + result);
        }
    }
}
#endif
