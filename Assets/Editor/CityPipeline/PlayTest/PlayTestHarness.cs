#if UNITY_EDITOR
// PlayTestHarness.cs
// The MCP-facing entry point of the play-test loop.
//
// THE CONTRACT (AGENTS.md section 9). Arm() does NOT run the test. It queues a very small editor job whose only
// real actions are: write a manifest, flip two serialized flags, clear the scene dirty flags in memory, stash
// the run description in SessionState, and set EditorApplication.isPlaying = true. It returns in
// milliseconds, so the MCP client cannot time out and re-queue it, and the play session that follows is
// observed by PlayTestRecorder with no MCP request in flight.
//
// WHY THE FLAGS ARE FLIPPED IN THE SCENE INSTEAD OF A NEW TEST HOOK. GameManager.autoStartSessionForTesting
// already exists and already does exactly this: it makes Start() call StartNewGame() and it makes
// TryLoadMainMenuSceneOnInitialize() skip the main menu, so a run needs no input at all. Adding a second
// mechanism would duplicate a hook the project already has.
//
// THE SCENE IS NEVER SAVED. Scene reload is disabled for play mode in this project (EditorSettings has
// EnterPlayModeOptions = DisableSceneReload), so play mode runs the OPEN scene in whatever state it is in and
// the flip is visible to it without a save. The dirty flag it creates is cleared in memory instead, exactly as
// SceneDirtiness does for the Test Runner - saving the scene would commit test settings to the shipped Boot
// scene and re-serialise a very large file.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;

namespace Zombera.Editor.PlayTest
{
    /// <summary>Arms, aborts and reports play-test runs.</summary>
    public static partial class PlayTestHarness
    {
        // ---------------------------------------------------------------- SessionState keys
        // Public so PlayTestRecorder reads the same strings. These survive the play-mode domain reload, which
        // is the only reason a run can span it at all.

        public const string ArmedKey = "Zombera.PlayTest.Armed";
        public const string RunIdKey = "Zombera.PlayTest.RunId";
        public const string LabelKey = "Zombera.PlayTest.Label";
        public const string ArmedUtcKey = "Zombera.PlayTest.ArmedUtc";
        public const string SettleKey = "Zombera.PlayTest.SettleSeconds";
        public const string PerfTraceKey = "Zombera.PlayTest.PerfTrace";
        public const string DeepProfileKey = "Zombera.PlayTest.DeepProfile";

        /// <summary>
        ///     When set, a deep run records the hierarchy WITHOUT allocation callstacks.
        /// </summary>
        /// <remarks>
        ///     WHY THIS EXISTS. A normal deep capture of this project is TRUNCATED and then unusable:
        ///     measured 2026-10-01, capture.raw reached 560,676,270 bytes against the recorder's 512 MB ceiling,
        ///     the run reported binaryProfilerLogTruncated=true, and the dump job failed with
        ///     ProfilerDriver.LoadProfile refused. Allocation callstacks are the expensive part - the recorder's
        ///     own comment says so - and there is no ProfilerDriver.maxUsedMemory API in this build to raise the
        ///     ceiling, so the answer is to record less rather than store more.
        ///     A hierarchy-only capture still answers "which call dominated this frame", which is the question a
        ///     join stall poses; it forgoes per-sample allocation callstacks, which a join stall does not need.
        /// </remarks>
        public const string HierarchyOnlyKey = "Zombera.PlayTest.HierarchyOnlyCapture";

        /// <summary>
        ///     Seconds after join at which a hierarchy-only capture CLEARS the profiler and starts recording.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS NEEDED FOR A HAND-PLAYED SESSION. The capture used to start at join, so the join
        ///     transient was included - and that transient contains a single ~1100 ms frame whose DURATION eats
        ///     profiler buffer out of all proportion to its frame count. Measured: a 20 s capture from join
        ///     reached 550,731,988 bytes against the 512 MB ceiling and was truncated. Clearing a few seconds in
        ///     discards the transient (which is already understood and separately measured) and spends the WHOLE
        ///     buffer on the part that is actually being asked about - steady-state gameplay under real input.
        /// </remarks>
        public const string CaptureClearDelayKey = "Zombera.PlayTest.CaptureClearDelaySeconds";
        public const string UnCapKey = "Zombera.PlayTest.UnCapFrameRate";
        public const string LeaveInPlayKey = "Zombera.PlayTest.LeaveInPlayMode";
        public const string OriginalAutoStartKey = "Zombera.PlayTest.OriginalAutoStart";
        public const string OriginalPerfTraceKey = "Zombera.PlayTest.OriginalPerfTrace";
        public const string FlagRestoreKey = "Zombera.PlayTest.FlagRestoreNeeded";
        public const string CaptureStartedKey = "Zombera.PlayTest.CaptureStarted";
        public const string WriteErrorKey = "Zombera.PlayTest.WriteError";

