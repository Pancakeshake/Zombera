#if UNITY_EDITOR
// PlayerOutfitPoolBuilder.cs
// Bakes the player's random-outfit pool from the shipped wardrobe recipes.
//
// THE POOL IS BUILT AT BAKE TIME, NOT AT RUNTIME. Every UMAWardrobeRecipe under the clothing root is scanned,
// the shared deny-list (<see cref="WardrobeRecipeRules" />) and slot rules are applied, and the surviving rows
// are written to one ScriptableObject in Resources. Only recipes registered in UMAAssetIndexer can resolve by
// name at runtime, so an unregistered recipe is skipped and logged instead of producing a pool row that would
// silently fail.

using System;
using System.Collections.Generic;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.AI;

namespace Zombera.Editor
{
    /// <summary>Builds <see cref="PlayerOutfitPool" /> from the wardrobe recipes that actually ship.</summary>
    public static class PlayerOutfitPoolBuilder
    {
        public const string ClothingRoot = "Assets/01_Game/03_Characters/Clothing";
        public const string PoolFolder = "Assets/01_Game/03_Characters/Resources";

        public const string PoolPath = PoolFolder + "/PlayerOutfitPool.asset";

        private const string TorsoTag = "Torso";

        [MenuItem("Zombera/Zombies/Rebuild Player Outfit Pool")]
        public static void RebuildFromMenu()
        {
            var entries = Rebuild();
            Debug.Log("[PlayerOutfitPoolBuilder] menu rebuild wrote " + entries.Count + " entries.");
        }

        /// <summary>
        ///     Scans the clothing root, rewrites <see cref="PoolPath" /> and returns the rows that were written.
        ///     Safe to call from an editor script; never runs in play mode or a batch build.
        /// </summary>
        public static List<PlayerOutfitPoolEntry> Rebuild()
        {
            var entries = new List<PlayerOutfitPoolEntry>();
            var indexer = UMAAssetIndexer.Instance;
            if (indexer == null)
            {
                Debug.LogWarning("[PlayerOutfitPoolBuilder] UMAAssetIndexer.Instance is null; pool not rebuilt.");
                return entries;
            }

            var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe", new[] { ClothingRoot });
            for (var i = 0; i < guids.Length; i++)
                TryAddRecipe(guids[i], indexer, entries);

            entries.Sort((left, right) => string.CompareOrdinal(left.recipeName, right.recipeName));
            WritePool(entries);
            return entries;
        }

        private static void TryAddRecipe(string guid, UMAAssetIndexer indexer, List<PlayerOutfitPoolEntry> entries)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
            if (recipe == null || recipe.disabled) return;

            var itemName = WardrobeRecipeRules.ToItemName(recipe.name);
            if (WardrobeRecipeRules.IsDenied(itemName)) return;
            if (!IsGarmentSlot(recipe.wardrobeSlot)) return;

            if (!indexer.HasAsset<UMAWardrobeRecipe>(recipe.name))
            {
                Debug.LogWarning("[PlayerOutfitPoolBuilder] skipping '" + recipe.name + "' at " + path +
                                 ": not registered in UMAAssetIndexer, so it cannot resolve by name at runtime.");
                return;
            }

            entries.Add(new PlayerOutfitPoolEntry
            {
                recipeName = recipe.name,
                wardrobeSlot = recipe.wardrobeSlot,
                races = CopyRaces(recipe),
                hidesTorso = HidesTorso(recipe)
            });
        }

