// Read-only run of the c3 player-build NavMesh tile-cache gate against the REAL cache, exactly as a player build would
// run it (NavMeshTileCacheBuildCheck.RunCheck, the same call OnPreprocessBuild makes), without building anything.
//   unity command run_script --file AgentScripts/navmesh/c3-gate-check.cs --entry C3GateCheck.Run --project-path A:/Zombera
// Returns and writes artifacts/navmesh-fix/c3-gate-check.txt:
//   "GATE=PASS ..."   a player build would be allowed (a warning line may still say the provenance is unknown);
//   "GATE=REFUSE ..." a player build would fail; each "problem:" line is a reason the gate names.
// Reads the cache folder, the Library manifest and file metadata only. The settings hash comes from an inactive probe
// GameObject (the gate's own method), destroyed in a finally; if that dirtied a scene that was clean, the dirty flag is
// cleared in memory. Nothing is saved, copied, baked or written except the report file.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;
using Zombera.World;

public static class C3GateCheck
{
    public static string Run()
    {
        var projectRoot = Directory.GetParent(Application.dataPath).FullName;
        var cacheFolder = Path.Combine(projectRoot, StreamingNavMeshTileService.NavMeshCacheFolderPath);
        var manifestFolder = Path.Combine(projectRoot, "Library", "ZomberaNavMeshTileCache");
        var anyDirtyBefore = AnySceneDirty();

        var expectedHash = ResolveExpectedHash();
        var method = typeof(NavMeshTileCacheBuildCheck).GetMethod("RunCheck", BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null) return "GATE=ERROR NavMeshTileCacheBuildCheck.RunCheck not found (is c3 landed?)";

        var arguments = new object[] { cacheFolder, manifestFolder, expectedHash, null };
        var problems = (List<string>)method.Invoke(null, arguments);
        var warning = arguments[3] as string;

        if (!anyDirtyBefore && AnySceneDirty())
            SceneDirtiness.ClearForTests("after c3 gate check (probe GameObject)");

        var verdict = problems.Count == 0 ? "PASS" : "REFUSE";
        var report = new StringBuilder();
        report.AppendLine("GATE=" + verdict + " problems=" + problems.Count);
        report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        report.AppendLine("expectedHash=" + expectedHash.ToString("x8", CultureInfo.InvariantCulture));
        report.AppendLine("cacheFolder=" + cacheFolder);
        report.AppendLine("manifestFolder=" + manifestFolder);
        report.AppendLine("warning=" + (warning ?? ""));
        foreach (var problem in problems) report.AppendLine("problem: " + problem);

        var outPath = Path.Combine(projectRoot, "artifacts", "navmesh-fix", "c3-gate-check.txt");
        File.WriteAllText(outPath, report.ToString());
        return "GATE=" + verdict + " problems=" + problems.Count + " -> artifacts/navmesh-fix/c3-gate-check.txt" +
               (problems.Count > 0 ? " first: " + problems[0] : "");
    }

    private static int ResolveExpectedHash()
    {
        GameObject root = null;
        try
        {
            root = new GameObject("navmesh-c3-gate-check");
            root.SetActive(false);
            return root.AddComponent<StreamingNavMeshTileService>().ResolveNavMeshCacheSettingsHashForDiagnostics();
        }
        finally
        {
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static bool AnySceneDirty()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty) return true;
        return false;
    }
}
