#region

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.AI;
using Zombera.Data;

#endregion

namespace Zombera.Editor
{
    /// <summary>
    ///     Pairs every <see cref="ZombieType" /> asset with the zombie variant prefab that represents it.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. <c>ZombieSpawner</c> spawns the prefab authored on the type asset, so without this
    ///     assignment every type falls back to one shared default prefab and the variants are unreachable.
    ///     Doing it here (rather than by hand in the Inspector) keeps the rule in one place and makes it
    ///     re-runnable after new zombie art lands.
    ///
    ///     THE PAIRING RULE IS NAME-BASED, deliberately: a type is <c>ZT_&lt;Token&gt;_&lt;Archetype&gt;</c> and its
    ///     variant prefab is a <c>Zombie_*</c> prefab in the same folder whose name contains that token. Every
    ///     current type resolves this way; the generic <c>ZT_Tier1_Shambler</c> has no variant of its own and is
    ///     pointed at the shared tier-1 prefab instead, so that type stays explicit rather than implicit.
    /// </remarks>
    public static class ZombieTypePrefabAssignmentTool
    {
        private const string ZombieRootFolder = "Assets/01_Game/04_Zombies/Assets";

        /// <summary>The shared zombie prefab, used by the generic tier-1 type that has no variant art.</summary>
        private const string Tier1PrefabPath = "Assets/02_Shared/Prefabs/Systems/Zombies/Zombie Type1.prefab";

        private const string Tier1Token = "tier1";

        [MenuItem("Tools/World/Zombies/Assign Prefabs On ZombieType Assets", priority = -499)]
        private static void AssignPrefabsMenu()
        {
            Debug.Log("[ZombieTypePrefabAssignmentTool] " + AssignPrefabsFromVariantFolders());
        }

        /// <summary>
        ///     Assigns the matching variant prefab to every ZombieType asset under the zombie folder.
        ///     Returns a one-line summary; unmatched types keep whatever they had.
        /// </summary>
        public static string AssignPrefabsFromVariantFolders()
        {
            if (!AssetDatabase.IsValidFolder(ZombieRootFolder))
                return "skipped: missing folder " + ZombieRootFolder;

            var assigned = 0;
            var alreadyCorrect = 0;
            var unmatched = new List<string>();

            var typeGuids = AssetDatabase.FindAssets("t:ZombieType", new[] { ZombieRootFolder });

            foreach (var guid in typeGuids)
            {
                var typePath = AssetDatabase.GUIDToAssetPath(guid);
                var zombieType = AssetDatabase.LoadAssetAtPath<ZombieType>(typePath);
                if (zombieType == null) continue;

                var prefabRoot = ResolvePrefabFor(zombieType.name, typePath);
                if (prefabRoot == null)
                {
                    unmatched.Add(zombieType.name);
                    continue;
                }

                if (AssignPrefab(zombieType, prefabRoot)) assigned++;
                else alreadyCorrect++;
            }

            if (assigned > 0) AssetDatabase.SaveAssets();

            var summary = $"ZombieType prefabs: {assigned} assigned, {alreadyCorrect} already correct, " +
                          $"{unmatched.Count} unmatched, {typeGuids.Length} type asset(s) scanned";

            if (unmatched.Count > 0) summary += " | unmatched: " + string.Join(", ", unmatched);

            return summary;
        }

        private static bool AssignPrefab(ZombieType zombieType, GameObject prefabRoot)
        {
            var serializedType = new SerializedObject(zombieType);
            var prefabProperty = serializedType.FindProperty("prefab");

            if (prefabProperty == null)
            {
                Debug.LogError("[ZombieTypePrefabAssignmentTool] ZombieType has no 'prefab' field to assign.");
                return false;
            }

            if (prefabProperty.objectReferenceValue == prefabRoot) return false;

            prefabProperty.objectReferenceValue = prefabRoot;
            serializedType.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(zombieType);
            return true;
        }

        private static GameObject ResolvePrefabFor(string typeName, string typeAssetPath)
        {
            var token = ResolveTypeToken(typeName);

            if (!string.IsNullOrEmpty(token) && token.Equals(Tier1Token, StringComparison.OrdinalIgnoreCase))
                return AssetDatabase.LoadAssetAtPath<GameObject>(Tier1PrefabPath);

            if (string.IsNullOrEmpty(token)) return null;

            // Same folder first: every variant currently sits beside its type asset, so this is the
            // intended hit and the tree-wide search below is only a safety net.
            var ownFolder = Path.GetDirectoryName(typeAssetPath)?.Replace("\\", "/");
            var sameFolderHit = FindVariantPrefabIn(ownFolder, token);
            if (sameFolderHit != null) return sameFolderHit;

            return FindVariantPrefabIn(ZombieRootFolder, token);
        }

        /// <summary>Extracts the distinctive token from <c>ZT_Token_Archetype</c>, lowercased.</summary>
        private static string ResolveTypeToken(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName)) return null;

            var parts = typeName.Split('_');
            return parts.Length >= 3 ? parts[1] : null;
        }

        private static GameObject FindVariantPrefabIn(string folderPath, string token)
        {
            if (string.IsNullOrEmpty(folderPath) || !AssetDatabase.IsValidFolder(folderPath)) return null;

            var prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { folderPath });

            foreach (var guid in prefabGuids)
            {
                var prefabPath = AssetDatabase.GUIDToAssetPath(guid);
                var fileName = Path.GetFileNameWithoutExtension(prefabPath);

                if (string.IsNullOrEmpty(fileName)) continue;
                if (fileName.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0) continue;

                var prefabRoot = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

                // A name match alone is not enough: the reference has to be spawnable as a zombie, or the
                // spawner would log a missing-controller warning at play time instead of failing here.
                if (prefabRoot == null || !prefabRoot.TryGetComponent(out ZombieController _)) continue;

                return prefabRoot;
            }

            return null;
        }
    }
}