        private static bool IsGarmentSlot(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return false;
            if (string.Equals(slot, "None", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(slot, "Hair", StringComparison.OrdinalIgnoreCase)) return false;

            return !string.Equals(slot, "Beard", StringComparison.OrdinalIgnoreCase);
        }

        private static string[] CopyRaces(UMAWardrobeRecipe recipe)
        {
            if (recipe.compatibleRaces == null || recipe.compatibleRaces.Count == 0)
                return Array.Empty<string>();

            var races = new string[recipe.compatibleRaces.Count];
            for (var i = 0; i < races.Length; i++) races[i] = recipe.compatibleRaces[i];
            return races;
        }

        private static bool HidesTorso(UMAWardrobeRecipe recipe)
        {
            var tags = recipe.HideTags;
            if (tags == null) return false;

            for (var i = 0; i < tags.Count; i++)
                if (string.Equals(tags[i], TorsoTag, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        private static void WritePool(List<PlayerOutfitPoolEntry> entries)
        {
            if (entries.Count == 0)
            {
                Debug.LogWarning("[PlayerOutfitPoolBuilder] no resolvable recipes found; " + PoolPath +
                                 " was left untouched.");
                return;
            }

            EnsurePoolFolder();

            var pool = AssetDatabase.LoadAssetAtPath<PlayerOutfitPool>(PoolPath);
            if (pool == null)
            {
                pool = ScriptableObject.CreateInstance<PlayerOutfitPool>();
                AssetDatabase.CreateAsset(pool, PoolPath);
            }

            pool.SetEntries(entries);
            EditorUtility.SetDirty(pool);
            // Scoped save: a project-wide SaveAssets() would flush other sessions' dirty assets in the shared editor.
            AssetDatabase.SaveAssetIfDirty(pool);
        }

        private static void EnsurePoolFolder()
        {
            if (AssetDatabase.IsValidFolder(PoolFolder)) return;

            var parent = PoolFolder.Substring(0, PoolFolder.LastIndexOf('/'));
            var leaf = PoolFolder.Substring(PoolFolder.LastIndexOf('/') + 1);
            if (!AssetDatabase.IsValidFolder(parent)) AssetDatabase.CreateFolder(
                parent.Substring(0, parent.LastIndexOf('/')),
                parent.Substring(parent.LastIndexOf('/') + 1));

            AssetDatabase.CreateFolder(parent, leaf);
        }
    }

    /// <summary>One pool rebuild per quiet import batch of wardrobe recipes.</summary>
    public sealed class PlayerOutfitPoolWatcher : AssetPostprocessor
    {
        private const string ClothingPrefix = PlayerOutfitPoolBuilder.ClothingRoot + "/";
        private const string RecipeSuffix = "_Recipe.asset";

        // Imports arrive one callback (and often one frame) at a time; waiting for quiet collapses them.
        private const double DebounceSeconds = 0.5;

        private static double _rebuildAfter;
        private static bool _scheduled;

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (!AnyRecipe(importedAssets) &&
                !AnyRecipe(deletedAssets) &&
                !AnyRecipe(movedAssets) &&
                !AnyRecipe(movedFromAssetPaths))
                return;

            ScheduleRebuild();
        }

        private static bool AnyRecipe(string[] paths)
        {
            if (paths == null) return false;

            for (var i = 0; i < paths.Length; i++)
                if (IsRecipe(paths[i]))
                    return true;

            return false;
        }

        private static bool IsRecipe(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (!path.EndsWith(RecipeSuffix, StringComparison.OrdinalIgnoreCase)) return false;

            return path.StartsWith(ClothingPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static void ScheduleRebuild()
        {
            if (ShouldSkip()) return;

            // Re-arm the deadline on every import; the first scheduled call keeps polling until quiet.
            _rebuildAfter = EditorApplication.timeSinceStartup + DebounceSeconds;
            if (_scheduled) return;

            _scheduled = true;
            EditorApplication.delayCall += FlushRebuild;
        }

        private static void FlushRebuild()
        {
            if (EditorApplication.timeSinceStartup < _rebuildAfter)
            {
                EditorApplication.delayCall += FlushRebuild;
                return;
            }

            _scheduled = false;
            if (ShouldSkip()) return;

            try
            {
                var entries = PlayerOutfitPoolBuilder.Rebuild();
                Debug.Log("[PlayerOutfitPoolWatcher] player outfit pool rebuilt: " + entries.Count + " entries.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[PlayerOutfitPoolWatcher] pool rebuild failed: " + exception.Message);
            }
        }

        private static bool ShouldSkip()
        {
            if (Application.isBatchMode || BuildPipeline.isBuildingPlayer) return true;
            return EditorApplication.isPlayingOrWillChangePlaymode;
        }
    }
}
#endif
