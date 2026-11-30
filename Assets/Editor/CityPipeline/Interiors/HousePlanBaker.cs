// Bakes a HousePlanAsset plus its storey chunk prefabs from every modular building prefab (design §1.1, §9).
// One prefab per loop iteration, imports batched across the run, idempotent: re-running rewrites the same assets.
// Everything else lives in the sibling partials (.Prefabs = hierarchy walk, .Chunks = split/save, .Assets = asset I/O).

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    /// <summary>Editor-side plan and storey-chunk baker. Call <see cref="BakeAll"/> from a script or the menu.</summary>
    public static partial class HousePlanBaker
    {
        private const string SourceRoot = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
        private const string ChunkRoot = "Assets/02_Shared/Proxies/HouseChunks";

        [MenuItem("Tools/World/House Interiors/Bake Plans + Storey Chunks")]
        private static void BakeAllMenu()
        {
            var summary = BakeAll();
            Debug.Log("[HousePlanBaker] " + summary);
        }

        /// <summary>Bakes every source prefab and returns a one-line summary (failures are named, never hidden).</summary>
        public static string BakeAll()
        {
            if (!AssetDatabase.IsValidFolder(SourceRoot))
                return "source folder not found: " + SourceRoot;

            InteriorBindingsAssetSync.SyncIfChanged(true);
            var summary = BakePaths(CollectPrefabPaths());

            // The chunk prefabs only exist as imported assets now, so the references the bake wrote are null.
            // Relink outside StartAssetEditing, then persist the corrected plan assets.
            var relink = RelinkChunks();
            // Stamping must follow the source re-save's import, or the stamp is the pre-save hash.
            var stamped = StampBaked(summary);
            AssetDatabase.SaveAssets();
            return summary + " | " + relink + " | stamped=" + stamped;
        }

        /// <summary>
        ///     One batched bake pass over exactly these sources, shared by <see cref="BakeAll"/> and the freshness
        ///     repair. The caller relinks and saves afterwards.
        /// </summary>
        private static BakeSummary BakePaths(List<string> paths)
        {
            var showProgress = !Application.isBatchMode;
            var summary = new BakeSummary();
            AssetDatabase.StartAssetEditing();
            try
            {
                for (var i = 0; i < paths.Count; i++)
                {
                    if (showProgress)
                        EditorUtility.DisplayProgressBar("House interiors", paths[i], (i + 1f) / paths.Count);
                    BakeOne(paths[i], summary);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                if (showProgress) EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }

            return summary;
        }

        private static void BakeOne(string prefabPath, BakeSummary summary)
        {
            GameObject contents = null;
            try
            {
                contents = PrefabUtility.LoadPrefabContents(prefabPath);
                if (contents == null)
                {
                    summary.AddFailure(prefabPath, "could not load prefab contents");
                    return;
                }

                if (!TryExtract(contents, out var walk, out var plan, out var reason))
                {
                    summary.AddFailure(prefabPath, reason);
                    return;
                }

                var wallEdges = HouseWallEdgePlan.Build(walk, plan);
                if (!TrySaveChunks(contents, walk, plan, prefabPath, summary, wallEdges,
                        out var chunks, out reason))
                {
                    summary.AddFailure(prefabPath, reason);
                    return;
                }

                if (!TryWritePlanAsset(prefabPath, plan, chunks, out var asset, out reason))
                {
                    summary.AddFailure(prefabPath, reason);
                    return;
                }

                if (!TryBindSourceIdentity(contents, prefabPath, asset, out reason))
                {
                    summary.AddFailure(prefabPath, reason);
                    return;
                }

                summary.AddWallEdges(prefabPath, wallEdges);
                summary.Baked++;
                summary.BakedPaths.Add(prefabPath);
            }
            catch (Exception exception)
            {
                summary.AddFailure(prefabPath, exception.Message);
            }
            finally
            {
                if (contents != null) PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static List<string> CollectPrefabPaths()
        {
            var paths = new List<string>();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { SourceRoot });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) &&
                    path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static string ResolveChunkFolder(string prefabPath)
        {
            var relative = prefabPath.Substring(SourceRoot.Length).TrimStart('/');
            var directory = Path.GetDirectoryName(relative);
            directory = string.IsNullOrEmpty(directory) ? string.Empty : directory.Replace('\\', '/');
            return directory.Length == 0 ? ChunkRoot : ChunkRoot + "/" + directory;
        }

        /// <summary>
        ///     Creates the folder on disk. Inside StartAssetEditing a folder made by AssetDatabase.CreateFolder is not
        ///     a valid folder until import, so every later call created a "HouseChunks N" sibling (191 empty ones).
        ///     The disk directory is imported with the assets at StopAssetEditing.
        /// </summary>
        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            if (!folder.Replace('\\', '/').StartsWith("Assets/", StringComparison.Ordinal)) return;
            Directory.CreateDirectory(folder);
        }

        /// <summary>Mutable run totals; <see cref="ToString"/> is the string <see cref="BakeAll"/> returns.</summary>
        private sealed class BakeSummary
        {
            internal int Baked;
            internal int Chunks;
            internal int WallEdgesTagged;
            internal int WallEdgesUnmapped0;
            internal int WallEdgesMulti;
            internal readonly List<string> Failures = new();
            internal readonly List<string> BakedPaths = new();
            internal readonly List<string> WallEdgeHouses = new();

            internal void AddFailure(string prefabPath, string reason)
            {
                var line = Path.GetFileName(prefabPath) + ": " + reason;
                Failures.Add(line);
                Debug.LogWarning("[HousePlanBaker] skipped " + line);
            }

            internal void AddWallEdges(string prefabPath, HouseWallEdgePlan plan)
            {
                var tagged = plan != null ? plan.Tagged : 0;
                var unmapped0 = plan != null ? plan.Unmapped0 : 0;
                var multi = plan != null ? plan.Multi : 0;
                WallEdgesTagged += tagged;
                WallEdgesUnmapped0 += unmapped0;
                WallEdgesMulti += multi;
                WallEdgeHouses.Add(Path.GetFileName(prefabPath) + " " + FormatWallEdges(tagged, unmapped0, multi));
            }

            private static string FormatWallEdges(int tagged, int unmapped0, int multi) =>
                "wallEdges tagged=" + tagged + " unmapped0=" + unmapped0 + " multi=" + multi;

            public override string ToString()
            {
                var totals = FormatWallEdges(WallEdgesTagged, WallEdgesUnmapped0, WallEdgesMulti);
                var text = "baked=" + Baked + " chunks=" + Chunks + " failed=" + Failures.Count
                           + " " + totals
                           + (Failures.Count == 0 ? string.Empty : " | " + string.Join("; ", Failures));
                return WallEdgeHouses.Count == 0
                    ? text
                    : text + " | walls: " + string.Join("; ", WallEdgeHouses);
            }
        }
    }
}
#endif
