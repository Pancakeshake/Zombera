#if UNITY_EDITOR
// BuildingRoomVisualStripTool.cs
// Removes the baked ROOM FLOOR VISUAL quads ("RoomVis_*") from the assembled building prefabs.
//
// WHAT THEY ARE. ModularSingleLevelHouseGeneratorTool.CreateRoomFloorVisuals bakes a transparent coloured
// quad per room cell into each building prefab - one mesh per room, tinted by RoomType with a per-instance
// hue jitter - described in its own doc comment as "similar to city district lot fills". A CityCore 6x4
// prefab carries 347 of them out of 2,243 renderers (15%). Each one also arrives as a BAKED SUB-ASSET of
// the prefab: the mesh via AddObjectToAsset and the transparent unlit material with it.
//
// WHY THEY GO. Nothing in the project reads them (no reference to RoomVis_ / RoomCells_ / RoomQuad_ /
// RoomMat_ outside the generator that creates them), they carry no collider, and they are transparent, so
// each is a full overdraw draw call with ZWrite off. The room data that IS used at runtime is a DIFFERENT
// object: Zombera.Data.RoomVolume, attached to the "<Room>_L<n>" labels that CreateRoomLabels emits, and
// read by ZombieManager.SpawnPlacementNavMesh to keep spawns out of room interiors. Those labels are NOT
// touched here and are not created by the visual pass.
//
// WHY THE PREFABS AND NOT THE SCENE. In the built world these quads are invisible anyway: the city places
// the PROXY prefabs (measured: Commercial_Kitchen_5x4_77a80e89_Proxy(Clone), 15 renderers, 0 RoomVis), and
// the proxy bake already omits them. They come back the moment a proxy swaps to the full building at
// runtime (StreamedCityBuildingProxySwap, within proxySwapDistanceMeters), which is where they would cost
// draws. So the fix belongs in the prefab.
//
// IDEMPOTENT AND RESUMABLE. A prefab with no RoomVis_* children is skipped without being rewritten, and the
// run is capped by MaxPrefabsPerRun so it can be re-run to continue where it left off.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Strips the generator's debug RoomVis quads (and their baked sub-assets) from building prefabs.</summary>
    public static class BuildingRoomVisualStripTool
    {
        private const string MenuPath =
            "Tools/Build/Mod Kits/Building Generator/Strip Room Floor Visuals";

        /// <summary>Child objects the generator names for its per-room coloured quads.</summary>
        private const string RoomVisualPrefix = "RoomVis_";

        /// <summary>
        ///     Operation budget. Each prefab is loaded whole (a CityCore 6x4 is ~7,500 transforms), so this
        ///     bounds one editor job's wall time instead of hoping a full sweep finishes quickly.
        /// </summary>
        private const int MaxPrefabsPerRun = 400;

        /// <summary>Queues the strip pass over the PRODUCTION building folder.</summary>
        public static string QueueStripRoomVisuals()
        {
            if (EditorJobQueue.TryBegin("strip building room visuals", RunProduction, out var error))
                return "QUEUED 'strip building room visuals' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        /// <summary>
        ///     Queues the same pass over EVERY folder that can hold an assembled building, not just the
        ///     production catalog. The first run covered only Buildings_Modular_Complete, which left three
        ///     prefabs elsewhere still carrying quads: two shop-glass experiments under
        ///     <c>02_Shared/Buildings</c> and one under <c>Prefabs/Building</c> that the generator did not
        ///     emit into the production set. A proxy for one of them had already baked a room material into
        ///     its proxy mesh.
        /// </summary>
        public static string QueueStripRoomVisualsEverywhere()
        {
            if (EditorJobQueue.TryBegin("strip building room visuals (all folders)", RunAllBuildingFolders, out var error))
                return "QUEUED 'strip building room visuals (all folders)' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        private static EditorJobResult RunProduction() => Run(new[]
        {
            ModularSingleLevelHouseGeneratorTool.DefaultOutputFolder
        });

        private static EditorJobResult RunAllBuildingFolders() => Run(new[]
        {
            ModularSingleLevelHouseGeneratorTool.DefaultOutputFolder,
            "Assets/02_Shared/Buildings",
            "Assets/02_Shared/Prefabs/Building"
        });

        private static EditorJobResult Run(string[] roots)
        {
            var report = new StringBuilder();
            var paths = new List<string>();
            var seenPaths = new HashSet<string>();
            for (var r = 0; r < roots.Length; r++)
            {
                var root = roots[r];
                if (!AssetDatabase.IsValidFolder(root))
                {
                    report.AppendLine("folder not found (skipped): " + root);
                    continue;
                }

                var found = BuildingProxyBaker.CollectSourcePrefabPaths(root);
                var added = 0;
                for (var i = 0; i < found.Count; i++)
                    if (seenPaths.Add(found[i]))
                    {
                        paths.Add(found[i]);
                        added++;
                    }

                report.AppendLine("folder " + root + ": prefabs=" + found.Count + " new=" + added);
            }

            if (paths.Count == 0)
                return EditorJobResult.Failure("no building prefabs found in any of the given folders");

            report.AppendLine("prefabs to scan=" + paths.Count + " budget=" + MaxPrefabsPerRun);

            var budget = Mathf.Min(paths.Count, MaxPrefabsPerRun);
            var stripped = 0;
            var alreadyClean = 0;
            var failed = 0;
            var quads = 0;
            var meshes = 0;
            var materials = 0;

            for (var i = 0; i < budget; i++)
            {
                var path = paths[i];
                if (!TryStripPrefab(path, out var removedQuads, out var removedMeshes, out var removedMaterials,
                        out var failure))
                {
                    report.AppendLine("FAILED " + path + ": " + failure);
                    failed++;
                    continue;
                }

                if (removedQuads == 0)
                {
                    alreadyClean++;
                    continue;
                }

                stripped++;
                quads += removedQuads;
                meshes += removedMeshes;
                materials += removedMaterials;
                report.AppendLine("  " + ShortName(path) + ": quads=" + removedQuads + " meshes=" + removedMeshes +
                                  " materials=" + removedMaterials);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            report.AppendLine();
            report.AppendLine("prefabsStripped=" + stripped + " alreadyClean=" + alreadyClean + " failed=" + failed);
            report.AppendLine("removed: quads=" + quads + " subAssetMeshes=" + meshes + " subAssetMaterials=" + materials);
            if (paths.Count > budget)
                report.AppendLine("NOT PROCESSED (re-run to continue): " + (paths.Count - budget) + " prefab(s)");
            report.AppendLine();
            report.AppendLine("ACTION REQUIRED: the building PROXIES bake these sub-assets as their submesh materials,");
            report.AppendLine("so removing them here leaves NULL material slots in every proxy of the buildings stripped.");
            report.AppendLine("Measured once: 286 such slots across 37 proxies. Run 'Rebuild All Building Proxies' after");
            report.AppendLine("this pass - it re-bakes from the cleaned sources and drops the stale proxies as orphans.");

            return failed == 0
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure(failed + " prefab(s) failed", report.ToString());
        }

        /// <summary>File name only, to keep the report readable.</summary>
        private static string ShortName(string assetPath) => assetPath.Substring(assetPath.LastIndexOf('/') + 1);

        /// <summary>
        ///     Destroys every <c>RoomVis_*</c> child of the prefab and then removes the meshes and materials
        ///     those children owned from the prefab's own sub-asset list. Returns false with a reason on error.
        /// </summary>
        private static bool TryStripPrefab(
            string assetPath, out int removedQuads, out int removedMeshes, out int removedMaterials, out string failure)
        {
            removedQuads = 0;
            removedMeshes = 0;
            removedMaterials = 0;
            failure = null;

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(assetPath);
                if (root == null)
                {
                    failure = "could not load prefab contents";
                    return false;
                }

                var doomed = CollectRoomVisualObjects(root);
                if (doomed.Count == 0)
                    return true;

                var ownedMeshes = new HashSet<Mesh>();
                var ownedMaterials = new HashSet<Material>();
                for (var i = 0; i < doomed.Count; i++)
                {
                    var filter = doomed[i].GetComponent<MeshFilter>();
                    if (filter != null && filter.sharedMesh != null)
                        ownedMeshes.Add(filter.sharedMesh);

                    var renderer = doomed[i].GetComponent<Renderer>();
                    if (renderer != null && renderer.sharedMaterial != null)
                        ownedMaterials.Add(renderer.sharedMaterial);
                }

                for (var i = 0; i < doomed.Count; i++)
                    Object.DestroyImmediate(doomed[i].gameObject, true);

                removedQuads = doomed.Count;
                PrefabUtility.SaveAsPrefabAsset(root, assetPath);

                // Only after the prefab no longer references them is it safe to drop the sub-assets, and only
                // when nothing left in the prefab still points at one.
                removedMeshes = RemoveUnreferenced(root, assetPath, ownedMeshes);
                removedMaterials = RemoveUnreferenced(root, assetPath, ownedMaterials);
                return true;
            }
            catch (System.Exception exception)
            {
                failure = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                if (root != null)
                    PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static List<Transform> CollectRoomVisualObjects(GameObject root)
        {
            var transforms = root.GetComponentsInChildren<Transform>(true);
            var doomed = new List<Transform>();
            for (var i = 0; i < transforms.Length; i++)
            {
                var candidate = transforms[i];
                if (candidate != null && candidate.gameObject != root &&
                    candidate.name.StartsWith(RoomVisualPrefix, System.StringComparison.Ordinal))
                    doomed.Add(candidate);
            }

            return doomed;
        }

        /// <summary>
        ///     Deletes the given sub-assets from <paramref name="assetPath"/> when this prefab is their home
        ///     and no surviving renderer or mesh filter still uses one. Returns how many were deleted.
        /// </summary>
        private static int RemoveUnreferenced<T>(GameObject root, string assetPath, HashSet<T> candidates)
            where T : Object
        {
            var removed = 0;
            foreach (var candidate in candidates)
            {
                if (candidate == null)
                    continue;

                // Never delete an asset that lives somewhere else (a shared project mesh/material).
                if (!string.Equals(AssetDatabase.GetAssetPath(candidate), assetPath,
                        System.StringComparison.OrdinalIgnoreCase))
                    continue;

                if (IsStillReferenced(root, candidate))
                    continue;

                AssetDatabase.RemoveObjectFromAsset(candidate);
                Object.DestroyImmediate(candidate, true);
                removed++;
            }

            return removed;
        }

        private static bool IsStillReferenced(GameObject root, Object asset)
        {
            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < filters.Length; i++)
                if (filters[i] != null && object.ReferenceEquals(filters[i].sharedMesh, asset))
                    return true;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
                if (renderers[i] != null && object.ReferenceEquals(renderers[i].sharedMaterial, asset))
                    return true;

            return false;
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuPath, priority = -487)]
        private static void MenuStrip()
        {
            if (EditorJobQueue.TryBegin("strip building room visuals", RunProduction, out var error))
                return;

            Debug.LogError("[BuildingRoomVisualStripTool] " + error);
        }

        [MenuItem(MenuPath + " (All Building Folders)", priority = -487)]
        private static void MenuStripEverywhere()
        {
            if (EditorJobQueue.TryBegin("strip building room visuals (all folders)", RunAllBuildingFolders,
                    out var error))
                return;

            Debug.LogError("[BuildingRoomVisualStripTool] " + error);
        }
    }
}
#endif
