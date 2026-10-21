#if UNITY_EDITOR
// WorldPipelineFullRun.cs
// ONE queued job that runs the WHOLE registry, contiguous, so "where does the pipeline fail" and
// "which stage costs what" both land in artifacts/jobs/last-job.txt - which an agent reads with
// local file tools instead of polling Unity.
//
// WHY CONTIGUOUS AND NOT THE PREREQUISITE CLOSURE.
// The StreetDressing stages (registry 38-44, including GenerateParkedCars at 44) declare no
// dependents: nothing lists them in HardPrerequisites. So every closure-based path -
// WorldBuildStageReplay.TryResolvePlan, and the Coast loop's prerequisitesOnly:true calls - skips
// them BY DESIGN, which is why no artifact in this repo has ever measured them. Only a contiguous
// registry range (onlyStages == null) runs them, so prerequisitesOnly is false here and must stay
// false. The City block (33-37) and Finalize (45-47) are unmeasured for the same reason.
//
// WHY SYNCHRONOUS. This job is the COST TRUTH. CityPipelineRunnerWindow.TryPumpCoroutineSynchronously
// drains the routine on a blocked main thread, so the stopwatch inside RunRegistryStagesCore measures
// generation with zero editor repaint interleaved. The async twin (StartFullRunAsync) is the
// Profiler-friendly, editor-responsive path, and it also interleaves repaints - so comparing the two
// for the same range is what separates "the generator is slow" from "the views are repainting
// thousands of freshly instantiated props".
//
// The queueing, delay, one-at-a-time rule, console capture and status file all live in
// EditorJobQueue. See it for why the run must never happen inside the MCP call itself.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Queued, non-blocking trigger for a full contiguous world-build pipeline run.</summary>
    public static class WorldPipelineFullRun
    {
        /// <summary>True full pipeline: every registry stage, Finalize included.</summary>
        public const WorldBuildStageId DefaultLastStage = WorldBuildStageId.ValidateAndPublish;

        /// <summary>
        ///     Last stage of the StreetDressing block - the cheaper range that still covers every stage
        ///     no artifact has measured, without the publish gate.
        /// </summary>
        public const WorldBuildStageId ContentEndStage = WorldBuildStageId.GenerateParkedCars;

        /// <summary>Reference seed. Seed 1 is the only seed verified to complete a full Large build.</summary>
        public const int RunSeed = WorldBuilderHubPipelineRunner.HydrologyLoopCampaignWorldSeed;

        /// <summary>
        ///     Generous bound. The deadline is only checked at yield boundaries, so this cannot interrupt a
        ///     long single stage - it exists to stop a genuine wedge from running unbounded.
        /// </summary>
        public const float RunTimeoutSeconds = 2400f;

        private const string MenuRoot = "Tools/World/Full Pipeline \u2014 ";
        private const string ArtifactRelativeDir = "artifacts/world-pipeline";
        private const string ProgressFileName = "progress.txt";

        /// <summary>Absolute path of the live progress file written while a run is in flight.</summary>
        public static string ProgressPath => Path.Combine(ProjectRoot, ArtifactRelativeDir, ProgressFileName);

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        // ---------------------------------------------------------------- MCP entry points

        /// <summary>
        ///     Queues Reset -> ValidateAndPublish (Large, seed 1, full fidelity, CONTIGUOUS) and returns
        ///     immediately, so the MCP client cannot time out and re-queue the call.
        /// </summary>
        public static string QueueFullRun() => QueueRangeRun(DefaultLastStage);

        /// <summary>
        ///     Queues Reset -> GenerateParkedCars: every unmeasured stage, no publish gate. Use it to
        ///     separate "the content built fine" from "the publish gate complains".
        /// </summary>
        public static string QueueContentRun() => QueueRangeRun(ContentEndStage);

        /// <summary>
        ///     Queues the run and returns a status string. No <c>out</c> parameter, so the reflection tool
        ///     can marshal it - the same reason <c>CoastIterationLoop.QueueFullStep</c> exists.
        /// </summary>
        private static string QueueRangeRun(WorldBuildStageId last)
        {
            var label = "world pipeline full run \u2192 " + last;
            if (EditorJobQueue.TryBegin(label, () => RunRangeJob(last), out var error))
                return "QUEUED '" + label + "' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        /// <summary>
        ///     Starts the same range on the editor update loop. Returns immediately and keeps the editor
        ///     responsive, which is what makes the run observable in the Unity Profiler: the synchronous
        ///     path blocks the main thread into a single frame, where per-stage attribution is impossible.
        /// </summary>
        public static string StartFullRunAsync() => StartRangeAsync(DefaultLastStage);

        /// <summary>Async twin of <see cref="QueueContentRun"/>.</summary>
        public static string StartContentRunAsync() => StartRangeAsync(ContentEndStage);

        /// <summary>
        ///     Queues Reset -> TrimForQuickplay: build the whole world, then delete everything outside the
        ///     city the player will spawn in.
        ///
        ///     THIS ENTRY POINT IS REQUIRED, not a convenience. RunRange filters stages by BYTE VALUE
        ///     (`if (value &lt; from || value &gt; to) continue;`), and every other caller stops at
        ///     ValidateAndPublish (41). TrimForQuickplay is 48, so the ordinary full run SKIPS it even though
        ///     it is registered last. It is reachable only by naming it as the target, because the hub path
        ///     resolves the range by registry INDEX instead - and the trim is the final registry entry.
        ///
        ///     It also arms the run's one-shot trim request. Without that the stage would register, no-op
        ///     with "Skipped (Trim for Quickplay disabled)", and the run would look successful while doing
        ///     nothing at all.
        /// </summary>
        public static string QueueQuickplayTrimRun()
        {
            CityPipelineRunnerWindow.RequestQuickplayTrim();
            return QueueRangeRun(WorldBuildStageId.TrimForQuickplay);
        }

        private static string StartRangeAsync(WorldBuildStageId last)
        {
            HubWorldBuildProgress.RecordTo(ProgressPath);
            if (WorldBuilderHubPipelineRunner.StartUpToStageAsync(last, out var error, useFastIteration: false))
                return "ASYNC STARTED \u2192 " + last + " | progress: " + ProgressPath +
                       " | report: " + WorldBuilderHubPerfReportWriter.LatestReportPath;

            HubWorldBuildProgress.StopRecording();
            return "REFUSED: " + error;
        }

        /// <summary>
        ///     Disarms the progress recorder after an async run. The async pump has no completion hook here,
        ///     so recording stays armed until this is called or the next job starts.
        /// </summary>
        public static string StopAsyncRecording()
        {
            HubWorldBuildProgress.StopRecording();
            return "progress recording stopped; file: " + ProgressPath;
        }

        // ---------------------------------------------------------------- the job

        private static EditorJobResult RunRangeJob(WorldBuildStageId last)
        {
            var startedUtc = DateTime.UtcNow;
            var startedUnixMs = new DateTimeOffset(startedUtc).ToUnixTimeMilliseconds();
            var ok = false;
            string error = null;
            var stageLog = string.Empty;

            HubWorldBuildProgress.RecordTo(ProgressPath);
            try
            {
                ok = RunRange(last, out error, out stageLog);
            }
            catch (Exception exception)
            {
                ok = false;
                error = exception.GetType().Name + ": " + exception.Message;
            }
            finally
            {
                HubWorldBuildProgress.StopRecording();
            }

            var details = BuildDetails(last, ok, error, stageLog, startedUnixMs, startedUtc);
            return ok
                ? EditorJobResult.Success(details)
                : EditorJobResult.Failure(error ?? "pipeline failed", details);
        }

        /// <summary>
        ///     Runs the contiguous range, keeping the window alive until after the stage log is read - the
        ///     hydrology runner destroys its window in a finally, so its per-stage log is only reachable on
        ///     the failure path, where it is folded into the error string.
        /// </summary>
        private static bool RunRange(WorldBuildStageId last, out string error, out string stageLog)
        {
            error = null;
            stageLog = string.Empty;

            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                error = "CityPrefabRoadNetworkBuilder not found in the open scene(s). Open World_Gen first.";
                return false;
            }

            var window = ScriptableObject.CreateInstance<CityPipelineRunnerWindow>();
            try
            {
                window.SetBuilder(builder);
                // Large + seed 1 + Fast Iteration off: the same world LiveWorldContext and the Coast loop
                // build, so these numbers are comparable with the existing artifacts.
                window.ApplyHydrologyLoopConfiguration(RunSeed, fixedRegionSeedOverride: null);
                window.DisableFastIterationMode();

                if (window.EditorMapTier != WorldMapSizeTier.Large)
                {
                    error = "Refused: map tier must be Large, was " + window.EditorMapTier;
                    return false;
                }

                var runOk = window.TryRunPipelineStageRangeSynchronously(
                    WorldBuildStageId.ResetGeneratedWorld,
                    last,
                    out error,
                    RunTimeoutSeconds,
                    // MUST stay false: closure mode skips the whole StreetDressing block.
                    prerequisitesOnly: false);

                stageLog = window.GetLastPipelineStageLog();
                return runOk;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        // ---------------------------------------------------------------- the report

        private static string BuildDetails(
            WorldBuildStageId last,
            bool ok,
            string error,
            string stageLog,
            long startedUnixMs,
            DateTime startedUtc)
        {
            var builder = new StringBuilder();
            builder.AppendLine("range=" + WorldBuildStageId.ResetGeneratedWorld + ".." + last);
            builder.AppendLine("contiguous=true prerequisitesOnly=false");
            builder.AppendLine("seed=" + RunSeed.ToString(CultureInfo.InvariantCulture) +
                               " tier=" + WorldMapSizeTierDefaults.Default +
                               " fastIteration=false");
            builder.AppendLine("ok=" + (ok ? "true" : "false"));
            builder.AppendLine("startedUtc=" + startedUtc.ToString("o", CultureInfo.InvariantCulture));
            builder.AppendLine("finishedUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            builder.AppendLine("error=" + (error ?? string.Empty));
            builder.AppendLine("consoleProblems=see " + EditorJobQueue.StatusPath);
            builder.AppendLine("progressFile=" + ProgressPath);
            builder.AppendLine("--- live stage log (every stage that ran, in order) ---");
            builder.AppendLine(string.IsNullOrEmpty(stageLog) ? "(empty)" : stageLog);
            builder.AppendLine("--- hub perf report ---");
            AppendPerfReport(builder, startedUnixMs);
            return builder.ToString();
        }

        /// <summary>
        ///     The perf report is only REWRITTEN on a run that reached its end stage, so a failed run must
        ///     say the block is stale rather than presenting a previous run's timings as this run's - the
        ///     same rule CoastIterationLoop applies.
        /// </summary>
        private static void AppendPerfReport(StringBuilder builder, long startedUnixMs)
        {
            if (!WorldBuilderHubPerfReportWriter.TryReadLatest(out var report))
            {
                builder.AppendLine("(no perf report)");
                return;
            }

            var completedUtc = DateTimeOffset.FromUnixTimeMilliseconds(report.completedUnixMs).UtcDateTime;
            if (report.completedUnixMs < startedUnixMs)
            {
                builder.AppendLine("STALE - this run did not reach its end stage, so these are the timings of");
                builder.AppendLine("the last run that did (" +
                                  completedUtc.ToString("o", CultureInfo.InvariantCulture) +
                                  "). Live per-stage lines are in the stage log above.");
            }

            builder.AppendLine("totalMs=" + report.totalMs + " stageCount=" + report.stageCount +
                               " lastStage=" + report.lastStage +
                               " completedUtc=" + completedUtc.ToString("o", CultureInfo.InvariantCulture));
            var stages = report.stages;
            for (var i = 0; i < stages.Length; i++)
                builder.AppendLine("  " + stages[i].stageId + "=" + stages[i].durationMs + "ms");
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuRoot + "Run To End (contiguous, Large, seed 1)", priority = 70)]
        private static void MenuRunFull()
        {
            if (EditorJobQueue.TryBegin(
                    "world pipeline full run \u2192 " + DefaultLastStage,
                    () => RunRangeJob(DefaultLastStage),
                    out var error))
                return;

            Debug.LogError("[WorldPipelineFullRun] " + error);
        }

        [MenuItem(MenuRoot + "Run To Parked Cars (contiguous, Large, seed 1)", priority = 71)]
        private static void MenuRunContent()
        {
            if (EditorJobQueue.TryBegin(
                    "world pipeline content run \u2192 " + ContentEndStage,
                    () => RunRangeJob(ContentEndStage),
                    out var error))
                return;

            Debug.LogError("[WorldPipelineFullRun] " + error);
        }
    }
}
#endif
