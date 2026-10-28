#if UNITY_EDITOR
// ZombieTwinFolderWatcher.cs
// Keeps the zombie body catalogue in step with the twins folder: any .prefab added, deleted or moved
// under Twins/ schedules one debounced rebuild. The twin bake is skipped because its stepper already
// rebuilds once at the end; play mode and batch builds never rebuild.

using System;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>One catalogue rebuild per quiet import batch over <see cref="UmaCivilianBaker.ZombieTwinsFolder" />.</summary>
    public sealed class ZombieTwinFolderWatcher : AssetPostprocessor
    {
        private const string TwinsPrefix = UmaCivilianBaker.ZombieTwinsFolder + "/";
        private const string PrefabSuffix = ".prefab";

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
            if (!AnyTwinPrefab(importedAssets) &&
                !AnyTwinPrefab(deletedAssets) &&
                !AnyTwinPrefab(movedAssets) &&
                !AnyTwinPrefab(movedFromAssetPaths))
                return;

            // A twin set rebuilds itself at FinishZombieTwins, once, after its last prefab.
            if (UmaCivilianBaker.IsZombieTwinBakeInProgress) return;

            ScheduleRebuild();
        }

        private static bool AnyTwinPrefab(string[] paths)
        {
            if (paths == null) return false;

            for (var i = 0; i < paths.Length; i++)
                if (IsTwinPrefab(paths[i]))
                    return true;

            return false;
        }

        private static bool IsTwinPrefab(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (!path.EndsWith(PrefabSuffix, StringComparison.OrdinalIgnoreCase)) return false;

            return path.StartsWith(TwinsPrefix, StringComparison.OrdinalIgnoreCase);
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
                Debug.Log("[ZombieTwinFolderWatcher] " + UmaCivilianBaker.RebuildZombieCatalog());
                var outfitEntries = BakedBodyOutfitTableBuilder.Rebuild();
                Debug.Log("[ZombieTwinFolderWatcher] baked outfit table rebuilt: " + outfitEntries.Count + " entries.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[ZombieTwinFolderWatcher] catalogue rebuild failed: " + exception.Message);
            }
        }

        private static bool ShouldSkip()
        {
            if (Application.isBatchMode || BuildPipeline.isBuildingPlayer) return true;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return true;

            return UmaCivilianBaker.IsZombieTwinBakeInProgress;
        }
    }
}
#endif
