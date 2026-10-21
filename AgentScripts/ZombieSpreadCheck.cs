using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.AI;
using Zombera.Data;
using Zombera.Systems;
using Zombera.Testing;

/// <summary>
///     Agent-side check: prove a test-scene population spreads across every type its ZombieManager is
///     configured with, and that each of those types resolves to its own prefab.
///     Builds a throwaway host pair in the open scene, then removes it; never enters play mode, never saves.
/// </summary>
public static class ZombieSpreadCheck
{
    private const string ReportPath = "artifacts/zombie-wiring/spread-check.txt";

    public static string Run()
    {
        var sb = new StringBuilder();
        var hosts = new List<GameObject>();

        try
        {
            var bootstrapHost = new GameObject("__ZombieSpreadCheck__");
            hosts.Add(bootstrapHost);
            var bootstrap = bootstrapHost.AddComponent<TestScenePopulationBootstrap>();

            var managerHost = new GameObject("__ZombieSpreadCheckManager__");
            hosts.Add(managerHost);
            var manager = managerHost.AddComponent<ZombieManager>();

            var configured = PopulateWeightedTypes(manager);
            sb.AppendLine("temporary ZombieManager configured with " + configured + " weighted type(s)");

            var resolved = InvokeResolveSpawnTypes(bootstrap);
            sb.AppendLine("TestScenePopulationBootstrap.ResolveZombieSpawnTypes() -> " + resolved.Count + " type(s)");
            sb.AppendLine("  " + Describe(resolved));
            sb.AppendLine();

            var spawnerHost = new GameObject("__ZombieSpreadCheckSpawner__");
            hosts.Add(spawnerHost);
            var spawner = spawnerHost.AddComponent<ZombieSpawner>();

            var distinctPrefabs = new HashSet<string>();
            var failures = 0;

            foreach (var zombieType in resolved)
            {
                var prefab = spawner.ResolvePrefabForType(zombieType);
                if (prefab == null)
                {
                    failures++;
                    sb.AppendLine("  FAIL  " + zombieType.name + " -> (null)");
                    continue;
                }

                distinctPrefabs.Add(prefab.name);
                sb.AppendLine("  OK    " + zombieType.name + " -> " + prefab.name);
            }

            sb.AppendLine();
            sb.AppendLine("resolved: " + resolved.Count + ", distinct prefabs: " + distinctPrefabs.Count +
                          ", failures: " + failures);
            sb.AppendLine("verdict: " + (failures == 0 && resolved.Count == configured && distinctPrefabs.Count == configured
                ? "PASS - every configured type is spread and resolves to its own prefab"
                : "REVIEW - see counts above"));
        }
        finally
        {
            foreach (var host in hosts)
                if (host != null) Object.DestroyImmediate(host);

            Zombera.Editor.SceneDirtiness.ClearForTests("zombie spread check");
        }

        var report = sb.ToString();

        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
        File.WriteAllText(ReportPath, report);
        Debug.Log("[ZombieSpreadCheck]\n" + report);

        return report;
    }

    private static int PopulateWeightedTypes(ZombieManager manager)
    {
        var serializedManager = new SerializedObject(manager);
        var listProperty = serializedManager.FindProperty("weightedAmbientZombieTypes");
        if (listProperty == null) return 0;

        var guids = AssetDatabase.FindAssets("t:ZombieType");
        listProperty.arraySize = guids.Length;

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var zombieType = AssetDatabase.LoadAssetAtPath<ZombieType>(path);
            var element = listProperty.GetArrayElementAtIndex(i);

            element.FindPropertyRelative("zombieType").objectReferenceValue = zombieType;
            element.FindPropertyRelative("weight").floatValue = 1f;
        }

        serializedManager.ApplyModifiedPropertiesWithoutUndo();
        return guids.Length;
    }

    private static List<ZombieType> InvokeResolveSpawnTypes(TestScenePopulationBootstrap bootstrap)
    {
        var method = typeof(TestScenePopulationBootstrap).GetMethod(
            "ResolveZombieSpawnTypes", BindingFlags.Instance | BindingFlags.NonPublic);

        return method?.Invoke(bootstrap, null) as List<ZombieType> ?? new List<ZombieType>();
    }

    private static string Describe(List<ZombieType> types)
    {
        var names = new List<string>(types.Count);
        foreach (var zombieType in types)
            names.Add(zombieType != null ? zombieType.name : "(null)");

        return string.Join(", ", names);
    }
}
