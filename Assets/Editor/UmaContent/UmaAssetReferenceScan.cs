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
// Bounded on purpose: a size cap skips the multi-hundred-MB world scenes, and the roots cover only the
// project-owned trees. BOTH omissions are counted and carried into the verdict, so a list holding nothing
// but the INCOMPLETE marker means "not found in what was searched", never "referenced by NOTHING".
// A scan that silently covers less than it claims is worse than no scan.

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
        ///     Files above this are skipped and counted. World_Gen.unity is ~2.15 GB (Quick Play ~2.1 GB,
        ///     World ~450 MB); reading them to look for a handful of GUIDs would dominate the run, and they
        ///     are generated scenes anyway.
        /// </summary>
        private const long MaxFileBytes = 32L * 1024 * 1024;

        /// <summary>
        ///     What one pass actually covered. The verdict is derived from this rather than assumed: a scan
        ///     that skipped anything can only report UNKNOWN, because the file it did not read may be the
        ///     only thing pointing at the asset.
        /// </summary>
        private sealed class ScanCoverage
        {
            public int Scanned;
            public int SkippedOverSizeCap;
            public int SkippedUnreadable;

            /// <summary>Text assets under Assets/ that no entry in ScanRoots reaches.</summary>
            public int NotUnderScanRoots;

            /// <summary>The trees those assets live in, so the report can name them.</summary>
            public readonly List<string> UncoveredRoots = new List<string>();

            /// <summary>True when the tree walk itself failed, so even the skip count is unknown.</summary>
            public bool ScanAreaUnknown;

            public bool IsComplete => !ScanAreaUnknown && SkippedOverSizeCap == 0 &&
                                      SkippedUnreadable == 0 && NotUnderScanRoots == 0;

            /// <summary>
            ///     One self-describing line. It is printed by callers that show nothing but referrer counts, so
            ///     it has to stand on its own: the count it sits under is not a count, it is a lower bound.
            /// </summary>
            public string Marker()
            {
                var causes = NotUnderScanRoots + " asset(s) outside the scan roots, " + SkippedOverSizeCap +
                             " over " + (MaxFileBytes / (1024 * 1024)) + " MB, " + SkippedUnreadable + " unreadable";
                if (ScanAreaUnknown)
                    causes += ", and the Assets/ walk itself failed";

                return "<<SCAN INCOMPLETE: " + causes + " were NOT searched - the real referrer count is " +
                       "UNKNOWN, not 0; do not delete on this>>";
            }
        }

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

            // This overload discards the report, so the coverage counts travel in the RESULT instead: when
            // anything was skipped, every list gets the INCOMPLETE marker. Dropping them here is what let the
            // project-wide audit print referrer counts with no disclosure that whole trees and every multi-GB
            // scene had never been read.
            return Scan(targets, new StringBuilder(), out _);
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

            var collisions = UmaItemConsolidation.GetCollisions(itemName, category, out var queryError);
            if (!string.IsNullOrEmpty(queryError))
            {
                report.AppendLine("FAILED: " + queryError);
                return EditorJobResult.Failure(queryError, report.ToString());
            }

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

            var referrers = Scan(targetGuids, report, out var coverage);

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
            if (coverage.IsComplete)
            {
                report.AppendLine("Read the counts, not the names: the asset with incoming references is the one " +
                                  "to keep, and an asset referenced by nothing is a safe delete. If MORE THAN ONE " +
                                  "has referrers, this is a genuine content conflict and needs a human.");
            }
            else
            {
                var skipped = coverage.NotUnderScanRoots + coverage.SkippedOverSizeCap +
                              coverage.SkippedUnreadable;
                report.AppendLine("VERDICT: UNKNOWN, NOT SAFE. " +
                                  (coverage.ScanAreaUnknown ? "The Assets/ walk failed, and " : string.Empty) +
                                  "this scan skipped " + skipped + " file(s) (see the notes above), so a list " +
                                  "holding only the marker means 'not found in what was searched' - it does NOT " +
                                  "mean unused, and it is not grounds to delete. Confirm the reference in the " +
                                  "skipped files first.");
            }

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     One pass over every candidate text asset, testing all target GUIDs per read.
        /// </summary>
        private static Dictionary<string, List<string>> Scan(
            Dictionary<string, string> targetGuids,
            StringBuilder report,
            out ScanCoverage coverage)
        {
            coverage = new ScanCoverage();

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

            coverage.Scanned = scanned;
            coverage.SkippedOverSizeCap = skippedLarge;
            coverage.SkippedUnreadable = skippedUnreadable;
            MeasureUncoveredScanArea(coverage);

            report.AppendLine("scanned=" + scanned + " skippedOverSizeCap=" + skippedLarge +
                              " skippedUnreadable=" + skippedUnreadable +
                              " notUnderScanRoots=" + coverage.NotUnderScanRoots +
                              (coverage.ScanAreaUnknown ? " (Assets/ walk FAILED - coverage unknown)" : string.Empty));
            if (skippedLarge > 0)
            {
                report.AppendLine("NOTE " + skippedLarge + " file(s) over " + (MaxFileBytes / (1024 * 1024)) +
                                  " MB were NOT searched; a reference from one of those would not appear below.");
            }

            if (coverage.NotUnderScanRoots > 0)
            {
                report.AppendLine("NOTE " + coverage.NotUnderScanRoots + " text asset(s) under " +
                                  string.Join(", ", coverage.UncoveredRoots.ToArray()) +
                                  " are outside the scan roots and were NOT searched.");
            }

            // The counts above are the difference between "unused" and "not looked at". They have to reach
            // the caller, not just this report: the delete-driving audit prints only the referrer lists.
            if (!coverage.IsComplete)
                InsertIncompleteMarker(referrers, coverage);

            return referrers;
        }

        /// <summary>
        ///     Puts the coverage numbers at the TOP of every referrer list, so a caller that shows nothing but
        ///     counts cannot present a bare 0 for an asset the scan never ruled out.
        /// </summary>
        private static void InsertIncompleteMarker(
            Dictionary<string, List<string>> referrers,
            ScanCoverage coverage)
        {
            var marker = coverage.Marker();
            foreach (var list in referrers.Values)
                list.Insert(0, marker);
        }

        /// <summary>
        ///     Counts the text assets the roots do not reach and names their trees. A bare directory walk
        ///     beside a multi-GB read pass, and the only evidence that the scan's reach is bounded.
        /// </summary>
        private static void MeasureUncoveredScanArea(ScanCoverage coverage)
        {
            var assetsRoot = UmaFolderUtility.ToAbsolute("Assets");
            if (!Directory.Exists(assetsRoot))
            {
                coverage.ScanAreaUnknown = true;
                return;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(assetsRoot, "*.*", SearchOption.AllDirectories);
            }
            catch (IOException)
            {
                coverage.ScanAreaUnknown = true;
                return;
            }
            catch (System.UnauthorizedAccessException)
            {
                coverage.ScanAreaUnknown = true;
                return;
            }

            var rootPrefixes = new string[ScanRoots.Length];
            for (var r = 0; r < ScanRoots.Length; r++)
                rootPrefixes[r] = UmaFolderUtility.ToAbsolute(ScanRoots[r]) + Path.DirectorySeparatorChar;

            for (var f = 0; f < files.Length; f++)
            {
                if (!HasTextExtension(files[f]) || IsUnderAnyRoot(files[f], rootPrefixes))
                    continue;

                coverage.NotUnderScanRoots++;

                var tree = TopLevelTree(assetsRoot, files[f]);
                if (!coverage.UncoveredRoots.Contains(tree))
                    coverage.UncoveredRoots.Add(tree);
            }
        }

        private static bool IsUnderAnyRoot(string absoluteFile, string[] rootPrefixes)
        {
            for (var r = 0; r < rootPrefixes.Length; r++)
            {
                if (absoluteFile.StartsWith(rootPrefixes[r], System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string TopLevelTree(string assetsRoot, string absoluteFile)
        {
            var relative = absoluteFile.Substring(assetsRoot.Length).TrimStart('\\', '/');
            var parts = relative.Split('\\', '/');
            return "Assets/" + parts[0];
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
