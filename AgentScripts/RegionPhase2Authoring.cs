// RegionPhase2Authoring.cs
// Authors Assets/Resources/World/RegionRuntimeCatalog.asset - the runtime-reachable reference to the two
// region materialisation prefabs. Idempotent: re-running adopts the existing catalog and rewrites only the
// fields that are wrong.
//
// Outside Assets/ on purpose (AGENTS.md section 8 rule 2): a file under Assets/ is project source and would
// trigger a real recompile, which is the cost run_script exists to avoid.

using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.World.Regions;

public static class RegionPhase2Authoring
{
    private const string CatalogPath = "Assets/Resources/World/RegionRuntimeCatalog.asset";
    private const string SurvivorPrefabPath = "Assets/Survivor.prefab";
    private const string ZombiePrefabPath = "Assets/02_Shared/Prefabs/Systems/Zombies/Zombie Type1.prefab";

    public static string CreateRegionCatalog()
    {
        var survivorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SurvivorPrefabPath);
        if (survivorPrefab == null)
            return "FAILED: " + SurvivorPrefabPath + " not found.";

        var zombiePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath);
        if (zombiePrefab == null)
            return "FAILED: " + ZombiePrefabPath + " not found.";

        var survivor = survivorPrefab.GetComponent<Zombera.Systems.SurvivorController>();
        if (survivor == null)
            return "FAILED: " + SurvivorPrefabPath + " has no SurvivorController.";

        var zombie = zombiePrefab.GetComponent<Zombera.AI.ZombieController>();
        if (zombie == null)
            return "FAILED: " + ZombiePrefabPath + " has no ZombieController (or subclass).";

        var directory = Path.GetDirectoryName(CatalogPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(ToAbsolute(directory)))
            Directory.CreateDirectory(ToAbsolute(directory));

        var catalog = AssetDatabase.LoadAssetAtPath<RegionRuntimeCatalog>(CatalogPath);
        var created = catalog == null;

        if (created)
        {
            catalog = ScriptableObject.CreateInstance<RegionRuntimeCatalog>();
            AssetDatabase.CreateAsset(catalog, CatalogPath);
        }

        var changes = 0;
        changes += Assign(catalog, "survivorPrefab", survivor, "SurvivorController from " + survivorPrefab.name);
        changes += Assign(catalog, "zombiePrefab", zombie, "ZombieController from " + zombiePrefab.name);

        if (changes > 0)
        {
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
        }

        AssetDatabase.Refresh();

        var reloaded = AssetDatabase.LoadAssetAtPath<RegionRuntimeCatalog>(CatalogPath);

        return (created ? "CREATED " : "ADOPTED ") + CatalogPath +
               " changes=" + changes +
               " survivor=" + Describe(reloaded != null ? reloaded.SurvivorPrefab : null) +
               " zombie=" + Describe(reloaded != null ? reloaded.ZombiePrefab : null) +
               " resourcesLoad=" + Describe(RegionRuntimeCatalog.Load());
    }

    private static string Describe(UnityEngine.Object value)
    {
        return value == null ? "<NULL>" : value.GetType().Name + " '" + value.name + "'";
    }

    private static int Assign(UnityEngine.Object asset, string fieldName, UnityEngine.Object value, string label)
    {
        var serialized = new SerializedObject(asset);
        var property = serialized.FindProperty(fieldName);

        if (property == null) throw new InvalidOperationException("field '" + fieldName + "' not found on " + asset.GetType().Name);

        if (property.objectReferenceValue == value) return 0;

        property.objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log("[RegionPhase2Authoring] " + fieldName + " -> " + label);
        return 1;
    }

    private static string ToAbsolute(string assetRelativePath)
    {
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetRelativePath));
    }
}
