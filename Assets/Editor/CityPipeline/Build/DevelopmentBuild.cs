#if UNITY_EDITOR
// DevelopmentBuild.cs
// Queues a DEVELOPMENT PLAYER BUILD so the player-facing load and frame numbers can be measured at all.
//
// WHY THIS EXISTS. Every number the play-test loop has produced so far is an EDITOR number. A capture of the load
// frame showed ~12 s of a 32 s frame spent in Application.TickSceneTracker (6.9 s) and Inspector.Tick (2.4 s), which
// a build never pays, and the gameplay window carries EditorLoop plus Profiler.FlushMemoryCounters on every frame.
// Without a build there is no way to tell how much of the remaining cost is the game and how much is the tool we
// measure it with.
//
// IT RUNS AS AN EditorJobQueue JOB, NOT INSIDE AN MCP CALL. A build of this project blocks the main thread for a
// long time, and an MCP call that runs past the client timeout is re-queued and re-executed about ten times - a
// 20 s world build has already been turned into ~4 minutes of repeated rebuilds here. Queueing puts the work on
// EditorApplication.update with no request in flight, so a slow build is safe and only the status file changes.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Stages;

namespace Zombera.Editor.Build
{
    /// <summary>Queues and runs a development player build, reporting through <c>artifacts/build/</c>.</summary>
    public static class DevelopmentBuild
    {
        private const string BuildRootRelative = "artifacts/build";

        /// <summary>
        ///     The fixed output folder. A stable path is not a tidiness preference - two things depend on it:
        ///     <list type="bullet">
        ///         <item>
        ///             WINDOWS DEFENDER PROMPTS ONCE, NOT ON EVERY BUILD. Both the firewall and SmartScreen decide
        ///             per full executable path, and a Unity DEVELOPMENT player opens a UDP socket at startup
        ///             ("Player connection ... Started UDP target info broadcast"), which is what raises the firewall
        ///             prompt. A timestamped folder per build means a brand new path per build, so the prompt comes
        ///             back every single time and any rule you accept stops applying to the next build.
        ///         </item>
        ///         <item>
        ///             THE SHADER CACHE STAYS WARM, which removes the "discard the first player run after a build"
        ///             rule measured earlier: that first run cost 34.25 s against 20.60 s for the second run of the
        ///             SAME build, because a new path starts with a cold GPU/driver cache. Rebuilding in place also
        ///             stops every build from leaving another ~4.9 GB behind.
        ///         </item>
        ///     </list>
        /// </summary>
        private const string StableOutputName = "player";

        /// <summary>Queues the build into the STABLE path and returns immediately. Result lands in last-build.txt.</summary>
        public static string Queue() => Queue(true);

        /// <summary>
        ///     Queues a build. <paramref name="stableOutput" /> false writes to a timestamped folder instead, which is
        ///     what you want when two builds must exist side by side.
        /// </summary>
        public static string Queue(bool stableOutput)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "REFUSED: exit play mode first - a build cannot run while the editor is playing.";

            if (EditorJobQueue.IsRunning)
                return "REFUSED: editor job '" + EditorJobQueue.RunningJobName + "' is already running.";

            var buildId = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var outputDirectory = stableOutput
                ? Path.Combine(ProjectRoot, BuildRootRelative, StableOutputName)
                : Path.Combine(ProjectRoot, BuildRootRelative, buildId);

            if (!EditorJobQueue.TryBegin("build: development player", () => Run(buildId, outputDirectory),
                    out var error))
                return "REFUSED: " + error;

            return "QUEUED development build " + buildId + " -> " + Path.Combine(outputDirectory, ExecutableName) +
                   (stableOutput ? " (STABLE path)" : " (timestamped path)") +
                   " (progress in artifacts/jobs/last-job.txt)";
        }

        [MenuItem("Tools/World/Build \u2014 Development Player", priority = 40)]
        private static void MenuQueue()
        {
            Debug.Log("[DevelopmentBuild] " + Queue());
        }

        [MenuItem("Tools/World/Build \u2014 Development Player (timestamped copy)", priority = 41)]
        private static void MenuQueueTimestamped()
        {
            Debug.Log("[DevelopmentBuild] " + Queue(false));
        }

