using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Re-solves the CULL tier of every parked-vehicle prefab that CityStreetscapeConfig.parkedCarPrefabs
// points at, so the 250 m -> 130 m change is live without re-baking the vehicles.
//
// The threshold is solved with the project's own formula rather than copied:
//     threshold = size * lodBias / (2 * tan(fov/2) * targetMetres)
// which is what CitySmallPropCullTool.ResolveCullThreshold does, inlined here so this script needs no
// reference to the City editor assembly.
//
// NOTE: the placed cars are NOT prefab instances (CityParkedCarPlacer uses Object.Instantiate and the
// instances report "not prefab instance"), so this rewrites the SOURCE prefabs only. The 3,021 cars
// already in the scene keep 250 m until the world is regenerated.
//
// Run: unity command run_script --file AgentScripts/PatchParkedCarCull.cs --entry PatchParkedCarCull.Run
public static class PatchParkedCarCull
{
    private const float TargetMeters = 130f;

    private static readonly float TanHalfFov = Mathf.Tan(60f * 0.5f * Mathf.Deg2Rad);

    private static readonly string[] FallbackConfigPaths =
    {
        "Assets/02_Shared/ScriptableObjects/World/City/CItygen/CityStreetscapeConfig.asset",
        "Assets/Resources/World/CityStreetscapeConfig.asset"
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        var paths = new List<string>();

        foreach (var guid in AssetDatabase.FindAssets("t:CityStreetscapeConfig"))
            paths.Add(AssetDatabase.GUIDToAssetPath(guid));

        if (paths.Count == 0) paths.AddRange(FallbackConfigPaths);

        var prefabPaths = new List<string>();
        foreach (var configPath in paths)
        {
            var config = AssetDatabase.LoadAssetAtPath<ScriptableObject>(configPath);
            if (config == null) continue;

            var property = new SerializedObject(config).FindProperty("parkedCarPrefabs");
            if (property == null || !property.isArray) continue;

            for (var i = 0; i < property.arraySize; i++)
            {
                var prefab = property.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                if (prefab == null) continue;
                var path = AssetDatabase.GetAssetPath(prefab);
                if (!string.IsNullOrEmpty(path) && !prefabPaths.Contains(path)) prefabPaths.Add(path);
            }
        }

        sb.Append("configs=").Append(paths.Count)
          .Append(" prefabs=").Append(prefabPaths.Count)
          .Append(" target=").Append(TargetMeters.ToString("F0")).Append("m\n");

        foreach (var path in prefabPaths) Patch(path, sb);

        return sb.ToString();
    }

    private static void Patch(string path, StringBuilder sb)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var group = contents.GetComponent<LODGroup>();
            if (group == null)
            {
                sb.Append("  SKIP (no LODGroup) ").Append(path).Append('\n');
                return;
            }

            var lods = group.GetLODs();
            if (lods == null || lods.Length == 0)
            {
                sb.Append("  SKIP (no LOD levels) ").Append(path).Append('\n');
                return;
            }

            var size = group.size;
            if (size <= 0.0001f)
            {
                sb.Append("  SKIP (size 0) ").Append(path).Append('\n');
                return;
            }

            var before = Achieved(size, lods[lods.Length - 1].screenRelativeTransitionHeight);
            var threshold = size * QualitySettings.lodBias / (2f * TanHalfFov * TargetMeters);

            lods[lods.Length - 1].screenRelativeTransitionHeight = threshold;
            group.SetLODs(lods);

            var after = Achieved(size, threshold);

            PrefabUtility.SaveAsPrefabAsset(contents, path);

            sb.Append("  ").Append(System.IO.Path.GetFileNameWithoutExtension(path))
              .Append(": size=").Append(size.ToString("F3"))
              .Append(" thr ").Append(lods[lods.Length - 1].screenRelativeTransitionHeight.ToString("F4"))
              .Append("  cull ").Append(before.ToString("F0")).Append("m -> ")
              .Append(after.ToString("F0")).Append('m').Append('\n');
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static float Achieved(float size, float threshold) =>
        threshold > 0.000001f
            ? size * QualitySettings.lodBias / (2f * TanHalfFov * threshold)
            : float.PositiveInfinity;
}
