#if UNITY_EDITOR
// NavMeshCacheInvalidationTool.cs
// CLEARING THE BAKED-NAVMESH CACHE, AND WHY IT KEEPS BEING NECESSARY.
//
// A blocker is only a blocker once the BAKE has seen it. StreamingNavMeshTileService loads a baked tile from
// Resources whenever one exists under the name it computes, and only falls through to Recast when the lookup
// MISSES. So a geometry change - a collider moved onto the blocker layer, a prefab re-baked - has no observable
// effect in play while a cached tile from before that change is still on disk. The symptom is identical to the fix
// not working, which is the expensive direction to debug: measured 2026-10-01, the building shell colliders were
// correct in the prefab files and the player still walked through walls, because 286 cached tiles were being served.
//
// TWO MECHANISMS, AND THEY DO DIFFERENT JOBS:
//
//   * NavMeshCacheVersion (in StreamingNavMeshTileService.NavMeshCache.cs) is the CONTRACT. It is part of every
//     file name, so bumping it makes every existing file unfindable and the next bake regenerates them. It is the
//     honest record that the bake's sources changed, and it is what a reviewer reads.
//   * This tool is the CLEANUP. Bumping the version orphans the old files rather than deleting them, and an orphan
//     is not harmless: NavMeshCacheSettingsHashTests reads the hashes off whatever is in the folder and fails when
//     they disagree with the current build, so a folder holding two generations keeps that test red and hides a
//     genuine mismatch behind expected noise.
//
// So: bump the version when the bake's inputs change, then run this. Not one or the other.

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Deletes orphaned baked NavMesh tiles so the next bake is the only generation on disk.</summary>
    public static class NavMeshCacheInvalidationTool
    {
        private const string MenuPath = "Tools/World/NavMesh/Invalidate Baked Tile Cache";
        private const string ReportRelativePath = "artifacts/probes/navmesh-cache-invalidation.txt";

        [MenuItem(MenuPath, priority = 93)]
        private static void MenuInvalidate()
        {
            var report = InvalidateAll();
            Debug.Log("[NavMeshCacheInvalidationTool] " + report);

            if (report.Failed.Count == 0)
                return;

            for (var i = 0; i < report.Failed.Count; i++)
                Debug.LogWarning("[NavMeshCacheInvalidationTool] " + report.Failed[i]);
        }

        /// <summary>
        ///     Deletes every <c>tile_*.asset</c> in the cache folder and reports what went.
        /// </summary>
        /// <remarks>
        ///     Idempotent by construction - a second run finds an empty folder and deletes nothing - because the MCP
        ///     client re-runs a timed-out call about ten times and this project has been bitten by that twice.
        /// </remarks>
        public static NavMeshCacheInvalidationReport InvalidateAll()
        {
            var report = new NavMeshCacheInvalidationReport();

            var folder = Zombera.World.StreamingNavMeshTileService.NavMeshCacheFolderPath;
            if (!Directory.Exists(folder))
            {
                report.Note = "no cache folder at '" + folder + "' - nothing to invalidate.";
                WriteReport(report);
                return report;
            }

            var files = Directory.GetFiles(folder, "tile_*.asset");
            for (var i = 0; i < files.Length; i++)
            {
                var path = files[i].Replace('\\', '/');
                report.DeletedFiles.Add(Path.GetFileName(path));

                try
                {
                    // AssetDatabase.DeleteAsset also removes the .meta and stops the AssetDatabase holding a
                    // reference to a file that is about to disappear.
                    if (!AssetDatabase.DeleteAsset(path))
                    {
                        File.Delete(path);
                        var meta = path + ".meta";
                        if (File.Exists(meta)) File.Delete(meta);
                    }

                    report.Deleted++;
                }
                catch (System.Exception exception)
                {
                    report.Failed.Add(Path.GetFileName(path) + ": " + exception.Message);
                }
            }

            AssetDatabase.Refresh();

            // WORDED AS A STATE, NOT AS AN ACTION. This method is idempotent and the MCP client re-runs a
            // timed-out call, so the run that WRITES the report is often the second one - which finds an empty
            // folder and would otherwise report "deleted=0", reading as "there was nothing to do" for a folder it
            // had just emptied. Measured exactly that on the first use: 286 deleted, report said 0.
            report.Note = report.Deleted == 0
                ? "cache folder is EMPTY - the invalidation is complete (either by this run or an earlier one). " +
                  "The next NavMesh bake regenerates every tile against the current blocker geometry."
                : "deleted " + report.Deleted + " stale tile(s); the next NavMesh bake regenerates them.";

            WriteReport(report);
            return report;
        }

        private static void WriteReport(NavMeshCacheInvalidationReport report)
        {
            try
            {
                var projectRoot = Directory.GetParent(Application.dataPath);
                if (projectRoot == null) return;

                var path = Path.Combine(projectRoot.FullName, ReportRelativePath);
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var lines = new List<string> { report.Note, "deleted=" + report.Deleted };
                lines.AddRange(report.DeletedFiles);
                lines.AddRange(report.Failed);
                File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(false));
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[NavMeshCacheInvalidationTool] could not write report: " + exception.Message);
            }
        }
    }

    /// <summary>What one <see cref="NavMeshCacheInvalidationTool.InvalidateAll" /> run did.</summary>
    public sealed class NavMeshCacheInvalidationReport
    {
        public int Deleted;
        public string Note = string.Empty;

        /// <summary>Names of the tile files removed. Listed rather than counted, so a wrong folder is visible.</summary>
        public readonly List<string> DeletedFiles = new();

        /// <summary>Files that could not be removed, each with its reason. Never silently skipped.</summary>
        public readonly List<string> Failed = new();

        public override string ToString() =>
            "deleted=" + Deleted + " failed=" + Failed.Count + " (" + Note + ")";
    }
}
#endif
