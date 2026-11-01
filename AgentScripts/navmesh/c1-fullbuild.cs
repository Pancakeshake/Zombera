#if UNITY_EDITOR
// c1-fullbuild.cs — NavMesh c1 slot: ONE queued full-map seed-1 world build (Reset .. ValidateAndPublish), so the
// QueueNavMesh stage's fresh-bake + prune can be read off its own log line.
//
// Entry point: C1FullBuild.Queue()   (EditorJobQueue; the build never runs inside a tool call)
// Scenes:      opens World_Gen SINGLE inside the job when it is not already active (refuses if any open scene is
//              dirty, so no save prompt can appear); NEVER saves; dirty flags cleared in memory before and after.
// Output:      artifacts/navmesh-fix/c1-build.txt — every log line mentioning QueueNavMesh, with seconds since start,
//              plus the build result and wall clock. Same build call as AgentScripts/StackLive/StackLiveBuild.cs.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;
using Zombera.World.CityPipeline.WorldBuilder;

public static class C1FullBuild
{
    private const int Seed = 1;
    private const string WorldGenScene = "Assets/00_Scenes/01_Test_Dev/World_Gen/World_Gen.unity";
    private const float BuildTimeoutSeconds = 2400f;

    private static readonly StringBuilder Lines = new StringBuilder();
    private static Stopwatch _watch;

    public static string Queue()
    {
        if (EditorJobQueue.TryBegin("navmesh c1: full-map seed-1 build", Run, out var error))
            return "QUEUED 'navmesh c1: full-map seed-1 build' -> " + EditorJobQueue.StatusPath;
        return "REFUSED: " + error;
    }

    private static EditorJobResult Run()
    {
        var details = new StringBuilder();
        details.AppendLine("job=navmesh c1 full-map build seed=" + Seed);
        details.AppendLine("range=" + WorldBuildStageId.ResetGeneratedWorld + ".." + WorldBuildStageId.ValidateAndPublish);

        var sceneError = EnsureWorldGenActive(details);
        if (sceneError != null)
            return Finish(details, false, sceneError);

        var builder = UnityEngine.Object.FindFirstObjectByType<Zombera.World.Roads.CityPrefabRoadNetworkBuilder>(
            FindObjectsInactive.Include);
        if (builder == null)
            return Finish(details, false, "CityPrefabRoadNetworkBuilder not found");

        var previousFixedSeed = builder.FixedRegionSeedOverride;
        builder.FixedRegionSeedOverride = 0;
        details.AppendLine("dirtyClearedBefore=" + SceneDirtiness.ClearForTests("navmesh c1: before full build"));

        Lines.Clear();
        _watch = Stopwatch.StartNew();
        Application.logMessageReceived += OnLog;
        var ok = false;
        string error = null;
        try
        {
            ok = WorldBuilderHubPipelineRunner.TryRunHydrologyStageRangeSync(
                WorldBuildStageId.ResetGeneratedWorld,
                WorldBuildStageId.ValidateAndPublish,
                Seed,
                fixedRegionSeedOverride: null,
                out error,
                timeoutSeconds: BuildTimeoutSeconds,
                allowPastWater: true,
                prerequisitesOnly: false);
        }
        catch (Exception exception)
        {
            ok = false;
            error = exception.GetType().Name + ": " + exception.Message;
        }
        finally
        {
            Application.logMessageReceived -= OnLog;
            _watch.Stop();
            builder.FixedRegionSeedOverride = previousFixedSeed;
        }

        details.AppendLine("dirtyClearedAfter=" + SceneDirtiness.ClearForTests("navmesh c1: after full build"));
        details.AppendLine("buildSeconds=" + _watch.Elapsed.TotalSeconds.ToString("F1"));
        details.AppendLine("queueNavMeshLines:");
        details.Append(Lines);
        return Finish(details, ok, error);
    }

    private static string EnsureWorldGenActive(StringBuilder details)
    {
        if (string.Equals(SceneManager.GetActiveScene().name, "World_Gen", StringComparison.OrdinalIgnoreCase))
        {
            details.AppendLine("scene=World_Gen already active");
            return null;
        }

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.isDirty)
                return "open scene '" + scene.name + "' is dirty; refusing to switch scenes (no save prompt allowed)";
        }

        EditorSceneManager.OpenScene(WorldGenScene, OpenSceneMode.Single);
        details.AppendLine("scene=opened " + WorldGenScene + " single");
        return null;
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (condition == null || condition.IndexOf("QueueNavMesh", StringComparison.Ordinal) < 0) return;
        Lines.Append("  t=").Append(_watch.Elapsed.TotalSeconds.ToString("F1")).Append("s ").AppendLine(condition);
    }

    private static EditorJobResult Finish(StringBuilder details, bool ok, string error)
    {
        details.AppendLine("ok=" + (ok ? "true" : "false"));
        details.AppendLine("error=" + (error ?? string.Empty));
        var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "artifacts", "navmesh-fix", "c1-build.txt");
        File.WriteAllText(path, details.ToString());
        return ok
            ? EditorJobResult.Success(details.ToString())
            : EditorJobResult.Failure(error ?? "build failed", details.ToString());
    }
}
#endif
