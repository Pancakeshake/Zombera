#if UNITY_EDITOR
// CoastIterationLoop.cs
// One-click / one-MCP-call iteration step for coastline work: Reset -> Build Water Surfaces on Large,
// seed 1, with a file handshake and a rendered map so the result can be judged without the console.
//
// The queueing, delay, one-at-a-time rule, console capture and status file all live in EditorJobQueue.
// This file only supplies the work and the coastline-specific report. See EditorJobQueue for why the
// step must never run inside the MCP call itself.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Debugging;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    /// <summary>Queued, non-blocking iteration step for the coastline loop.</summary>
    public static class CoastIterationLoop
    {
        /// <summary>Seed used by the coast iteration loop.</summary>
        public const int LoopSeed = 1;

        /// <summary>Stage log for the full-fidelity step (landforms + carve + water).</summary>
        public const string FullStepName = "ResetGeneratedWorld..BuildWaterSurfaces";

        /// <summary>Stage log for the carve-only step (no landform re-run).</summary>
        public const string CarveStepName = "SolveHydrology..BuildWaterSurfaces";

        /// <summary>
        ///     Verification step: runs past water to PaintNaturalSurfaces so the PAINTED shore can be
        ///     compared against the terrain's shore. Slower (~50 s) because it includes the city stages, so
        ///     it is not the iteration step.
        /// </summary>
        public const string PaintedStepName = "ResetGeneratedWorld..PaintNaturalSurfaces";

        private const string MenuRoot = "Tools/World/Coast Loop — ";
        private const string ArtifactRelativeDir = "artifacts/coast-loop";
        private const string StatusFileName = "last-step.txt";
        private const float StepTimeoutSeconds = 1800f;

        /// <summary>
        ///     Row captured by the compose dump, in the same window as the coast-profile probe so the two
        ///     can be read side by side.
        /// </summary>
        private const float ComposeDumpRowZ = 5000f;
        private const float ComposeDumpMinX = -1000f;
        private const float ComposeDumpMaxX = -850f;

        /// <summary>True while the step is queued or executing.</summary>
        public static bool IsRunning => EditorJobQueue.IsRunning;

        /// <summary>Absolute path of the coastline handshake file.</summary>
        public static string StatusPath => Path.Combine(ProjectRoot, ArtifactRelativeDir, StatusFileName);

        /// <summary>Absolute path of the coastline artifact directory (map PNGs live here).</summary>
        public static string ArtifactDirectory => Path.Combine(ProjectRoot, ArtifactRelativeDir);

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
        /// Queues Reset -> Build Water Surfaces (Large, seed 1) and returns immediately. Safe to call
        /// over MCP: nothing blocks, so the client cannot time out and re-queue.
        /// </summary>
        public static bool StartToWaterSurfaces(out string error) =>
            EditorJobQueue.TryBegin(FullStepName, () => RunStep(carveOnly: false), out error);

        /// <summary>
        ///     Queues the full step and returns a status string in one call.
        ///     <para>
        ///     The <c>out string</c> overloads cannot be marshalled by the reflection tool, so this exists for
        ///     MCP callers. It queues and returns immediately - nothing here blocks the editor.
        ///     </para>
        /// </summary>
        public static string QueueFullStep() => QueueStatus(FullStepName, carveOnly: false);

        /// <summary>Queues the carve-only step and returns a status string in one call.</summary>
        public static string QueueCarveStep() => QueueStatus(CarveStepName, carveOnly: true);

        /// <summary>
        ///     Queues Reset -> CarveWaterFeatures and returns a status string. Stops before
        ///     BuildWaterSurfaces, which on the measured map is the whole cost of a full step (~257 s of a
        ///     281 s run) and changes no planning data the hydrology/carve diagnostics read.
        /// </summary>
        public static string QueueToCarve() =>
            QueueRange(WorldBuildStageId.ResetGeneratedWorld, WorldBuildStageId.CarveWaterFeatures);

        /// <summary>
        ///     Queues Reset -> ErodeLandforms: the cheapest run that produces a usable landform raster
        ///     (terrain only, no hydrology or water). For questions about the shape of the ground - saddle
        ///     heights, low corridors, pass elevation - this is the whole answer at a fraction of the cost.
        /// </summary>
        public static string QueueLandformOnly() =>
            QueueRange(WorldBuildStageId.ResetGeneratedWorld, WorldBuildStageId.ErodeLandforms);

        private static string QueueRange(WorldBuildStageId from, WorldBuildStageId to)
        {
            var label = from + ".." + to;
            if (EditorJobQueue.TryBegin(label, () => RunRange(from, to), out var error))
                return "QUEUED '" + label + "' -> " + StatusPath;
            return "REFUSED: " + error;
        }

        private static EditorJobResult RunRange(WorldBuildStageId from, WorldBuildStageId to)
        {
            var startedUtc = DateTime.UtcNow;
            var ok = false;
            string error = null;
            try
            {
                ok = WorldBuilderHubPipelineRunner.TryRunHydrologyStageRangeSync(
                    from, to, LoopSeed, null, out error, StepTimeoutSeconds, allowPastWater: false);
            }
            catch (Exception exception)
            {
                ok = false;
                error = exception.GetType().Name + ": " + exception.Message;
            }

            var details = BuildDetails(from + ".." + to, ok, error, string.Empty, startedUtc);
            WriteStepFile(details);
            return new EditorJobResult(ok, details, error);
        }

        private static string QueueStatus(string label, bool carveOnly)
        {
            if (EditorJobQueue.TryBegin(label, () => RunStep(carveOnly), out var error))
                return "QUEUED '" + label + "' -> " + StatusPath;
            return "REFUSED: " + error;
        }

        /// <summary>
        /// Queues SolveHydrology -> Build Water Surfaces (Large, seed 1). Use when the change only
        /// affects the carve/water solve and a landform re-run would add nothing.
        /// </summary>
        public static bool StartSolveHydrologyToWaterSurfaces(out string error) =>
            EditorJobQueue.TryBegin(CarveStepName, () => RunStep(carveOnly: true), out error);

        /// <summary>
        ///     Queues Reset -> PaintNaturalSurfaces (Large, seed 1) so shore PAINT can be checked against the
        ///     terrain's shore. Slower than the iteration step by design; surfaces are not painted until here.
        /// </summary>
        public static bool StartToPaintedSurfaces(out string error) =>
            EditorJobQueue.TryBegin(PaintedStepName, RunPaintVerify, out error);

        /// <summary>
        ///     Queues Reset -> PaintNaturalSurfaces and returns a status string in one call.
        /// </summary>
        /// <remarks>
        ///     The MCP-facing twin of <see cref="StartToPaintedSurfaces"/>, whose <c>out string</c> parameter the
        ///     reflection tool cannot marshal - the same reason <see cref="QueueFullStep"/> exists alongside
        ///     <see cref="StartToWaterSurfaces"/>. It is not merely a convenience: this is the shortest range that
        ///     reaches the stages AFTER BuildWaterSurfaces, and a run that stops at the water stages structurally
        ///     cannot observe what the city and surface stages subsequently do to the water just built. Diagnosing
        ///     "the lakes and oceans disappeared" against the water-only range measures the half of the pipeline that
        ///     was never the suspect.
        /// </remarks>
        public static string QueueToPaintedSurfaces()
        {
            if (EditorJobQueue.TryBegin(PaintedStepName, RunPaintVerify, out var error))
                return "QUEUED '" + PaintedStepName + "' -> " + StatusPath;
            return "REFUSED: " + error;
        }

        /// <summary>Renders the current world to the loop artifact folder without running stages.</summary>
        public static string CaptureMapOnly()
        {
            var visuals = CoastLoopMapCapture.CaptureAll(ArtifactDirectory);
            Debug.Log("[CoastLoop] capture-only visuals=" + visuals);
            return visuals;
        }

        // ---------------------------------------------------------------- the step

        /// <summary>
        ///     Reset -> PaintNaturalSurfaces, so shore PAINT exists. Verification only; ~50 s because it
        ///     includes the city stages. The heightmap map this writes cannot show paint, so the
        ///     <c>shore-paint</c> probe is what actually compares paint against the terrain shore.
        /// </summary>
        private static EditorJobResult RunPaintVerify()
        {
            var startedUtc = DateTime.UtcNow;
            var ok = false;
            string error = null;
            // An editor world build never runs GameManager.InitializeSystems/OnValidate, so nothing turns
            // PerfTrace logging on for it. Enable it here, for this diagnostic step only: PerfTrace.Enabled
            // gates the [PerfTrace] log line, not the scope or any build logic.
            PerfTrace.Enabled = true;
            try
            {
                ok = WorldBuilderHubPipelineRunner.TryRunHydrologyStageRangeSync(
                    WorldBuildStageId.ResetGeneratedWorld,
                    WorldBuildStageId.PaintNaturalSurfaces,
                    LoopSeed,
                    null,
                    out error,
                    StepTimeoutSeconds,
                    allowPastWater: true);
            }
            catch (Exception exception)
            {
                ok = false;
                error = exception.GetType().Name + ": " + exception.Message;
            }

            var visuals = CoastLoopMapCapture.CaptureAll(ArtifactDirectory);
            if (!ok)
                visuals += " (partial: step failed)";

            var details = BuildDetails(PaintedStepName, ok, error, visuals, startedUtc);
            details += "note=surfaces are painted by this step, but the heightmap map cannot show them. " +
                       "Run the shore-paint probe to compare paint against the terrain shore.\n";
            // Sampled HERE, at the end of the bake, because the ledger is in-memory static state: the probe runs
            // in a later job and an assembly reload between the two would empty it. Reporting it on the BAKE's own
            // line is what makes an EMPTY probe report distinguishable from a capture that never ran.
            details += WorldSurfacePainter.DescribeBoundaryLedgerCapture();
            WriteStepFile(details);
            return new EditorJobResult(ok, details, error);
        }

        private static EditorJobResult RunStep(bool carveOnly)
        {
            var stepName = carveOnly ? CarveStepName : FullStepName;
            var startedUtc = DateTime.UtcNow;
            var ok = false;
            string error = null;
            string visuals;
            LandformComposeDiagnostics.Begin(
                ComposeDumpRowZ, ComposeDumpMinX, ComposeDumpMaxX, rowToleranceMeters: 12f);
            LandformRowCapture.Enable(ComposeDumpRowZ, ComposeDumpMinX, ComposeDumpMaxX);
            try
            {
                ok = carveOnly
                    ? WorldBuilderHubPipelineRunner.TryRunHydrologyStageRangeSync(
                        WorldBuildStageId.SolveHydrology,
                        WorldBuildStageId.BuildWaterSurfaces,
                        LoopSeed,
                        null,
                        out error,
                        StepTimeoutSeconds,
                        allowPastWater: false,
                        prerequisitesOnly: true)
                    : WorldBuilderHubPipelineRunner.TryRunHydrologyWaterVerifySync(
                        LoopSeed,
                        null,
                        out error,
                        StepTimeoutSeconds,
                        prerequisitesOnly: true);
            }
            catch (Exception exception)
            {
                ok = false;
                error = exception.GetType().Name + ": " + exception.Message;
            }
            finally
            {
                LandformComposeDiagnostics.End();
            }

            // Capture even on failure. A failed step still leaves fully sculpted landforms and erosion in
            // the scene, and the coastline SHAPE is what is being judged. This also proves the render path
            // works while the pipeline itself is blocked.
            visuals = CoastLoopMapCapture.CaptureAll(ArtifactDirectory);
            if (!ok)
                visuals += " (partial: step failed)";

            var details = BuildDetails(stepName, ok, error, visuals, startedUtc);
            WriteStepFile(details);
            return new EditorJobResult(ok, details, error);
        }

        /// <summary>
        /// The report an agent reads instead of the console. Per-stage timings come from the perf report,
        /// which is only REWRITTEN on a successful run - so a failure must say the block is stale rather
        /// than presenting a previous run's timings as this run's.
        /// </summary>
        private static string BuildDetails(
            string stepName, bool ok, string error, string visuals, DateTime startedUtc)
        {
            var builder = new StringBuilder();
            builder.AppendLine("step=" + stepName);
            builder.AppendLine("seed=" + LoopSeed.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("ok=" + (ok ? "true" : "false"));
            builder.AppendLine("startedUtc=" + startedUtc.ToString("o", CultureInfo.InvariantCulture));
            builder.AppendLine("finishedUtc" + "=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            builder.AppendLine("visuals=" + visuals);
            builder.AppendLine("error=" + (error ?? string.Empty));
            builder.AppendLine(PublishWorldSeeds());
            builder.AppendLine("consoleProblems=see " + EditorJobQueue.StatusPath);
            builder.AppendLine("--- compose dump (what the generator actually computed) ---");
            builder.AppendLine(LandformComposeDiagnostics.Drain());
            builder.AppendLine("--- per-stage row capture (which stage moves the coast) ---");
            builder.AppendLine(LandformRowCapture.Drain());
            builder.AppendLine("--- stage timings ---");
            AppendStageTimings(builder, startedUtc);
            return builder.ToString();
        }

        /// <summary>
        ///     Publishes the seeds the built world ACTUALLY used. A diagnostic probe cannot recover these
        ///     later - the runner destroys its temporary window, so the plan is unreachable from a static
        ///     probe - and deriving them instead of reading them produced a plausible-looking coast sweep
        ///     that described a different world. Writing them here, while the plan is alive, is the only
        ///     reliable handoff. Also reports which link failed, so a missing line is self-explaining.
        /// </summary>
        private static string PublishWorldSeeds()
        {
            try
            {
                var builder = UnityEngine.Object.FindFirstObjectByType<
                    Zombera.World.Roads.CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
                if (builder == null)
                    return "worldSeeds=builder-missing";

                var service = WorldBuilderStackProvisioner.TryGetForBuilder(builder);
                if (service == null)
                    return "worldSeeds=service-missing";

                var artifacts = service.Artifacts;
                if (artifacts == null)
                    return "worldSeeds=artifacts-missing";

                var plan = artifacts.Plan;
                if (plan == null)
                    return "worldSeeds=plan-missing";

                var landformSeed = 0;
                if (plan.SubsystemSeeds == null ||
                    !plan.SubsystemSeeds.TryGetValue(WorldSubsystemSeeds.Landforms, out landformSeed))
                    return "worldSeeds=landform-seed-missing";

                var landforms = service.Profile != null ? service.Profile.Landforms : null;
                var barrierSeed = landforms != null
                    ? landformSeed + landforms.EdgeBarrierSeedOffset
                    : 0;
                return "worldSeed=" + plan.Session.Seed +
                       " profileVersion=" + plan.Session.ProfileVersion +
                       " landformSeed=" + landformSeed +
                       " barrierSeed=" + barrierSeed +
                       " coastRecorded=" + LandformOceanCoastAssertion.LastRecorded +
                       " coastReasserted=" + LandformOceanCoastAssertion.LastApplied;
            }
            catch (Exception exception)
            {
                return "worldSeeds=failed(" + exception.GetType().Name + ")";
            }
        }

        private static void AppendStageTimings(StringBuilder builder, DateTime runStartedUtc)
        {
            if (!WorldBuilderHubPerfReportWriter.TryReadLatest(out var report))
            {
                builder.AppendLine("(no perf report)");
                return;
            }

            var completedUtc = DateTimeOffset.FromUnixTimeMilliseconds(report.completedUnixMs).UtcDateTime;
            if (completedUtc < runStartedUtc)
            {
                builder.AppendLine("STALE - this run failed before the pipeline completed, so these are the");
                builder.AppendLine("timings of the last SUCCESSFUL run (" +
                                   completedUtc.ToString("o", CultureInfo.InvariantCulture) +
                                   "). Live per-stage lines are in the error text above.");
            }

            builder.AppendLine("totalMs=" + report.totalMs + " stageCount=" + report.stageCount +
                               " lastStage=" + report.lastStage + " completedUtc=" +
                               completedUtc.ToString("o", CultureInfo.InvariantCulture));
            var stages = report.stages;
            for (var i = 0; i < stages.Length; i++)
                builder.AppendLine("  " + stages[i].stageId + "=" + stages[i].durationMs + "ms");
        }

        /// <summary>
        /// Writes the coastline handshake file last, so a reader never sees a partially written result.
        /// The caller polls this file rather than the (blocking) Unity console.
        /// </summary>
        private static void WriteStepFile(string details)
        {
            try
            {
                var path = StatusPath;
                var directory = Path.GetDirectoryName(path);
                if (directory != null)
                    Directory.CreateDirectory(directory);

                File.WriteAllText(path, details, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[CoastLoop] could not write step status: " + exception.Message);
            }
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuRoot + "Run To Build Water Surfaces (Large, seed 1)", priority = 5)]
        private static void MenuRunToWaterSurfaces()
        {
            if (!StartToWaterSurfaces(out var error))
                Debug.LogError("[CoastLoop] " + error);
        }

        [MenuItem(MenuRoot + "Run Solve Hydrology To Water Surfaces (Large, seed 1)", priority = 6)]
        private static void MenuRunCarveToWaterSurfaces()
        {
            if (!StartSolveHydrologyToWaterSurfaces(out var error))
                Debug.LogError("[CoastLoop] " + error);
        }

        [MenuItem(MenuRoot + "Capture Map Only", priority = 20)]
        private static void MenuCaptureMapOnly() => CaptureMapOnly();

        [MenuItem(MenuRoot + "Run To Painted Surfaces (verify paint, ~50s)", priority = 7)]
        private static void MenuRunToPaintedSurfaces()
        {
            if (!StartToPaintedSurfaces(out var error))
                Debug.LogError("[CoastLoop] " + error);
        }
    }
}
#endif