        /// <summary>Name of a GameManager serialized bool this run overrides, or empty.</summary>
        public const string OverrideFieldKey = "Zombera.PlayTest.OverrideField";

        /// <summary>The value that field had before the run, so it can be put back.</summary>
        public const string OverrideOriginalKey = "Zombera.PlayTest.OverrideOriginal";

        /// <summary>The value the override field was SET to for this run.</summary>
        public const string OverrideValueKey = "Zombera.PlayTest.OverrideValue";

        private const string AutoStartField = "autoStartSessionForTesting";
        private const string PerfTraceField = "enablePerfTraceLogs";

        /// <summary>The scene the loop starts from. Build index 0, and the only scene it should run with open.</summary>
        public const string BootSceneName = "Boot";

        private const string BootScenePath = "Assets/00_Scenes/00_Game/Boot.unity";

        private const int DefaultSettleSeconds = 5;

        // ---------------------------------------------------------------- arm

        /// <summary>Arms a standard run: Boot -> join -> 5 s, no diagnostic overhead.</summary>
        public static string ArmBaseline() => ArmCore(null, DefaultSettleSeconds, false, false, false, false, null, false);

        /// <summary>
        ///     Arms a diagnostic run that writes a binary profiler capture with allocation callstacks and then
        ///     LEAVES the editor in play mode, so the capture can be opened in the Profiler window and the live
        ///     session inspected. Overhead is real, so its numbers are not comparable to a baseline run.
        /// </summary>
        public static string ArmDeepCapture() => ArmCore(null, DefaultSettleSeconds, false, true, false, true, null, false);

        /// <summary>
        ///     Arms a run with GameManager's per-scope PerfTrace logging on, which is what fills perf-scopes.txt.
        ///     Stage timings stay comparable; frame and counter numbers do not.
        /// </summary>
        public static string ArmPerfTrace() => ArmCore(null, DefaultSettleSeconds, true, false, false, false, null, false);

        /// <summary>
        ///     Arms a run with ONE GameManager serialized bool flipped for its duration, so a configuration
        ///     change can be A/B'd without editing and saving a scene.
        /// </summary>
        /// <remarks>
        ///     WHY THIS EXISTS. Boot.unity is 1.7 MB of hand-authored wiring and the harness already refuses to
        ///     save any scene, so the only safe way to test a flag is to flip it in memory for one run and put
        ///     it back. The alternative - editing the YAML on disk - would work, but it makes an experiment
        ///     indistinguishable from a decision, and a crashed run would leave it applied. The original value
        ///     is recorded in SessionState and restored on every exit path, exactly like autoStartSessionForTesting.
        /// </remarks>
        public static string ArmWithGameManagerFlag(string label, string fieldName, bool value) =>
            ArmCore(label, DefaultSettleSeconds, false, false, false, false, fieldName, value);

        /// <summary>
        ///     Arms one play-test run and returns immediately. The returned string is
        ///     <c>QUEUED runId=…</c> or <c>REFUSED: &lt;reason&gt;</c>.
        /// </summary>
        /// <param name="label">Short name for the run; becomes part of the run directory name.</param>
        /// <param name="settleSeconds">Length of the post-join sampling window.</param>
        /// <param name="perfTrace">Enable GameManager's per-scope PerfTrace logging for this run (adds overhead).</param>
        /// <param name="deepProfile">Write a binary profiler capture with allocation callstacks (adds overhead).</param>
        /// <param name="unCapFrameRate">Lift the frame-rate cap for the settle window so it measures cost.</param>
        /// <param name="leaveInPlayMode">Do not exit play mode when the run finishes, so it can be inspected.</param>
        public static string Arm(
            string label,
            int settleSeconds,
            bool perfTrace,
            bool deepProfile,
            bool unCapFrameRate,
            bool leaveInPlayMode) =>
            ArmCore(label, settleSeconds, perfTrace, deepProfile, unCapFrameRate, leaveInPlayMode, null, false);

        /// <summary>
        ///     Arms a deep run that captures the HIERARCHY ONLY, with no allocation callstacks, so the capture
        ///     stays under the size ceiling and can actually be loaded by the dump job. Use this instead of
        ///     ArmDeepCapture when the question is "what dominated this frame" rather than "what allocated".
        /// </summary>
        /// <remarks>
        ///     THE SETTLE WINDOW IS A PARAMETER because the two questions want different lengths. The join
        ///     transient needs only a few seconds; hunting for RECURRING hitches wants a long steady-state
        ///     sample, and a short window is mostly transient (measured: a 5 s window's p95 was 93-135 ms while a
        ///     20 s window's was 22 ms, because the join spike is a large fraction of the shorter one).
        /// </remarks>
        public static string ArmHierarchyCapture(string label = null, int settleSeconds = DefaultSettleSeconds) =>
            ArmCore(label, settleSeconds, false, true, false, true, null, false, hierarchyOnly: true);

