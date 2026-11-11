#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     Every theoretical piece id the layout plan asks for, resolved against LayoutKitFolder.
        ///     A missing piece fails generation with the whole list; nothing is substituted or scaled.
        /// </summary>
        private static bool TryLoadLayoutKit(
            LayoutPlan plan, string kitFolder, out Dictionary<string, GameObject> kit, out string error)
        {
            kit = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            error = null;
            var folder = string.IsNullOrWhiteSpace(kitFolder)
                ? new GeneratorSettings().LayoutKitFolder
                : kitFolder.Trim().TrimEnd('/', '\\');
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var level in plan.Levels)
            {
                foreach (var run in level.Runs)
                foreach (var piece in run.Pieces)
                    keys.Add(piece.Key);
                foreach (var tile in level.FloorTiles)
                    keys.Add(tile.Key);
                foreach (var tile in level.CeilingTiles)
                    keys.Add(tile.Key);
            }

            foreach (var placement in plan.ShellPieces)
                keys.Add(placement.Key);

            var missing = new List<string>();
            foreach (var key in keys)
            {
                var path = CombinePrefabPath(folder, key + ".prefab");
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    missing.Add(path);
                else
                    kit[key] = prefab;
            }

            if (missing.Count == 0)
                return true;
            error = "Missing layout kit prefabs (" + missing.Count + "):\n- " +
                    string.Join("\n- ", missing);
            return false;
        }
    }
}
#endif
