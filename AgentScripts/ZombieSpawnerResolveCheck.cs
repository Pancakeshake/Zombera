using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.AI;
using Zombera.Data;
using Zombera.Systems;

/// <summary>
///     Agent-side check: prove ZombieSpawner resolves each ZombieType to its own prefab.
///     Read-only on purpose - it asks an existing spawner (or a throwaway one) and never spawns or saves.
/// </summary>
public static class ZombieSpawnerResolveCheck
{
    private const string ReportPath = "artifacts/zombie-wiring/resolve-check.txt";

    public static string Run()
    {
        var sb = new StringBuilder();

        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        sb.AppendLine("active scene: " + scene.name + " (dirty=" + scene.isDirty + ")");

        var spawner = Object.FindFirstObjectByType<ZombieSpawner>(FindObjectsInactive.Include);
        GameObject temporaryHost = null;

        if (spawner == null)
        {
            temporaryHost = new GameObject("__ZombieResolveCheck__");
            spawner = temporaryHost.AddComponent<ZombieSpawner>();
            sb.AppendLine("no spawner in the open scene - used a throwaway host (no spawn, no save)");
        }
        else
        {
            sb.AppendLine("spawner found: " + spawner.name + " on " + spawner.gameObject.name);
        }

        var serializedSpawner = new SerializedObject(spawner);
        var overrideProperty = serializedSpawner.FindProperty("zombieTypePrefabOverrides");
        sb.AppendLine("zombieTypePrefabOverrides property: " +
                      (overrideProperty != null ? "FOUND" : "MISSING (editor wiring tool would fail)"));
        sb.AppendLine("default zombie prefab: " +
                      (serializedSpawner.FindProperty("zombiePrefab")?.objectReferenceValue?.name ?? "(none)"));
        sb.AppendLine();

        var guids = AssetDatabase.FindAssets("t:ZombieType");
        var resolved = 0;
        var misresolved = 0;

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var zombieType = AssetDatabase.LoadAssetAtPath<ZombieType>(path);
            if (zombieType == null) continue;

            var prefab = spawner.ResolvePrefabForType(zombieType);
            var expected = zombieType.prefab;
            var ok = prefab != null && expected != null && prefab.gameObject == expected;

            if (ok) resolved++;
            else misresolved++;

            sb.AppendLine("  " + (ok ? "OK  " : "FAIL") + "  " + zombieType.name + " -> " +
                          (prefab != null ? prefab.name : "(null)") +
                          "  expected " + (expected != null ? expected.name : "(none)"));
        }

        sb.AppendLine();
        sb.AppendLine("resolved per type: " + resolved + ", failures: " + misresolved);

        if (temporaryHost != null)
        {
            Object.DestroyImmediate(temporaryHost);
            Zombera.Editor.SceneDirtiness.ClearForTests("zombie spawner resolve check");
            var after = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            sb.AppendLine("scene dirty after cleanup: " + after.isDirty);
        }

        var report = sb.ToString();

        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
        File.WriteAllText(ReportPath, report);
        Debug.Log("[ZombieSpawnerResolveCheck]\n" + report);

        return report;
    }
}