        /// <summary>
        ///     Arms a hierarchy-only capture that CLEARS the profiler a few seconds after join and then records,
        ///     so the whole buffer is spent on steady-state gameplay rather than the join transient.
        /// </summary>
        /// <remarks>
        ///     FOR A HAND-PLAYED SESSION. Arm this, play, then call PlayTestHarness.Abort() and dump the run to get
        ///     profile-tree.txt. The first <paramref name="clearDelaySeconds" /> seconds after join are discarded
        ///     - see CaptureClearDelayKey for why.
        ///
        ///     THE WINDOW IS CAPPED BY THE CAPTURE CEILING, NOT BY CHOICE. Measured cost is 16-27 MB of capture
        ///     per second of gameplay, against the recorder's hard 512 MB ceiling, so only ~18 s can be held -
        ///     and a TRUNCATED capture is one ProfilerDriver.LoadProfile may refuse outright, which makes the
        ///     whole run worthless. 18 s with a 3 s skip leaves ~15 s of recorded gameplay. Measured example: a
        ///     6 s skip with a 40 s window still truncated at 559 MB, so the skip alone is not enough - the
        ///     window length is what has to fit.
        /// </remarks>
        public static string ArmGameplayCapture(string label = null, int settleSeconds = 18, int clearDelaySeconds = 3) =>
            ArmCore(
                label ?? "gameplay",
                settleSeconds,
                false,
                true,
                false,
                true,
                null,
                false,
                hierarchyOnly: true,
                captureClearDelaySeconds: clearDelaySeconds);

        private static string ArmCore(
            string label,
            int settleSeconds,
            bool perfTrace,
            bool deepProfile,
            bool unCapFrameRate,
            bool leaveInPlayMode,
            string overrideField,
            bool overrideValue,
            bool hierarchyOnly = false,
            int captureClearDelaySeconds = 0,
            string settleMarker = null,
            int settleMinSecondsAfterJoin = 0,
            int settleMarkerTimeoutSeconds = 0)
        {
            var refusal = ArmRefusalReason(out var manager);
            if (refusal != null)
                return "REFUSED: " + refusal;
            ClearGameSimRunFlags(); // a stopped game-sim run must not turn the next arm into one; ArmGameSim sets its flags after this returns

            var runLabel = string.IsNullOrWhiteSpace(label) ? "run" : label.Trim();
            var clampedSettle = Mathf.Clamp(settleSeconds, 1, 900);
            var capturedManager = manager;

            if (!EditorJobQueue.TryBegin(
                    "playtest: arm " + runLabel,
                    () => RunArmJob(
                        capturedManager, runLabel, clampedSettle, perfTrace, deepProfile, unCapFrameRate,
                        leaveInPlayMode, overrideField, overrideValue, hierarchyOnly, captureClearDelaySeconds,
                        settleMarker, settleMinSecondsAfterJoin, settleMarkerTimeoutSeconds),
                    out var queueError))
                return "REFUSED: could not queue the arm job (" + queueError + ")";

            return "QUEUED label=" + runLabel + " settle=" + clampedSettle + "s perfTrace=" + perfTrace +
                   " deepProfile=" + deepProfile + " unCapFrameRate=" + unCapFrameRate +
                   " leaveInPlayMode=" + leaveInPlayMode +
                   (string.IsNullOrEmpty(overrideField)
                       ? string.Empty
                       : " override=" + overrideField + "=" + overrideValue) +
                   " (the runId appears in artifacts/jobs/last-job.txt when the job runs, and the finished run " +
                   "lands in artifacts/playtest/<runId>/)";
        }

        /// <summary>
        ///     Every precondition that must hold before a run is armed. Returning a reason is the only correct
        ///     outcome for all of them: entering play mode from an unexpected editor state produces a
        ///     measurement that looks fine and means nothing.
        /// </summary>
        private static string ArmRefusalReason(out GameManager manager)
        {
            manager = null;

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "Unity is compiling or updating; retry once it is idle.";

            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "play mode is already active or starting.";

            if (EditorJobQueue.IsRunning)
                return "editor job '" + EditorJobQueue.RunningJobName + "' is running; it would dominate the frames.";

            if (SessionState.GetBool(ArmedKey, false))
                return "a run is already armed. Abort it or let it finish.";

            if (SessionState.GetBool(FlagRestoreKey, false))
                return "a previous run was never finalised. Call RestoreFlags() first.";

            manager = ResolveGameManager(out var count);
            if (manager == null)
                return "no GameManager in the open scene(s); open " + BootScenePath + " first.";

            if (count > 1)
                return "found " + count + " GameManagers in the open scenes; close all but " + BootSceneName + ".";

            var active = SceneManager.GetActiveScene();
            if (active.IsValid() && !string.Equals(active.name, BootSceneName, StringComparison.OrdinalIgnoreCase))
                return "the active scene is '" + active.name + "', not " + BootSceneName +
                       ". Scene reload is disabled, so play mode runs whatever is open - open " + BootScenePath +
                       " (Single) first.";

            return null;
        }