        private static EditorJobResult Run(string buildId, string outputDirectory)
        {
            var scenes = CollectEnabledScenes();
            if (scenes.Count == 0)
                return EditorJobResult.Failure("no enabled scenes in EditorBuildSettings - nothing to build.");

            try
            {
                Directory.CreateDirectory(outputDirectory);
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("could not create '" + outputDirectory + "': " + exception.Message);
            }

            // NEVER SAVE A SCENE. A world build leaves World_Gen.unity dirty, and a build that answers a save prompt
            // writes a ~1.7 GB scene that is regenerated anyway. Clear the in-memory dirty flags instead, exactly as
            // the test entry points do.
            var clearedDirtyScenes = Zombera.Editor.SceneDirtiness.ClearForTests("before development build");

            // House bakes run BEFORE the resources bake: the catalog rebuild finds proxies by name in the folder,
            // so it must see the freshly pinned and baked proxies rather than a fresh checkout's empty folder.
            var houseBakesOk = EnsureHouseBakes(out var houseBakes);
            Debug.Log("[DevelopmentBuild] House bakes: " + houseBakes);
            if (!houseBakesOk)
                return EditorJobResult.Failure(houseBakes, houseBakes);

            // Bake the runtime content FIRST. An empty Assets/Resources produces a build that loads, renders terrain
            // and HUD at a healthy frame rate, and shows nothing else - the failure is silent, so it belongs here
            // rather than in someone's memory of a menu item.
            var resourcesReport = RuntimeResourcesBake.Bake();
            Debug.Log("[DevelopmentBuild] RuntimeResourcesBake: " + resourcesReport);

            // KEEP THE EDITOR'S OWN "DEVELOPMENT BUILD" CHECKBOX IN STEP WITH THE OPTIONS BELOW.
            // com.unity.pipeline decides whether to bake its runtime settings by reading
            // EditorUserBuildSettings.development - NOT the BuildOptions passed to BuildPlayer - and this
            // project has always had that checkbox off. Left off, the package's preprocess build step
            // early-returns, no RuntimePipelineConfig asset is baked, and the player ships with no runtime
            // Pipeline server at all. It fails silently: the build succeeds, the Pipeline assemblies are
            // still packaged, and the only symptom is a descriptor file that never appears.
            // The build below IS a development build, so this is stating a fact rather than changing one.
            // Idempotent, and logged only on the run that actually flips it.
            if (!EditorUserBuildSettings.development)
            {
                EditorUserBuildSettings.development = true;
                Debug.Log("[DevelopmentBuild] Enabled the Development Build checkbox - com.unity.pipeline " +
                          "bakes its runtime settings only when that flag is set.");
            }

            var options = new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = Path.Combine(outputDirectory, ExecutableName),
                target = EditorUserBuildSettings.activeBuildTarget,
                options = BuildOptions.Development
            };

            var startedAt = DateTime.UtcNow;
            BuildReport report;
            try
            {
                report = BuildPipeline.BuildPlayer(options);
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("BuildPipeline.BuildPlayer threw: " + exception.GetType().Name + ": " +
                                               exception.Message);
            }

            var wall = DateTime.UtcNow - startedAt;
            var summary = report != null ? report.summary : default;
            var detail = BuildDetail(buildId, outputDirectory, scenes, summary, wall, clearedDirtyScenes,
                resourcesReport, houseBakes);

            // A stable output folder holds every build, so stamp which one is there. Without this the only way to tell
            // a fresh build from a stale one is the exe timestamp.
            try
            {
                File.WriteAllText(Path.Combine(outputDirectory, "build-id.txt"),
                    buildId + System.Environment.NewLine);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[DevelopmentBuild] could not write build-id.txt: " + exception.Message);
            }

            try
            {
                File.WriteAllText(Path.Combine(ProjectRoot, BuildRootRelative, "last-build.txt"), detail);
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("build finished but the report could not be written: " +
                                               exception.Message);
            }

            if (report == null || summary.result != BuildResult.Succeeded)
                return EditorJobResult.Failure(
                    "build result=" + (report == null ? "<null report>" : summary.result.ToString()), detail);

