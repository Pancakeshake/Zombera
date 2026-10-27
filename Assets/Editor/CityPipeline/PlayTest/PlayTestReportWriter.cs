#if UNITY_EDITOR
// PlayTestReportWriter.cs
// Turns a finished run into files under artifacts/playtest/<runId>/.
//
// WHY A SEPARATE WRITER. The recorder's job is to observe; a write failure must never abort the observation.
// Every method here catches its own exception and records it in LastError instead of throwing, so a locked or
// unwritable artifact directory degrades to "the run finished and told you it could not write" rather than a
// half-finished run with no explanation.
//
// WHY THE JSON IS FLAT AND THE TEXT IS SEPARATE. run.json is what an agent or a script compares between runs,
// so it must stay valid JSON and machine-readable. frames.txt, stages.txt and console-wastage.txt exist
// because a human needs to read the same numbers without a JSON viewer, and because the console-wastage SHAPE
// table has no natural JSON representation that is still useful to read.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Artifact writing for one play-test run. Never throws.</summary>
    internal static class PlayTestReportWriter
    {
        private const string ArtifactRelativeDir = "artifacts/playtest";
        private const string LedgerFileName = "ledger.md";

        /// <summary>Set when a write failed. The recorder folds this into the report's harnessErrors.</summary>
        public static string LastError { get; private set; }

        public static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        public static string PlayTestRoot => Path.Combine(ProjectRoot, ArtifactRelativeDir);

        public static string RunDirectory(string runId) => Path.Combine(PlayTestRoot, runId);

        public static string LatestPath => Path.Combine(PlayTestRoot, "latest.txt");

        /// <summary>
        ///     A sortable, filesystem-safe run id. The timestamp leads so runs sort chronologically, and the
        ///     label is sanitised because it becomes a directory name.
        /// </summary>
        public static string BuildRunId(string label)
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var safe = Sanitise(label);
            return string.IsNullOrEmpty(safe) ? stamp : stamp + "-" + safe;
        }

        public static string Sanitise(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                builder.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '-');
            }

            return builder.ToString().Trim('-');
        }

        public static bool EnsureRunDirectory(string runId)
        {
            try
            {
                Directory.CreateDirectory(RunDirectory(runId));
                return true;
            }
            catch (Exception exception)
            {
                LastError = "could not create run directory: " + exception.Message;
                return false;
            }
        }

        public static void WriteRunFile(string runId, string fileName, string content) =>
            Write(Path.Combine(RunDirectory(runId), fileName), content, append: false);

        public static void AppendRunFile(string runId, string fileName, string content) =>
            Write(Path.Combine(RunDirectory(runId), fileName), content, append: true);

        private static void Write(string path, string content, bool append)
        {
            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                if (append && File.Exists(path))
                    File.AppendAllText(path, content ?? string.Empty, new UTF8Encoding(false));
                else
                    File.WriteAllText(path, content ?? string.Empty, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                LastError = "could not write " + path + ": " + exception.Message;
            }
        }

        // ---------------------------------------------------------------- run.json

        public static void WriteRunJson(string runId, PlayTestRunReport report)
        {
            try
            {
                WriteRunFile(runId, "run.json", JsonUtility.ToJson(report, true));
            }
            catch (Exception exception)
            {
                LastError = "could not serialise run.json: " + exception.Message;
            }
        }

        // ---------------------------------------------------------------- manifest

        /// <summary>
        ///     The arm-time manifest. Written by the harness the moment a run is armed, not by the recorder, so
        ///     that a play session which crashes still leaves a record of what it was asked to do.
        /// </summary>
        public static string FormatManifest(
            PlayTestRunReport report,
            bool originalAutoStart,
            long editorLogOffset,
            string editorLogPath)
        {
            var builder = new StringBuilder();
            builder.AppendLine("runId=" + report.runId);
            builder.AppendLine("label=" + report.label);
            builder.AppendLine("armedUtc=" + report.timestamps.armedUtc);
            builder.AppendLine("settleSeconds=" + Num(report.options.settleSeconds));
            builder.AppendLine("settleFrom=" + report.options.settleFrom);
            if (!string.IsNullOrEmpty(report.options.settleMarker))
            {
                builder.AppendLine("settleMarker=" + report.options.settleMarker);
                builder.AppendLine("settleMinSecondsAfterJoin=" + report.options.settleMinSecondsAfterJoin);
            }
            builder.AppendLine("perfTrace=" + report.options.perfTrace);
            builder.AppendLine("deepProfile=" + report.options.deepProfile);
            builder.AppendLine("unCapFrameRate=" + report.options.unCapFrameRate);
            builder.AppendLine("leaveInPlayMode=" + report.options.leaveInPlayMode);
            builder.AppendLine("gameManagerOverride=" +
                               (string.IsNullOrEmpty(report.options.gameManagerOverride)
                                   ? "<none>"
                                   : report.options.gameManagerOverride + "=" + report.options.gameManagerOverrideValue));
            builder.AppendLine("scenesAtArm=" + string.Join(", ", report.confounds.openScenes));
            builder.AppendLine("autoStartSessionForTesting.original=" + originalAutoStart);
            builder.AppendLine("editorLog=" + editorLogPath);
            builder.AppendLine("editorLogOffsetBytes=" + editorLogOffset.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine();
            builder.AppendLine("# The Editor.log offset is recorded so the exact slice of the engine log covering");
            builder.AppendLine("# this run can be read directly if the console capture is ever incomplete.");
            builder.AppendLine("# playStartedUtc is stamped when the play-mode domain reload completes, which is a few");
            builder.AppendLine("# ms after the first frame of the session; the bias is constant across runs.");
            return builder.ToString();
        }

        // ---------------------------------------------------------------- stages

        public static string FormatStages(PlayTestRunReport report)
        {
            var builder = new StringBuilder();
            builder.AppendLine("stage                     ran   ms        warn  detail");
            builder.AppendLine("------------------------  ----  --------  ----  ------");

            var total = 0d;
            for (var i = 0; i < report.stages.Count; i++)
            {
                var stage = report.stages[i];
                total += stage.ms;
                builder.AppendLine(
                    Pad(stage.name, 24) + "  " +
                    Pad(stage.seen ? "yes" : "absent", 4) + "  " +
                    Pad(stage.seen ? stage.ms.ToString("F2", CultureInfo.InvariantCulture) : "-", 8) + "  " +
                    Pad(!stage.seen ? "-" : stage.timedOut ? "TIME" : stage.warning ? "yes" : "no", 4) + "  " +
                    stage.detail);
            }

            builder.AppendLine();
            builder.AppendLine("sum of completed stages = " + total.ToString("F2", CultureInfo.InvariantCulture) + " ms");
            builder.AppendLine("time to GameState.Playing (joinedMs) = " + report.joinedMs.ToString(CultureInfo.InvariantCulture) + " ms");
            builder.AppendLine("loading overlay hidden (overlayHiddenMs) = " +
                               report.overlayHiddenMs.ToString(CultureInfo.InvariantCulture) + " ms");
            builder.AppendLine();
            builder.AppendLine("# The stage sum is NOT expected to equal joinedMs: scene load, activation, the");
            builder.AppendLine("# loading-screen prewarm and the finalize wait sit outside the five stage gates.");
            builder.AppendLine("#");
            builder.AppendLine("# ran=absent means the stage never logged at all. It is NOT a zero-length measurement.");
            builder.AppendLine("# KNOWN ABSENT: 'Buildings'. The ordered chain in GameManager.WorldSession.cs is");
            builder.AppendLine("# Terrain Generation -> Nav Mesh -> Players -> Zombies; Buildings is an enum value with");
            builder.AppendLine("# label/status/progress helpers but no step awaits it, which is also why the progress bar");
            builder.AppendLine("# jumps straight from the Nav Mesh band to 0.93 instead of pausing at 0.86. An absent");
            builder.AppendLine("# stage adds its progress band to that jump and nothing else.");
            return builder.ToString();
        }

        // ---------------------------------------------------------------- frames

        public static string FormatFrames(PlayTestRunReport report)
        {
            var builder = new StringBuilder();
            AppendPhase(builder, report.loadPhase);
            AppendPhase(builder, report.settlePhase);
            AppendSettleGate(builder, report);

            builder.AppendLine();
            builder.AppendLine("=== counters over the settle window ===");
            builder.AppendLine("key                     unit    available  last        mean        p50         p95         max");
            for (var i = 0; i < report.counters.Count; i++)
            {
                var counter = report.counters[i];
                builder.AppendLine(
                    Pad(counter.key, 23) + " " +
                    Pad(counter.unit, 7) + " " +
                    Pad(counter.available ? "yes" : "NO", 10) + " " +
                    Pad(Val(counter.last), 11) + " " +
                    Pad(Val(counter.mean), 11) + " " +
                    Pad(Val(counter.p50), 11) + " " +
                    Pad(Val(counter.p95), 11) + " " +
                    Val(counter.max));
            }

            builder.AppendLine();
            builder.AppendLine("# available=NO means the counter name does not exist in this Unity build. It is reported");
            builder.AppendLine("# rather than omitted so a missing name can never be mistaken for a real zero.");
            builder.AppendLine("# CPU thread counters are reported in ms; draw/render counters are per-frame counts.");

            builder.AppendLine();
            builder.AppendLine("=== memory ===");
            builder.AppendLine("monoUsedMB=" + Val(report.memory.monoUsedMB));
            builder.AppendLine("totalAllocatedMB=" + Val(report.memory.totalAllocatedMB) +
                               "  (at play-mode entry " + Val(report.memory.gcAllocAtStartMB) + ")");
            builder.AppendLine("totalReservedMB=" + Val(report.memory.totalReservedMB));

            builder.AppendLine();
            builder.AppendLine("=== census at join (one-shot; NOT per frame) ===");
            var census = report.census;
            builder.AppendLine("gameState=" + census.gameState);
            builder.AppendLine("renderers=" + census.renderers + " visible=" + census.visibleRenderers);
            builder.AppendLine("terrains=" + census.terrains + " lodGroups=" + census.lodGroups +
                               " navMeshAgents=" + census.navMeshAgents);
            builder.AppendLine("cameras=" + census.cameras + " enabled=" + census.enabledCameras +
                               " canvases=" + census.canvases);
            builder.AppendLine("colliders=" + census.colliders + " rigidbodies=" + census.rigidbodies +
                               " audioSources=" + census.audioSources);
            builder.AppendLine("particleSystems=" + census.particleSystems + " lights=" + census.lights);

            builder.AppendLine();
            builder.AppendLine("=== confounds (must match between compared runs) ===");
            var confounds = report.confounds;
            builder.AppendLine("openScenes=" + string.Join(", ", confounds.openScenes) +
                               " (count=" + confounds.sceneCount + ")");
            builder.AppendLine("windows sceneViews=" + confounds.sceneViews + " gameViews=" + confounds.gameViews +
                               " profilerWindows=" + confounds.profilerWindows +
                               " inspectorWindows=" + confounds.inspectorWindows);
            builder.AppendLine("# SceneView and Inspector windows are NOT cosmetic: measured from a capture,");
            builder.AppendLine("# Application.TickSceneTracker cost 6856ms and Inspector.Tick 2412ms inside ONE load");
            builder.AppendLine("# frame. Close them before arming a run if the number is to mean 'the game'.");
            builder.AppendLine("screen=" + confounds.screenWidth + "x" + confounds.screenHeight +
                               " fullScreenMode=" + confounds.fullScreenMode);
            builder.AppendLine("targetFrameRate=" + confounds.targetFrameRate +
                               " (uncappedForWindow=" + confounds.frameRateUncapped + ")" +
                               " vSync=" + confounds.vSyncCount);
            builder.AppendLine("quality=" + confounds.qualityName + " (" + confounds.qualityLevel + ")");
            builder.AppendLine("graphics=" + confounds.graphicsDevice);
            builder.AppendLine("processor=" + confounds.processor);
            return builder.ToString();
        }

        /// <summary>
        ///     Finish-time text for a marker-armed settle window. Printed only when the run has a gate, so an
        ///     existing run's frames.txt stays byte-identical.
        /// </summary>
        private static void AppendSettleGate(StringBuilder builder, PlayTestRunReport report)
        {
            if (string.IsNullOrEmpty(report.options.settleMarker))
                return;

            builder.AppendLine();
            builder.AppendLine("=== settle gate ===");
            builder.AppendLine("settleFrom=" + report.options.settleFrom +
                               " settleGate=" + (string.IsNullOrEmpty(report.settleGate)
                                   ? "<not-opened>"
                                   : report.settleGate) +
                               " markerSeenMs=" + report.markerSeenMs.ToString(CultureInfo.InvariantCulture) +
                               " settleStartMs=" + report.settleStartMs.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("settleMarker=" + report.options.settleMarker +
                               " settleMinSecondsAfterJoin=" + report.options.settleMinSecondsAfterJoin);
        }

        private static void AppendPhase(StringBuilder builder, PlayTestFramePhase phase)
        {
            if (phase == null)
            {
                builder.AppendLine("=== phase <missing> ===");
                return;
            }

            builder.AppendLine("=== " + phase.phase + " phase ===");
            if (phase.frames == 0)
            {
                builder.AppendLine("no frames sampled");
                return;
            }

            builder.AppendLine("frames=" + phase.frames + " totalMs=" + Val(phase.totalMs) +
                               " truncated=" + phase.truncated);
            builder.AppendLine("medianMs=" + Val(phase.medianMs) + " p95Ms=" + Val(phase.p95Ms) +
                               " maxMs=" + Val(phase.maxMs) + " fpsMedian=" + Val(phase.fpsMedian));
            builder.AppendLine("stalls over50ms=" + phase.framesOver50ms +
                               " over100ms=" + phase.framesOver100ms);
            builder.AppendLine("-- per-second buckets --");
            for (var i = 0; i < phase.buckets.Count; i++)
                builder.AppendLine("   " + phase.buckets[i]);
        }

        // ---------------------------------------------------------------- console wastage

        public static string FormatConsoleWastage(
            PlayTestRunReport report,
            List<string> shapeLines,
            List<PlayTestMessageCount> topMessages)
        {
            var builder = new StringBuilder();
            var console = report.console;

            builder.AppendLine("=== console totals ===");
            builder.AppendLine("total=" + console.total + " log=" + console.log + " warning=" + console.warning +
                               " error=" + console.error + " exception=" + console.exception +
                               " assert=" + console.assert);
            builder.AppendLine("distinctExact=" + console.distinctExact +
                               " distinctShape=" + console.distinctShape +
                               " truncated=" + console.truncated +
                               " foldingOverflow=" + console.foldingOverflow +
                               " consoleLogBytes=" + console.consoleLogBytes);
            builder.AppendLine();
            builder.AppendLine("# ratio = total / distinctExact. A high ratio with a low distinct count is");
            builder.AppendLine("# repetition, which is what 'console log wastage' means in practice.");

            builder.AppendLine();
            builder.AppendLine("=== top messages by EXACT text ===");
            AppendMessages(builder, topMessages);

            builder.AppendLine();
            builder.AppendLine("=== top messages by SHAPE (message up to its first digit) ===");
            builder.AppendLine("# shape groups messages that differ only by a count, id or coordinate.");
            if (shapeLines.Count == 0)
                builder.AppendLine("(none)");
            for (var i = 0; i < shapeLines.Count; i++)
                builder.AppendLine(shapeLines[i]);

            return builder.ToString();
        }

        private static void AppendMessages(StringBuilder builder, List<PlayTestMessageCount> messages)
        {
            if (messages.Count == 0)
            {
                builder.AppendLine("(none)");
                return;
            }

            for (var i = 0; i < messages.Count; i++)
            {
                var message = messages[i];
                builder.AppendLine("[" + message.count.ToString(CultureInfo.InvariantCulture) + "] " +
                                   message.level + " first=" + message.firstAtMs + " last=" + message.lastAtMs);
                builder.AppendLine("    " + message.text);
            }
        }

        // ---------------------------------------------------------------- perf trace scopes

        /// <summary>
        ///     The sub-stage table. These scopes sit inside the five loading stages, so this is the file that
        ///     says which part of a slow stage is the slow part.
        /// </summary>
        public static string FormatPerfScopes(PlayTestRunReport report)
        {
            var builder = new StringBuilder();
            builder.AppendLine("PerfTrace scopes, worst total first (these run INSIDE the loading stages)");
            builder.AppendLine("scope                                              count  totalMs   maxMs    lastMs");
            builder.AppendLine("-------------------------------------------------  -----  --------  -------  -------");

            var scopes = report.perfScopes ?? new List<PlayTestScopeEntry>();
            if (scopes.Count == 0)
            {
                builder.AppendLine("(none)");
                builder.AppendLine();
                builder.AppendLine("# PerfTrace.Scope only LOGS when GameManager.enablePerfTraceLogs is on (PerfTrace.Enabled).");
                builder.AppendLine("# Its Profiler.BeginSample is unconditional, but the duration we want is the one it prints,");
                builder.AppendLine("# so an empty table means this run had perfTrace=false. Re-arm with perfTrace for the");
                builder.AppendLine("# scopes; the stage table above is still valid for this run.");
                return builder.ToString();
            }

            var total = 0d;
            for (var i = 0; i < scopes.Count; i++)
            {
                var scope = scopes[i];
                total += scope.totalMs;
                builder.AppendLine(
                    Pad(scope.name, 49) + "  " +
                    Pad(scope.count.ToString(CultureInfo.InvariantCulture), 5) + "  " +
                    Pad(Val(scope.totalMs), 8) + "  " +
                    Pad(Val(scope.maxMs), 7) + "  " +
                    Val(scope.lastMs));
            }

            builder.AppendLine();
            builder.AppendLine("sum of scope totals = " + Val(total) + " ms");
            builder.AppendLine("# Nested scopes double-count: an outer scope's total already contains its inner scopes.");
            builder.AppendLine("# Read the table as a ranking of where time was spent, not as a sum that equals joinedMs.");
            return builder.ToString();
        }

        // ---------------------------------------------------------------- post-reload artifacts

        public static void WriteComplete(string runId, IEnumerable<string> lines)
        {
            var builder = new StringBuilder();
            builder.AppendLine("# written after the exit domain reload; run.json was written before it");
            foreach (var line in lines)
                builder.AppendLine(line);
            WriteRunFile(runId, "complete.txt", builder.ToString());
        }

        /// <summary>
        ///     Written instead of complete.txt when the run was told to leave the editor in play mode. It means
        ///     "the artifacts are all here", NOT "the run is cleaned up" - play mode is still live, and the
        ///     post-reload cleanup happens when it is finally exited.
        /// </summary>
        public static void WriteReady(string runId, IEnumerable<string> lines)
        {
            var builder = new StringBuilder();
            builder.AppendLine("# artifacts are complete, but the editor was LEFT IN PLAY MODE on purpose");
            builder.AppendLine("# complete.txt appears only after play mode is exited (Abort, or the Play button)");
            foreach (var line in lines)
                builder.AppendLine(line);
            WriteRunFile(runId, "ready.txt", builder.ToString());
        }

        public static void WriteLatest(string runId, string summaryLine)
        {
            Write(LatestPath, runId + System.Environment.NewLine + summaryLine + System.Environment.NewLine, append: false);
        }

        /// <summary>Appends one ledger row, creating the table header on first use.</summary>
        public static void AppendLedger(PlayTestRunReport report)
        {
            var path = Path.Combine(PlayTestRoot, LedgerFileName);
            try
            {
                Directory.CreateDirectory(PlayTestRoot);
                var builder = new StringBuilder();
                if (!File.Exists(path))
                {
                    builder.AppendLine("# Play-test loop ledger");
                    builder.AppendLine();
                    builder.AppendLine("| runId | label | joinedMs | TerrainGen | NavMesh | Buildings | Players | " +
                                       "Zombies | load p95 | load >100ms | settle p50 | settle p95 | " +
                                       "drawCalls p95 | gcAlloc p95 | W | E | X | opts |");
                    builder.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
                }

                builder.AppendLine(LedgerRow(report));
                File.AppendAllText(path, builder.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                LastError = "could not append ledger: " + exception.Message;
            }
        }

        private static string LedgerRow(PlayTestRunReport report)
        {
            var options = new StringBuilder();
            if (report.options.perfTrace) options.Append("perfTrace ");
            if (report.options.deepProfile) options.Append("deepProfile ");
            if (report.options.unCapFrameRate) options.Append("uncapped ");
            if (report.options.leaveInPlayMode) options.Append("leaveInPlay ");

            // The override MUST appear here. A run with a flag flipped is not a baseline, and a ledger that
            // cannot tell the two apart makes an A/B look like a regression or vice versa.
            if (!string.IsNullOrEmpty(report.options.gameManagerOverride))
                options.Append("override:").Append(report.options.gameManagerOverride)
                    .Append('=').Append(report.options.gameManagerOverrideValue).Append(' ');

            if (options.Length == 0) options.Append("baseline");

            return "| " + report.runId +
                   " | " + report.label +
                   " | " + report.joinedMs.ToString(CultureInfo.InvariantCulture) +
                   " | " + StageMs(report, "Terrain Generation") +
                   " | " + StageMs(report, "Nav Mesh") +
                   " | " + StageMs(report, "Buildings") +
                   " | " + StageMs(report, "Players") +
                   " | " + StageMs(report, "Zombies") +
                   " | " + Val(report.loadPhase?.p95Ms ?? 0d) +
                   " | " + (report.loadPhase?.framesOver100ms ?? 0) +
                   " | " + Val(report.settlePhase?.medianMs ?? 0d) +
                   " | " + Val(report.settlePhase?.p95Ms ?? 0d) +
                   " | " + Counter(report, "drawCalls", c => c.p95) +
                   " | " + Counter(report, "gcAllocInFrameBytes", c => c.p95) +
                   " | " + report.console.warning.ToString(CultureInfo.InvariantCulture) +
                   " | " + report.console.error.ToString(CultureInfo.InvariantCulture) +
                   " | " + report.console.exception.ToString(CultureInfo.InvariantCulture) +
                   " | " + options.ToString().Trim() + " (" + report.outcome + ") |";
        }

        private static string StageMs(PlayTestRunReport report, string name)
        {
            for (var i = 0; i < report.stages.Count; i++)
            {
                if (report.stages[i].name == name)
                    return report.stages[i].seen
                        ? report.stages[i].ms.ToString("F0", CultureInfo.InvariantCulture)
                        : "absent";
            }

            return "?";
        }

        private static string Counter(
            PlayTestRunReport report,
            string key,
            Func<PlayTestCounterBlock, double> selector)
        {
            for (var i = 0; i < report.counters.Count; i++)
            {
                if (report.counters[i].key == key)
                    return report.counters[i].available ? Val(selector(report.counters[i])) : "n/a";
            }

            return "?";
        }

        // ---------------------------------------------------------------- formatting helpers

        private static string Val(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Pad(string value, int width)
        {
            var text = value ?? string.Empty;
            return text.Length >= width ? text : text + new string(' ', width - text.Length);
        }
    }
}
#endif