        /// <summary>The arm job. Runs on EditorApplication.update with no MCP request in flight.</summary>
        private static EditorJobResult RunArmJob(
            GameManager manager,
            string label,
            int settleSeconds,
            bool perfTrace,
            bool deepProfile,
            bool unCapFrameRate,
            bool leaveInPlayMode,
            string overrideField,
            bool overrideValue,
            bool hierarchyOnly,
            int captureClearDelaySeconds,
            string settleMarker,
            int settleMinSecondsAfterJoin,
            int settleMarkerTimeoutSeconds)
        {
            if (manager == null)
                return EditorJobResult.Failure("the GameManager resolved at arm time is gone.");

            var observedAutoStart = GetBool(manager, AutoStartField, out var readError);
            if (readError != null)
                return EditorJobResult.Failure(readError);

            var observedPerfTrace = GetBool(manager, PerfTraceField, out var perfReadError);
            if (perfReadError != null)
                return EditorJobResult.Failure(perfReadError);

            // The value to RESTORE is false, because false is what Boot.unity authors. If we observed true here,
            // a previous run leaked the flag, and restoring to the observed value would adopt the leak as the
            // new baseline so it could never be turned off again. The observed value is recorded in the manifest
            // instead, so a leak stays visible.
            var previousRunLeaked = observedAutoStart;
            const bool originalAutoStart = false;

            if (!SetBool(manager, AutoStartField, true, out var writeError))
                return EditorJobResult.Failure(writeError);

            if (perfTrace && !SetBool(manager, PerfTraceField, true, out var perfWriteError))
                return EditorJobResult.Failure(perfWriteError);

            // A previously loaded profiler capture STAYS RESIDENT in the ProfilerDriver. Measured: a run armed
            // straight after PlayTestProfilerDump had loaded a 555 MB capture started with ~1.3 GB more
            // allocated memory (18,409 MB used vs 16,700-16,800 MB on clean runs) and came out ~1.3 s SLOWER
            // than baseline - so a diagnostic silently contaminated the measurement that followed it. Clearing
            // the frames costs nothing and removes the whole class of problem.
            var profilerFramesCleared = ClearResidentProfilerFrames();

            // The A/B override, applied last so a failure above cannot leave it half-applied.
            var overrideOriginal = false;
            var overrideApplied = false;
            if (!string.IsNullOrEmpty(overrideField))
            {
                if (string.Equals(overrideField, AutoStartField, StringComparison.Ordinal))
                    return EditorJobResult.Failure("override field '" + overrideField +
                                                   "' is managed by the harness itself.");

                overrideOriginal = GetBool(manager, overrideField, out var overrideReadError);
                if (overrideReadError != null)
                    return EditorJobResult.Failure(overrideReadError);

                if (!SetBool(manager, overrideField, overrideValue, out var overrideWriteError))
                    return EditorJobResult.Failure(overrideWriteError);

                overrideApplied = true;
            }

            // The flip dirtied the scene. Clearing the flag in memory is the only sanctioned response; saving
            // would commit test settings into the shipped Boot scene.
            var dirtyCleared = SceneDirtiness.ClearAll();

            var runId = PlayTestReportWriter.BuildRunId(label);
            var armedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var editorLogPath = ResolveEditorLogPath();
            var editorLogOffset = FileLength(editorLogPath);

            PrepareSettleGate(settleMarker, settleMinSecondsAfterJoin, settleMarkerTimeoutSeconds);

            WriteManifest(
                runId,
                label,
                armedUtc,
                settleSeconds,
                perfTrace,
                deepProfile,
                unCapFrameRate,
                leaveInPlayMode,
                overrideApplied ? overrideField : string.Empty,
                overrideValue,
                originalAutoStart,
                editorLogOffset,
                editorLogPath);

            SessionState.SetBool(ArmedKey, true);
            SessionState.SetString(RunIdKey, runId);
            SessionState.SetString(LabelKey, label);
            SessionState.SetString(ArmedUtcKey, armedUtc);
            SessionState.SetInt(SettleKey, settleSeconds);
            SessionState.SetBool(PerfTraceKey, perfTrace);
            SessionState.SetBool(DeepProfileKey, deepProfile);
            SessionState.SetBool(HierarchyOnlyKey, hierarchyOnly);
            SessionState.SetInt(CaptureClearDelayKey, Mathf.Max(0, captureClearDelaySeconds));
            SessionState.SetBool(UnCapKey, unCapFrameRate);
            SessionState.SetBool(LeaveInPlayKey, leaveInPlayMode);
            SessionState.SetBool(CaptureStartedKey, false);
            SessionState.SetString(OverrideFieldKey, overrideApplied ? overrideField : string.Empty);
            SessionState.SetBool(OverrideOriginalKey, overrideOriginal);
            SessionState.SetBool(OverrideValueKey, overrideValue);
            SessionState.SetBool(OriginalAutoStartKey, originalAutoStart);
            SessionState.SetBool(OriginalPerfTraceKey, observedPerfTrace);
            SessionState.SetString(WriteErrorKey, string.Empty);

            var details = "runId=" + runId +
                          " originalAutoStart=" + observedAutoStart +
                          (previousRunLeaked
                              ? " (WARNING: already true at arm time - a previous run did not restore it)"
                              : string.Empty) +
                          (overrideApplied
                              ? " override=" + overrideField + ":" + overrideOriginal + "->" + overrideValue
                              : string.Empty) +
                          " dirtyFlagsCleared=" + dirtyCleared +
                          " profilerFramesCleared=" + profilerFramesCleared +
                          " editorLogOffsetBytes=" + editorLogOffset +
                          " -> entering play mode.";

            // Last action: the transition happens on a later editor frame, after this job has returned and its
            // status file has been written.
            EditorApplication.isPlaying = true;
            return EditorJobResult.Success(details);
        }

