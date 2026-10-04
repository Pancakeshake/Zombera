#if UNITY_EDITOR
// UmaAssetReferenceScan.cs
// Answers "what actually points at each duplicate?" before anything is deleted.
//
// WHY THIS EXISTS. Consolidation refuses to move assets that collide on a target path, and three of the
// project's weapons have several ItemDefinitions competing for one canonical filename. Deciding which is
// real by opening them and guessing is how a save file breaks six weeks later: ItemSaveRegistry holds
// DIRECT references, so whichever ItemDefinition it points at is the one that must survive, and that is
// not visible from the asset itself.
//
// Unity has no reverse-dependency API (AssetDatabase.GetDependencies goes the other way), so this does one
// pass over the project's TEXT assets and checks every target GUID in the same read. One pass, not one per
// GUID.
//
// Bounded on purpose: a size cap skips the multi-hundred-MB world scenes, and the number skipped is
// REPORTED. A scan that silently covers less than it claims is worse than no scan.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Finds which assets reference each side of a duplicate-name collision.</summary>
    public static class UmaAssetReferenceScan
    {
        /// <summary>
        ///     Project-owned trees. Library/ and Packages/ are excluded because nothing there authors a
        ///     reference to game content, and Packages/ is read-only.
        /// </summary>
        private static readonly string[] ScanRoots =
        {
            "Assets/01_Game",
            "Assets/02_Shared",
            "Assets/00_Scenes",
            "Assets/Editor",
            "Assets/Resources"
        };

        /// <summary>Extensions that can carry a GUID reference in their YAML.</summary>
        private static readonly string[] TextExtensions =
        {
            ".asset", ".prefab", ".mat", ".unity", ".controller", ".anim",
            ".overrideController", ".playable", ".terrainlayer", ".spriteatlas",
            ".mixer", ".inputactions", ".preset", ".shadervariants"
        };

        /// <summary>
        ///     Files above this are skipped and counted. World.unity is ~1.78 GB; reading it to look for four
        ///     GUIDs would dominate the run, and it is a generated scene anyway.
        /// </summary>
        private const long MaxFileBytes = 32L * 1024 * 1024;

        /// <summary>
        ///     Referrer paths per GUID, for callers that already know what they are asking about.
        ///     <para>
        ///     One pass over the project for the WHOLE set, which is what makes a project-wide audit
        ///     affordable: the per-GUID cost is a substring test inside a read that already happened, not
        ///     another walk of 3,000 files.
        ///     </para>
        /// </summary>
        public static Dictionary<string, List<string>> FindReferrers(IEnumerable<string> guids)
        {
            var targets = new Dictionary<string, string>();
            foreach (var guid in guids)
            {
                if (!string.IsNullOrEmpty(guid))
                    targets[guid] = AssetDatabase.GUIDToAssetPath(guid);
            }

            // The report builder is only used for the size-cap warning, which this overload discards.
            return Scan(targets, new StringBuilder());
        }

        /// <summary>MCP/console entry point: queues the scan.</summary>
        public static string QueueScan(string itemName, string category)
        {
            return EditorJobQueue.TryBegin(
                "uma-ref-scan-" + itemName,
                () => Run(itemName, category),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static EditorJobResult Run(string itemName, string category)
        {
            var report = new StringBuilder();
            report.AppendLine("reference scan for item='" + itemName + "' category='" + category + "'");
            report.AppendLine();

            var collisions = UmaItemConsolidation.GetCollisions(itemName, category);
            if (collisions.Count == 0)
            {
                report.AppendLine("No collisions for this item - nothing to disambiguate.");
                return EditorJobResult.Success(report.ToString());
            }

            // GUID -> colliding asset path, for every side of every collision.
            var targetGuids = new Dictionary<string, string>();
            for (var c = 0; c < collisions.Count; c++)
            {
                for (var s = 0; s < collisions[c].Value.Count; s++)
                {
                    var path = collisions[c].Value[s];
                    var guid = AssetDatabase.AssetPathToGUID(path);
                    if (!string.IsNullOrEmpty(guid))
                        targetGuids[guid] = path;
                }
            }

            report.AppendLine("colliding assets: " + targetGuids.Count);
            foreach (var pair in targetGuids)
                report.AppendLine("  " + AssetDatabase.GetMainAssetTypeAtPath(pair.Value)?.Name +
                                  "  " + pair.Value);
            report.AppendLine();

            var referrers = Scan(targetGuids, report);

            report.AppendLine();
            report.AppendLine("--- who references what ---");
            foreach (var pair in targetGuids)
            {
                report.AppendLine();
                report.AppendLine(Path.GetFileName(pair.Value) + "   (" + pair.Value + ")");

                if (!referrers.TryGetValue(pair.Key, out var paths) || paths.Count == 0)
                {
                    report.AppendLine("    referenced by: NOTHING");
                    continue;
                }

                for (var i = 0; i < paths.Count; i++)
                    report.AppendLine("    <- " + paths[i]);
            }

            report.AppendLine();
            report.AppendLine("Read the counts, not the names: the asset with incoming references is the one " +
                              "to keep, and an asset referenced by nothing is a safe delete. If MORE THAN ONE " +
                              "has referrers, this is a genuine content conflict and needs a human.");

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     One pass over every candidate text asset, testing all target GUIDs per read.
        /// </summary>
        private static Dictionary<string, List<string>> Scan(
            Dictionary<string, string> targetGuids,
            StringBuilder report)
        {
            var referrers = new Dictionary<string, List<string>>();
            foreach (var guid in targetGuids.Keys)
                referrers[guid] = new List<string>();

            var scanned = 0;
            var skippedLarge = 0;
            var skippedUnreadable = 0;

            for (var r = 0; r < ScanRoots.Length; r++)
            {
                var rootAbsolute = UmaFolderUtility.ToAbsolute(ScanRoots[r]);
                if (!Directory.Exists(rootAbsolute))
                    continue;

                var files = Directory.GetFiles(rootAbsolute, "*.*", SearchOption.AllDirectories);
                for (var f = 0; f < files.Length; f++)
                {
                    var file = files[f];

                    if (!HasTextExtension(file))
                        continue;

                    long length;
                    try
                    {
                        length = new FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                        skippedUnreadable++;
                        continue;
                    }

                    if (length > MaxFileBytes)
                    {
                        skippedLarge++;
                        continue;
                    }

                    string text;
                    try
                    {
                        text = File.ReadAllText(file);
                    }
                    catch (IOException)
                    {
                        skippedUnreadable++;
                        continue;
                    }

                    scanned++;

                    var referrerPath = ToAssetPath(file);
                    foreach (var pair in targetGuids)
                    {
                        if (text.IndexOf(pair.Key, System.StringComparison.Ordinal) < 0)
                            continue;

                        // Skip only TRUE self-reference. An earlier version skipped every file in the
                        // collision SET, which hid the most useful edges of all - one colliding asset
                        // pointing at another. Measured: the canonical Katana ItemDefinition points at the
                        // one WeaponData, and that reference was invisible, so the WeaponData was reported
                        // as "referenced by NOTHING" when it was in fact the one worth keeping.
                        if (string.Equals(referrerPath, pair.Value, System.StringComparison.OrdinalIgnoreCase))
                            continue;

                        referrers[pair.Key].Add(referrerPath);
                    }
                }
            }

            report.AppendLine("scanned=" + scanned + " skippedOverSizeCap=" + skippedLarge +
                              " skippedUnreadable=" + skippedUnreadable);
            if (skippedLarge > 0)
            {
                report.AppendLine("NOTE " + skippedLarge + " file(s) over " + (MaxFileBytes / (1024 * 1024)) +
                                  " MB were NOT searched; a reference from one of those would not appear below.");
            }

            return referrers;
        }

        private static bool HasTextExtension(string file)
        {
            for (var i = 0; i < TextExtensions.Length; i++)
            {
                if (file.EndsWith(TextExtensions[i], System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string ToAssetPath(string absolute)
        {
            var normalized = absolute.Replace('\\', '/');
            var index = normalized.IndexOf("/Assets/", System.StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
                return normalized.Substring(index + 1);

            return normalized.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase)
                ? normalized
                : normalized;
        }
    }
}
#endif