            return EditorJobResult.Success(detail);
        }

        /// <summary>
        ///     Runs the editor-installed house bakes in dependency order. False names the half that failed so the
        ///     build stops before a player ships with unpinned or stale house content.
        /// </summary>
        private static bool EnsureHouseBakes(out string report)
        {
            report = string.Empty;
            if (HouseChunkPipelineHook.Ensure == null)
            {
                report = "houseBakes failed: HouseChunkPipelineHook.Ensure is null (plans)";
                return false;
            }

            if (HouseChunkPipelineHook.EnsureProxies == null)
            {
                report = "houseBakes failed: HouseChunkPipelineHook.EnsureProxies is null (proxies)";
                return false;
            }

            var plans = HouseChunkPipelineHook.Ensure();
            if (HouseChunkPipelineHook.IsFailure(plans))
            {
                report = "houseBakes failed: plans: " + plans;
                return false;
            }

            var proxies = HouseChunkPipelineHook.EnsureProxies();
            if (HouseChunkPipelineHook.IsFailure(proxies))
            {
                report = "houseBakes failed: proxies: " + proxies;
                return false;
            }

            report = "plans: " + plans + " | proxies: " + proxies;
            return true;
        }

        private static List<string> CollectEnabledScenes()
        {
            var scenes = new List<string>();
            var configured = EditorBuildSettings.scenes;

            for (var i = 0; i < configured.Length; i++)
            {
                if (configured[i] == null || !configured[i].enabled) continue;
                if (string.IsNullOrWhiteSpace(configured[i].path)) continue;
                scenes.Add(configured[i].path);
            }

            return scenes;
        }

        private static string ExecutableName =>
            Application.platform == RuntimePlatform.WindowsEditor ? "Zombera.exe" : "Zombera";

        private static string BuildDetail(
            string buildId,
            string outputDirectory,
            List<string> scenes,
            BuildSummary summary,
            TimeSpan wall,
            int clearedDirtyScenes,
            string resourcesReport,
            string houseBakes)
        {
            var builder = new StringBuilder();
            builder.AppendLine("buildId=" + buildId);
            builder.AppendLine("output=" + outputDirectory);
            builder.AppendLine("outputPathStable=" +
                               (string.Equals(Path.GetFileName(outputDirectory), StableOutputName,
                                   StringComparison.OrdinalIgnoreCase)
                                   ? "true (Defender prompts once and the shader cache stays warm)"
                                   : "false (timestamped folder - Defender will prompt for this new path)"));
            builder.AppendLine("executable=" + Path.Combine(outputDirectory, ExecutableName));
            builder.AppendLine("playerLog=%USERPROFILE%\\AppData\\LocalLow\\" + Application.companyName + "\\" +
                               Application.productName + "\\Player.log");
            builder.AppendLine("target=" + EditorUserBuildSettings.activeBuildTarget);
            builder.AppendLine("buildOptions=Development");
            builder.AppendLine("scenes=" + string.Join(", ", scenes));
            builder.AppendLine("dirtySceneFlagsCleared=" + clearedDirtyScenes +
                               " (-1 means the ClearSceneDirtiness API is gone)");
            builder.AppendLine("runtimeResourcesBake=" +
                               resourcesReport.Replace("\r\n", " | ").Replace("\n", " | "));
            builder.AppendLine("houseBakes=" +
                               houseBakes.Replace("\r\n", " | ").Replace("\n", " | "));
            builder.AppendLine("wallSeconds=" + wall.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture));

            if (summary.result != BuildResult.Unknown || summary.totalTime.TotalSeconds > 0d)
            {
                builder.AppendLine("result=" + summary.result);
                builder.AppendLine("buildSeconds=" +
                                   summary.totalTime.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture));
                builder.AppendLine("totalSizeMB=" + (summary.totalSize / (1024d * 1024d))
                    .ToString("F1", CultureInfo.InvariantCulture));
                builder.AppendLine("totalErrors=" + summary.totalErrors);
                builder.AppendLine("totalWarnings=" + summary.totalWarnings);
            }

            return builder.ToString();
        }

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }
    }
}
#endif