        /// <summary>
        ///     Drops any profiler data a previous run or profile dump left in memory, and returns how many frames
        ///     were resident. Never throws: a measurement must not fail because a cleanup did.
        /// </summary>
        private static int ClearResidentProfilerFrames()
        {
            try
            {
                var first = UnityEditorInternal.ProfilerDriver.firstFrameIndex;
                var last = UnityEditorInternal.ProfilerDriver.lastFrameIndex;
                var resident = last >= first && first >= 0 ? last - first + 1 : 0;

                if (resident > 0)
                    UnityEditorInternal.ProfilerDriver.ClearAllFrames();

                return resident;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static void WriteManifest(
            string runId,
            string label,
            string armedUtc,
            int settleSeconds,
            bool perfTrace,
            bool deepProfile,
            bool unCapFrameRate,
            bool leaveInPlayMode,
            string overrideField,
            bool overrideValue,
            bool originalAutoStart,
            long editorLogOffset,
            string editorLogPath)
        {
            var manifestReport = new PlayTestRunReport
            {
                runId = runId,
                label = label,
                timestamps = new PlayTestTimestamps { armedUtc = armedUtc },
                confounds = PlayTestFrameSampler.CaptureConfounds(unCapFrameRate),
                options = new PlayTestOptionsBlock
                {
                    settleSeconds = settleSeconds,
                    settleFrom = "playing",
                    perfTrace = perfTrace,
                    deepProfile = deepProfile,
                    unCapFrameRate = unCapFrameRate,
                    leaveInPlayMode = leaveInPlayMode,
                    gameManagerOverride = overrideField ?? string.Empty,
                    gameManagerOverrideValue = overrideValue
                }
            };

            ApplySettleGateManifestOptions(manifestReport.options);

            PlayTestReportWriter.EnsureRunDirectory(runId);
            PlayTestReportWriter.WriteRunFile(
                runId,
                "manifest.txt",
                PlayTestReportWriter.FormatManifest(
                    manifestReport, originalAutoStart, editorLogOffset, editorLogPath));
        }

        // ---------------------------------------------------------------- abort, status, restore

        /// <summary>Ends an armed run immediately: exits play mode and clears the armed state.</summary>
        public static string Abort()
        {
            var armed = SessionState.GetBool(ArmedKey, false);
            SessionState.SetBool(ArmedKey, false);

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.ExitPlaymode();
                return "ABORTED: play mode exit requested (wasArmed=" + armed + ").";
            }

            if (EditorJobQueue.IsRunning)
                EditorJobQueue.ForceReset("play-test abort");

            return "ABORTED: nothing was playing (wasArmed=" + armed + ").";
        }

        /// <summary>Where the loop is right now, plus the last completed run. Cheap; safe to call any time.</summary>
        public static string Status()
        {
            var builder = new System.Text.StringBuilder();
            builder.Append("armed=").Append(SessionState.GetBool(ArmedKey, false))
                .Append(" isPlaying=").Append(EditorApplication.isPlaying)
                .Append(" compiling=").Append(EditorApplication.isCompiling)
                .Append(" jobRunning=").Append(EditorJobQueue.IsRunning)
                .Append(" restorePending=").Append(SessionState.GetBool(FlagRestoreKey, false))
                .Append(" leaveInPlayMode=").Append(SessionState.GetBool(LeaveInPlayKey, false))
                .Append(" runId=").Append(SessionState.GetString(RunIdKey, "<none>"))
                .Append(" latest=").Append(ReadLatest());

            var manager = ResolveGameManager(out var count);
            builder.Append(" gameManagers=").Append(count);
            if (manager != null)
                builder.Append(" autoStart=").Append(GetBool(manager, AutoStartField, out _));

            return builder.ToString();
        }

        /// <summary>Public safety net: restores the flags a run changed and clears the dirty flags in memory.</summary>
        public static string RestoreFlags()
        {
            var lines = RestoreFlagsInternal("manual restore");
            lines.Add("dirtyFlagsCleared=" + SceneDirtiness.ClearForTests("playtest: manual restore"));
            SessionState.EraseBool(ArmedKey);
            SessionState.EraseBool(FlagRestoreKey);
            SessionState.EraseString(OverrideFieldKey);
            return string.Join("; ", lines);
        }

        /// <summary>
        ///     Puts GameManager's test flags back the way they were found and returns one line per flag. Called
        ///     by the recorder after play mode exits, in the new domain, with everything read from SessionState.
        /// </summary>
        internal static List<string> RestoreFlagsInternal(string phase)
        {
            var lines = new List<string> { "restorePhase=" + phase };

            var manager = ResolveGameManager(out var count);
            if (manager == null)
            {
                lines.Add("flagRestore=SKIPPED (no GameManager in the " + count + " open scene(s))");
                return lines;
            }

            var originalAutoStart = SessionState.GetBool(OriginalAutoStartKey, false);
            lines.Add(RestoreBool(manager, AutoStartField, originalAutoStart, "autoStartSessionForTesting"));

            if (SessionState.GetBool(PerfTraceKey, false))
            {
                var originalPerfTrace = SessionState.GetBool(OriginalPerfTraceKey, false);
                lines.Add(RestoreBool(manager, PerfTraceField, originalPerfTrace, "enablePerfTraceLogs"));
            }

            var overrideField = SessionState.GetString(OverrideFieldKey, string.Empty);
            if (!string.IsNullOrEmpty(overrideField))
            {
                lines.Add(RestoreBool(
                    manager, overrideField, SessionState.GetBool(OverrideOriginalKey, false),
                    "override:" + overrideField));
            }

            return lines;
        }

        private static string RestoreBool(GameManager manager, string field, bool value, string displayName)
        {
            var current = GetBool(manager, field, out var readError);
            if (readError != null)
                return displayName + "=UNREADABLE (" + readError + ")";

            if (current == value)
                return displayName + "=" + value + " (already correct)";

            return SetBool(manager, field, value, out var writeError)
                ? displayName + "=" + value + " (restored from " + current + ")"
                : displayName + "=RESTORE FAILED (" + writeError + ")";
        }

        // ---------------------------------------------------------------- self check

        /// <summary>
        ///     Exercises the parts of the harness that do not need play mode: the counter table, stage-line
        ///     parsing, message-shape folding, run-id sanitising and the JSON round trip. Writes
        ///     artifacts/playtest/selfcheck.txt.
        /// </summary>
        public static string SelfCheck()
        {
            var lines = new List<string>();
            var failures = 0;

            failures += CheckCounterTable(lines);
            failures += CheckStageParsing(lines);
            failures += CheckPerfScopeParsing(lines);
            failures += CheckShapeFolding(lines);
            failures += CheckJsonRoundTrip(lines);

            lines.Insert(0, "failures=" + failures);
            lines.Insert(1, "runIdSample=" + PlayTestReportWriter.BuildRunId("Baseline Run #1"));
            lines.Insert(2, string.Empty);

            var text = string.Join(System.Environment.NewLine, lines) + System.Environment.NewLine;
            var path = Path.Combine(PlayTestReportWriter.PlayTestRoot, "selfcheck.txt");
            try
            {
                Directory.CreateDirectory(PlayTestReportWriter.PlayTestRoot);
                File.WriteAllText(path, text);
            }
            catch (Exception exception)
            {
                return "SelfCheck could not write " + path + ": " + exception.Message;
            }

            return "SelfCheck failures=" + failures + " -> " + path;
        }

        private static int CheckCounterTable(List<string> lines)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var failures = 0;

            for (var i = 0; i < PlayTestCounters.Count; i++)
            {
                var spec = PlayTestCounters.All[i];
                if (string.IsNullOrWhiteSpace(spec.Key) || string.IsNullOrWhiteSpace(spec.Name))
                {
                    lines.Add("FAIL counter[" + i + "] has an empty key or name");
                    failures++;
                    continue;
                }

                if (!seen.Add(spec.Key))
                {
                    lines.Add("FAIL duplicate counter key '" + spec.Key + "'");
                    failures++;
                }
            }

            lines.Add("counterTable=" + PlayTestCounters.Count + " entries, " + seen.Count + " distinct keys");
            return failures;
        }

