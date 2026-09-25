#if UNITY_EDITOR
// BuildingProxyOrphanCleanupTool.cs
// Deletes building PROXY prefabs (and their _ProxyMeshes.asset siblings) whose source building no longer
// exists anywhere in the project.
//
// WHY. The proxy folder had accumulated 443 proxies across 443 DISTINCT source names, while only 36 of those
// source buildings still exist under Buildings_Modular_Complete - so 407 were dead weight holding a proxy
// mesh each. The city never resolves them: CityAssembledBuildingCatalogLoader.Load iterates the ASSEMBLED
// folder and looks each building's proxy up BY NAME, so a proxy with no building is unreachable. Measured
// before this tool: 36 used (all clean) + 407 stale, one of which had baked a generator debug material
// (RoomMat_Dining Area_L0) into its proxy mesh after the source prefab had already been cleaned.
//
// WHY IT IS NOT "Rebuild All Building Proxies". Re-baking produces fresh content hashes for all 36 live
// proxies, and proxy footprints feed building placement (CityAssembledBuildingCatalogEntry.ApplyProxyFootprint
// -> ResolvePlacementWidth/Depth), so a re-bake can shift where buildings land on the next world build. This
// tool instead leaves every USED proxy byte-identical and removes only the unreachable ones.
//
// SAFETY. "Orphan" means the source name exists as no prefab ANYWHERE in the project, not merely outside the
// current building folder - the folder is configurable (streetscapeConfig.assembledPrefabFolder), so a proxy
// whose building lives in a second library must survive. If every proxy looks like an orphan the run REFUSES
// rather than deleting the folder, because that means the source set failed to enumerate, not that the
// folder is garbage.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Removes building proxy prefabs whose source building no longer exists.</summary>
    public static class BuildingProxyOrphanCleanupTool
    {
        private const string MenuPath =
            "Tools/Build/Mod Kits/Building Generator/Delete Orphan Building Proxies";

        /// <summary>Proxy prefab names end with this before the content hash: Name_hash_Proxy.</summary>
        private const string ProxySuffix = "_Proxy";

        /// <summary>How many deleted names to spell out in the report before summarising.</summary>
        private const int MaxListedDeletions = 25;

        /// <summary>Queues the cleanup and returns immediately. Nothing runs inside the MCP call.</summary>
        public static string QueueDeleteOrphanProxies()
        {
            if (EditorJobQueue.TryBegin("delete orphan building proxies", Run, out var error))
                return "QUEUED 'delete orphan building proxies' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        private static EditorJobResult Run()
        {
            var proxyRoot = ModularSingleLevelHouseGeneratorTool.DefaultProxyOutputFolder;
            if (!AssetDatabase.IsValidFolder(proxyRoot))
                return EditorJobResult.Failure("proxy folder not found: " + proxyRoot);

            var livePrefabNames = CollectAllPrefabNames();
            if (livePrefabNames.Count == 0)
                return EditorJobResult.Failure("found no prefabs in the project at all - refusing to delete");

            var proxyGuids = AssetDatabase.FindAssets("t:Prefab", new[] { proxyRoot });
            if (proxyGuids.Length == 0)
                return EditorJobResult.Failure("no proxy prefabs found under " + proxyRoot);

            var report = new StringBuilder();
            report.AppendLine("proxy folder: " + proxyRoot);
            report.AppendLine("proxy prefabs=" + proxyGuids.Length + " project prefab names=" + livePrefabNames.Count);

            var orphans = new List<string>();
            var kept = new List<string>();
            var unparsed = 0;
            for (var i = 0; i < proxyGuids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(proxyGuids[i]);
                if (string.IsNullOrEmpty(path))
                    continue;

                var fileName = FileNameWithoutExtension(path);
                if (!TryParseSourceName(fileName, out var sourceName))
                {
                    unparsed++;
                    continue;
                }

                if (livePrefabNames.Contains(sourceName))
                    kept.Add(path);
                else
                    orphans.Add(path);
            }

            // Every proxy orphaned means the prefab scan is wrong, not that the folder is garbage.
            if (kept.Count == 0 && orphans.Count > 0)
                return EditorJobResult.Failure(
                    "all " + orphans.Count + " proxies resolved as orphans - refusing to delete (source set looks wrong)",
                    report.ToString());

            var deletedPrefabs = 0;
            var deletedMeshes = 0;
            var listed = 0;
            for (var i = 0; i < orphans.Count; i++)
            {
                var proxyPath = orphans[i];
                var meshPath = proxyPath.Substring(0, proxyPath.Length - ".prefab".Length) +
                               BuildingProxyBaker.ProxyMeshAssetSuffix;

                var removedMesh = AssetDatabase.LoadAssetAtPath<Object>(meshPath) != null &&
                                  AssetDatabase.DeleteAsset(meshPath);
                if (removedMesh)
                    deletedMeshes++;

                if (AssetDatabase.DeleteAsset(proxyPath))
                {
                    deletedPrefabs++;
                    if (listed < MaxListedDeletions)
                    {
                        report.AppendLine("  deleted " + FileNameWithoutExtension(proxyPath));
                        listed++;
                    }
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            report.AppendLine();
            report.AppendLine("deletedPrefabs=" + deletedPrefabs + " deletedMeshAssets=" + deletedMeshes +
                              " kept=" + kept.Count + " unparsedNames=" + unparsed);
            if (orphans.Count > listed)
                report.AppendLine("(" + (orphans.Count - listed) + " further deletions not listed)");
            report.AppendLine("Kept proxies are byte-identical: nothing the world loads was rewritten.");

            return deletedPrefabs == orphans.Count
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure("deleted " + deletedPrefabs + " of " + orphans.Count + " orphans",
                    report.ToString());
        }

        private static HashSet<string> CollectAllPrefabNames()
        {
            var names = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var guids = AssetDatabase.FindAssets("t:Prefab");
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path))
                    names.Add(FileNameWithoutExtension(path));
            }

            return names;
        }

        /// <summary>
        ///     <c>CityCore_401968_e18b32f1_Proxy</c> to <c>CityCore_401968</c> - strips the suffix and the
        ///     content hash before it. False when the name is not a proxy prefab name.
        /// </summary>
        private static bool TryParseSourceName(string proxyPrefabName, out string sourceName)
        {
            sourceName = null;
            if (string.IsNullOrEmpty(proxyPrefabName) ||
                !proxyPrefabName.EndsWith(ProxySuffix, System.StringComparison.OrdinalIgnoreCase))
                return false;

            var withoutSuffix = proxyPrefabName.Substring(0, proxyPrefabName.Length - ProxySuffix.Length);
            var lastUnderscore = withoutSuffix.LastIndexOf('_');
            if (lastUnderscore <= 0)
                return false;

            sourceName = withoutSuffix.Substring(0, lastUnderscore);
            return sourceName.Length > 0;
        }

        /// <summary>File name without extension. Avoids any ambiguity with a project type named Path.</summary>
        private static string FileNameWithoutExtension(string assetPath)
        {
            var lastSlash = assetPath.LastIndexOf('/');
            var name = lastSlash >= 0 ? assetPath.Substring(lastSlash + 1) : assetPath;
            var lastDot = name.LastIndexOf('.');
            return lastDot > 0 ? name.Substring(0, lastDot) : name;
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuPath, priority = -486)]
        private static void MenuDelete()
        {
            if (EditorJobQueue.TryBegin("delete orphan building proxies", Run, out var error))
                return;

            Debug.LogError("[BuildingProxyOrphanCleanupTool] " + error);
        }
    }
}
#endif
