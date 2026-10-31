// Step 13 prefab/asset apply for F7. NOT part of the product diff: run it later with
//   unity command run_script --file tools/offline-combat/f7/editor/ApplyF7Prefabs.cs --entry ApplyF7Prefabs.Run
//
// It only ADDS missing wiring:
//   * CombatSwingAnimator on every prefab that carries ZombieAnimationController, PlayerAnimationController or
//     SurvivorController anywhere in its hierarchy (plus Assets/Survivor.prefab itself), never on a name;
//   * the Resources catalog asset from the code defaults when it does not exist.
// Prefab variants whose base already gets the component are skipped: adding to the base covers them
// (detected with PrefabUtility.GetPrefabAssetType == Variant plus the GetCorrespondingObjectFromSource chain).
// It is idempotent and logs the full target list; nothing else is saved.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Systems;

public static class ApplyF7Prefabs
{
    private const string CatalogFolder = "Assets/01_Game/05_Combat/Resources";
    private const string CatalogPath = CatalogFolder + "/CombatSwingCatalog.asset";
    private const string SurvivorPrefabPath = "Assets/Survivor.prefab";
    private const float WindupDistance = 1.6f;
    private const float CrossFadeSeconds = 0.04f;
    private const int MaxVariantDepth = 32;

    public static void Run()
    {
        var targets = FindTargetPrefabs();
        LogTargets(targets);

        var changed = 0;
        foreach (var target in targets)
            changed += EnsurePrefab(target.Path, target.Kind == TargetKind.Zombie);

        changed += EnsureCatalog();

        AssetDatabase.SaveAssets();
        Debug.Log($"[ApplyF7Prefabs] done: {changed} change(s) across {targets.Count} target prefab(s).");
    }

    /// <summary>
    ///     Every prefab under Assets/ whose hierarchy carries a zombie, player or attacking-survivor config.
    ///     Detection is by component, never by file name, so Zombie Type1.prefab (the UMA template) is included.
    /// </summary>
    private static List<PrefabTarget> FindTargetPrefabs()
    {
        var candidates = new List<PrefabTarget>();
        var targetPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!IsAssetsPrefab(path)) continue;

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null) continue;

            var kind = Classify(asset, path);
            if (kind == TargetKind.None) continue;

            candidates.Add(new PrefabTarget(path, kind));
            targetPaths.Add(path);
        }

        var kept = new List<PrefabTarget>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var basePath = TargetBaseOf(candidate.Path, targetPaths);
            if (basePath == null)
            {
                kept.Add(candidate);
                continue;
            }

            // The base prefab gets (or already has) the component; a variant must not also add it.
            Debug.Log($"[ApplyF7Prefabs] skipping variant {candidate.Path}: base {basePath} is a target");
        }

        kept.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return kept;
    }

    private static TargetKind Classify(GameObject asset, string path)
    {
        // Root or children: a prefab can carry its animation controller on a nested rig object.
        if (asset.GetComponentInChildren<ZombieAnimationController>(true) != null) return TargetKind.Zombie;
        if (asset.GetComponentInChildren<PlayerAnimationController>(true) != null) return TargetKind.Player;

        if (path == SurvivorPrefabPath) return TargetKind.Survivor;
        if (asset.GetComponentInChildren<SurvivorController>(true) != null) return TargetKind.Survivor;

        return TargetKind.None;
    }

    /// <summary>
    ///     Returns the first base prefab in the source chain that is itself a target, or null. A variant of a
    ///     model is not a variant (PrefabUtility reports Model/Regular), so the type check comes first.
    /// </summary>
    private static string TargetBaseOf(string path, HashSet<string> targetPaths)
    {
        var current = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (current == null || PrefabUtility.GetPrefabAssetType(current) != PrefabAssetType.Variant) return null;

        for (var depth = 0; depth < MaxVariantDepth && current != null; depth++)
        {
            var baseAsset = PrefabUtility.GetCorrespondingObjectFromSource(current);
            if (baseAsset == null) return null;

            var basePath = AssetDatabase.GetAssetPath(baseAsset);
            if (string.IsNullOrEmpty(basePath)) return null;
            if (!basePath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) return null;
            if (targetPaths.Contains(basePath)) return basePath;

            current = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
        }

        return null;
    }

    private static void LogTargets(List<PrefabTarget> targets)
    {
        Debug.Log($"[ApplyF7Prefabs] {targets.Count} prefab target(s) selected by component:");
        foreach (var target in targets)
            Debug.Log($"[ApplyF7Prefabs]   [{target.Kind}] {target.Path}");
    }

    private static bool IsAssetsPrefab(string path)
    {
        return !string.IsNullOrEmpty(path)
               && path.StartsWith("Assets/", StringComparison.Ordinal)
               && !path.StartsWith("Packages/", StringComparison.Ordinal)
               && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
    }

    private static int EnsurePrefab(string path, bool isZombie)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null)
        {
            Debug.LogWarning($"[ApplyF7Prefabs] missing prefab: {path}");
            return 0;
        }

        var root = PrefabUtility.LoadPrefabContents(path);
        if (root == null)
        {
            Debug.LogWarning($"[ApplyF7Prefabs] could not load prefab contents: {path}");
            return 0;
        }

        var changes = 0;
        try
        {
            var swing = root.GetComponent<CombatSwingAnimator>();
            if (swing == null)
            {
                swing = root.AddComponent<CombatSwingAnimator>();
                changes++;
                Debug.Log($"[ApplyF7Prefabs] added CombatSwingAnimator to {path}");
            }
            else
            {
                Debug.Log($"[ApplyF7Prefabs] {path} already has CombatSwingAnimator");
            }

            // Zombies play only through ZombieAnimationController's distance-gated adapter; the player and
            // survivor let the component react to the event itself.
            swing.ConfigurePlayback(CrossFadeSeconds, WindupDistance, !isZombie);

            if (changes > 0)
            {
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log($"[ApplyF7Prefabs] saved {path}");
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        return changes;
    }

    private static int EnsureCatalog()
    {
        if (AssetDatabase.LoadAssetAtPath<CombatSwingCatalogAsset>(CatalogPath) != null)
        {
            Debug.Log($"[ApplyF7Prefabs] catalog already exists: {CatalogPath}");
            return 0;
        }

        EnsureFolder("Assets");
        EnsureFolder("Assets/01_Game");
        EnsureFolder("Assets/01_Game/05_Combat");
        EnsureFolder(CatalogFolder);

        var catalog = ScriptableObject.CreateInstance<CombatSwingCatalogAsset>();
        catalog.Initialize(CombatSwingCatalog.CreateDefaultRows(), CombatSwingCatalog.ZombieAltAttackChance);
        AssetDatabase.CreateAsset(catalog, CatalogPath);
        Debug.Log($"[ApplyF7Prefabs] created {CatalogPath} with {catalog.Rows.Length} rows");
        return 1;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;

        var parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
        var leaf = System.IO.Path.GetFileName(path);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(leaf)) return;

        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    private enum TargetKind
    {
        None,
        Zombie,
        Player,
        Survivor
    }

    private sealed class PrefabTarget
    {
        public PrefabTarget(string path, TargetKind kind)
        {
            Path = path;
            Kind = kind;
        }

        public string Path { get; }
        public TargetKind Kind { get; }
    }
}