        private static int CheckStageParsing(List<string> lines)
        {
            var failures = 0;

            failures += ExpectStage(
                lines,
                "[GameManager] Loading stage 'Players' completed in 7.40s. provisionalPlayer=False",
                "Players", false, 7.40d);
            failures += ExpectStage(
                lines,
                "[GameManager] Loading stage 'Nav Mesh' completed in 0.15s.",
                "Nav Mesh", false, 0.15d);
            failures += ExpectStage(
                lines,
                "[GameManager] Loading stage 'Zombies' timed out in 12.00s. zombieManager=missing",
                "Zombies", true, 12.00d);

            if (PlayTestCapture.TryParseStage("not a stage line", out _, out _, out _, out _))
            {
                lines.Add("FAIL a non-stage line parsed as a stage");
                failures++;
            }

            lines.Add("stageParsing=3 accepted, 1 rejected");
            return failures;
        }

        private static int ExpectStage(
            List<string> lines,
            string message,
            string expectedLabel,
            bool expectedTimedOut,
            double expectedSeconds)
        {
            if (!PlayTestCapture.TryParseStage(
                    message, out var label, out var timedOut, out var seconds, out _))
            {
                lines.Add("FAIL could not parse: " + message);
                return 1;
            }

            if (!string.Equals(label, expectedLabel, StringComparison.Ordinal) ||
                timedOut != expectedTimedOut ||
                Math.Abs(seconds - expectedSeconds) > 0.001d)
            {
                lines.Add("FAIL parsed '" + label + "' timedOut=" + timedOut + " seconds=" + seconds +
                          " from: " + message);
                return 1;
            }

            return 0;
        }

        private static int CheckPerfScopeParsing(List<string> lines)
        {
            var failures = 0;

            failures += ExpectScope(
                lines,
                "[PerfTrace] WorldSession: Refresh registries took 12.3 ms",
                "WorldSession: Refresh registries",
                12.3d);

            // Comma decimal: PerfTrace formats with {ms:0.0} against the current culture, so this is the shape
            // the line takes on a comma-decimal locale and an invariant parse would silently drop it.
            failures += ExpectScope(
                lines,
                "[PerfTrace] WorldSession: WorldManager.InitializeWorld took 1841,7 ms",
                "WorldSession: WorldManager.InitializeWorld",
                1841.7d);

            if (PlayTestCapture.TryParsePerfScope("[GameManager] not a scope", out _, out _))
            {
                lines.Add("FAIL a non-scope line parsed as a PerfTrace scope");
                failures++;
            }

            lines.Add("perfScopeParsing=2 accepted, 1 rejected");
            return failures;
        }

        private static int ExpectScope(
            List<string> lines,
            string message,
            string expectedLabel,
            double expectedMs)
        {
            if (!PlayTestCapture.TryParsePerfScope(message, out var label, out var milliseconds))
            {
                lines.Add("FAIL could not parse scope: " + message);
                return 1;
            }

            if (!string.Equals(label, expectedLabel, StringComparison.Ordinal) ||
                Math.Abs(milliseconds - expectedMs) > 0.001d)
            {
                lines.Add("FAIL parsed scope '" + label + "' ms=" + milliseconds + " from: " + message);
                return 1;
            }

            return 0;
        }

        private static int CheckShapeFolding(List<string> lines)        {
            var failures = 0;
            failures += ExpectShape(
                lines,
                "NavMesh tile (3, 7) build failed",
                "NavMesh tile (");
            failures += ExpectShape(
                lines,
                "TerrainCollider: MeshCollider is not supported on terrain at the moment.",
                "TerrainCollider: MeshCollider is not supported on terrain at the moment.");

            lines.Add("shapeFolding=2 checked");
            return failures;
        }

        private static int ExpectShape(List<string> lines, string message, string expectedPrefix)
        {
            var shape = PlayTestCapture.ShapeOf(message);
            if (!shape.StartsWith(expectedPrefix, StringComparison.Ordinal))
            {
                lines.Add("FAIL shape '" + shape + "' does not start with '" + expectedPrefix + "'");
                return 1;
            }

            return 0;
        }

        private static int CheckJsonRoundTrip(List<string> lines)
        {
            var report = new PlayTestRunReport
            {
                runId = "selftest",
                label = "selfcheck",
                outcome = "joined+settled",
                joinedMs = 12345L,
                timestamps = new PlayTestTimestamps { armedUtc = "x" },
                stages = new List<PlayTestStageEntry>
                {
                    new() { name = "Players", seen = true, ms = 7.4d }
                },
                counters = new List<PlayTestCounterBlock>
                {
                    new() { key = "drawCalls", unit = "count", available = true, p95 = 42d }
                },
                confounds = new PlayTestConfoundBlock { openScenes = new List<string> { "Boot" } },
                options = new PlayTestOptionsBlock()
            };

            try
            {
                var json = JsonUtility.ToJson(report, true);
                var back = JsonUtility.FromJson<PlayTestRunReport>(json);
                if (back == null || back.joinedMs != 12345L ||
                    back.stages == null || back.stages.Count != 1 ||
                    back.counters == null || back.counters.Count != 1)
                {
                    lines.Add("FAIL run.json did not survive a JsonUtility round trip");
                    return 1;
                }

                lines.Add("jsonRoundTrip=ok bytes=" + json.Length);
                return 0;
            }
            catch (Exception exception)
            {
                lines.Add("FAIL json round trip threw: " + exception.Message);
                return 1;
            }
        }

        // ---------------------------------------------------------------- helpers

        private static GameManager ResolveGameManager(out int count)
        {
            var all = UnityEngine.Object.FindObjectsByType<GameManager>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            count = all.Length;
            if (count == 0)
                return null;

            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] != null &&
                    string.Equals(
                        all[i].gameObject.scene.name, BootSceneName, StringComparison.OrdinalIgnoreCase))
                    return all[i];
            }

            return all[0];
        }

        private static bool GetBool(GameManager manager, string field, out string error)
        {
            error = null;
            var property = new SerializedObject(manager).FindProperty(field);
            if (property == null)
            {
                error = "serialized field '" + field + "' not found on GameManager";
                return false;
            }

            return property.boolValue;
        }

        private static bool SetBool(GameManager manager, string field, bool value, out string error)
        {
            error = null;
            var serialized = new SerializedObject(manager);
            var property = serialized.FindProperty(field);
            if (property == null)
            {
                error = "serialized field '" + field + "' not found on GameManager";
                return false;
            }

            property.boolValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        private static string ResolveEditorLogPath()
        {
            var local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrEmpty(local)
                ? string.Empty
                : Path.Combine(local, "Unity", "Editor", "Editor.log");
        }

        private static long FileLength(string path)
        {
            try
            {
                return !string.IsNullOrEmpty(path) && File.Exists(path) ? new FileInfo(path).Length : -1L;
            }
            catch (Exception)
            {
                return -1L;
            }
        }

        private static string ReadLatest()
        {
            try
            {
                var path = PlayTestReportWriter.LatestPath;
                if (!File.Exists(path))
                    return "<none>";

                var lines = File.ReadAllLines(path);
                return lines.Length == 0 ? "<empty>" : lines[0];
            }
            catch (Exception)
            {
                return "<unreadable>";
            }
        }

        // ---------------------------------------------------------------- menu

        [MenuItem("Tools/World/Play Test \u2014 Arm (Boot \u2192 World, 5s)", priority = 95)]
        private static void MenuArm()
        {
            var result = ArmBaseline();
            if (result.StartsWith("REFUSED", StringComparison.Ordinal))
                Debug.LogError("[PlayTestHarness] " + result);
            else
                Debug.Log("[PlayTestHarness] " + result);
        }

        [MenuItem("Tools/World/Play Test \u2014 Arm Deep Capture (stays in play mode)", priority = 94)]
        private static void MenuArmDeep() => Debug.Log("[PlayTestHarness] " + ArmDeepCapture());

        [MenuItem("Tools/World/Play Test \u2014 Arm With PerfTrace", priority = 93)]
        private static void MenuArmPerfTrace() => Debug.Log("[PlayTestHarness] " + ArmPerfTrace());

        [MenuItem("Tools/World/Play Test \u2014 Arm Without Loading Scene (A/B)", priority = 92)]
        private static void MenuArmNoLoadingScene() =>
            Debug.Log("[PlayTestHarness] " + ArmWithGameManagerFlag("no-loading-scene", "useIntermediateLoadingScene", false));

        [MenuItem("Tools/World/Play Test \u2014 Abort", priority = 96)]
        private static void MenuAbort() => Debug.Log("[PlayTestHarness] " + Abort());

        [MenuItem("Tools/World/Play Test \u2014 Restore Flags", priority = 97)]
        private static void MenuRestore() => Debug.Log("[PlayTestHarness] " + RestoreFlags());

        [MenuItem("Tools/World/Play Test \u2014 Self Check", priority = 98)]
        private static void MenuSelfCheck() => Debug.Log("[PlayTestHarness] " + SelfCheck());

        [MenuItem("Tools/World/Play Test \u2014 Show Status", priority = 99)]
        private static void MenuStatus() => Debug.Log("[PlayTestHarness] " + Status());

        [MenuItem("Tools/World/Play Test \u2014 Reveal Runs Folder", priority = 100)]
        private static void MenuReveal()
        {
            Directory.CreateDirectory(PlayTestReportWriter.PlayTestRoot);
            EditorUtility.RevealInFinder(PlayTestReportWriter.PlayTestRoot);
        }
    }
}
#endif
