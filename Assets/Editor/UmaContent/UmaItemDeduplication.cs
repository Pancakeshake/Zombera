#if UNITY_EDITOR
// UmaItemDeduplication.cs
// Removes the redundant copies of an item's asset, given an EXPLICIT canonical path.
//
// It never picks the survivor itself. The evidence for which copy is real comes from
// UmaAssetReferenceScan, and even that needs a human read: ItemSaveRegistry and PlayerSpawner reference
// EVERY ItemDefinition in the project because ItemsCatalogBuildTool sweeps rather than curates, so a
// referrer count from those two proves nothing. Requiring the caller to name the canonical asset makes the
// decision explicit and auditable instead of an inference buried in a tool.
//
// Refuses on:
//  * a canonical path that does not exist;
//  * a canonical path that is not part of a collision at all (nothing to de-duplicate);
//  * a DIFFERENT-TYPE asset in the same collision. A WeaponData sharing a base filename with an
//    ItemDefinition is not a duplicate - UmaItemConsolidation renames it (<Item>_WeaponData.asset) instead;
//  * a duplicate the reference scan cannot clear: something it read still points at it, or its coverage was
//    incomplete - "not found in what was searched" is NOT "unreferenced".
//
// Deletion is AssetDatabase.DeleteAsset, never File.Delete: the AssetDatabase path also removes the .meta
// and keeps the database consistent.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Deletes redundant duplicate assets for one item, given a named survivor.</summary>
    public static class UmaItemDeduplication
    {
        /// <summary>MCP/console entry point: queues the deletion.</summary>
        public static string QueueDeleteDuplicates(string itemName, string category, string canonicalPath)
        {
            return EditorJobQueue.TryBegin(
                "uma-dedupe-" + itemName,
                () => Run(itemName, category, canonicalPath),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        /// <summary>
        ///     The same work the queued entry point does, callable from inside an ALREADY-QUEUED job so a
        ///     migration can process several items in one run. <c>EditorJobQueue</c> refuses a second job while
        ///     one is running, so a batch that called the public queue method per item would only ever start
        ///     the first.
        /// </summary>
        internal static EditorJobResult RunNow(string itemName, string category, string canonicalPath) =>
            Run(itemName, category, canonicalPath);

        private static EditorJobResult Run(string itemName, string category, string canonicalPath)
        {
            var report = new StringBuilder();
            report.AppendLine("item=" + itemName);
            report.AppendLine("category=" + category);
            report.AppendLine("canonical=" + canonicalPath);
            report.AppendLine();

            if (string.IsNullOrWhiteSpace(canonicalPath) ||
                AssetDatabase.LoadAssetAtPath<Object>(canonicalPath) == null)
            {
                report.AppendLine("FAILED: canonical path does not resolve to an asset.");
                return EditorJobResult.Failure("canonical asset not found: " + canonicalPath, report.ToString());
            }

            var canonicalType = AssetDatabase.GetMainAssetTypeAtPath(canonicalPath);
            report.AppendLine("canonicalType=" + canonicalType?.Name);

            var collisions = UmaItemConsolidation.GetCollisions(itemName, category, out var queryError);
            if (!string.IsNullOrEmpty(queryError))
            {
                report.AppendLine("FAILED: " + queryError);
                return EditorJobResult.Failure(queryError, report.ToString());
            }

            if (collisions.Count == 0)
            {
                report.AppendLine("FAILED: no collision for this item, so there is nothing to de-duplicate.");
                return EditorJobResult.Failure("no collision to resolve.", report.ToString());
            }

            // Find the group the canonical asset belongs to.
            List<string> group = null;
            for (var i = 0; i < collisions.Count; i++)
            {
                for (var s = 0; s < collisions[i].Value.Count; s++)
                {
                    if (string.Equals(collisions[i].Value[s], canonicalPath, System.StringComparison.OrdinalIgnoreCase))
                    {
                        group = collisions[i].Value;
                        break;
                    }
                }

                if (group != null) break;
            }

            if (group == null)
            {
                report.AppendLine("FAILED: the canonical path is not part of any collision.");
                return EditorJobResult.Failure("canonical asset is not in a collision group.", report.ToString());
            }

            report.AppendLine("collision group (" + group.Count + "):");
            for (var i = 0; i < group.Count; i++)
                report.AppendLine("  " + group[i]);

            // Same type only. A cross-type member of the group is a naming problem, not a duplicate.
            var doomed = new List<string>();
            var deferred = new List<string>();
            for (var i = 0; i < group.Count; i++)
            {
                if (string.Equals(group[i], canonicalPath, System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var type = AssetDatabase.GetMainAssetTypeAtPath(group[i]);
                if (type == canonicalType)
                    doomed.Add(group[i]);
                else
                    deferred.Add(group[i] + "   (type " + type?.Name + ")");
            }

            report.AppendLine();
            if (deferred.Count > 0)
            {
                report.AppendLine("NOT deleting - different type, so this is a filename collision rather than a " +
                                  "duplicate. UmaItemConsolidation renames these:");
                for (var i = 0; i < deferred.Count; i++)
                    report.AppendLine("  " + deferred[i]);
                report.AppendLine();
            }

            if (doomed.Count == 0)
            {
                report.AppendLine("Nothing to delete for this type; the group holds no same-type duplicate.");
                return EditorJobResult.Success(report.ToString());
            }

            // A DELETE NEEDS ITS OWN REFERENCE CHECK. Everything above proves a genuine same-type collision
            // group with a survivor that resolves, which makes these copies DUPLICATES - but not ORPHANS. The
            // caller names a survivor, never a referrer set, so nothing so far has asked what points at them.
            // UmaAssetReferenceScan is the project's only reverse-dependency evidence, so the delete asks it.
            //
            // ITS VERDICT IS ONLY AS GOOD AS ITS COVERAGE, and it says so itself: when it skipped anything it
            // puts an INCOMPLETE marker at the head of every referrer list, because a file it did not read may
            // be the only thing pointing at the asset. "Not found in what was searched" is therefore NOT
            // "unreferenced" - an unknown is refused, never read as a zero. One pass covers the whole group;
            // the scan's cost is per file read, not per GUID.
            //
            // The survivor is re-asserted at the point of deletion because the scan below walks the project: a
            // delete must never run against a group whose survivor has gone away since the check above.
            if (AssetDatabase.LoadAssetAtPath<Object>(canonicalPath) == null)
            {
                report.AppendLine("FAILED: the survivor stopped resolving before the delete; nothing was deleted.");
                return EditorJobResult.Failure("canonical asset disappeared before the delete.", report.ToString());
            }

            var scanGuids = new List<string>(doomed.Count);
            for (var i = 0; i < doomed.Count; i++)
            {
                var scanGuid = AssetDatabase.AssetPathToGUID(doomed[i]);
                if (!string.IsNullOrEmpty(scanGuid))
                    scanGuids.Add(scanGuid);
            }

            var referrers = UmaAssetReferenceScan.FindReferrers(scanGuids);

            var deleted = 0;
            var deleteFailures = 0;
            var refused = 0;
            for (var i = 0; i < doomed.Count; i++)
            {
                // Recorded BEFORE deletion so the report names what actually left, not what was intended.
                var guid = AssetDatabase.AssetPathToGUID(doomed[i]);

                if (!TryApproveDelete(guid, referrers, out var refusal))
                {
                    refused++;
                    report.AppendLine("  KEPT " + doomed[i] + " : " + refusal);
                    continue;
                }

                if (!AssetDatabase.DeleteAsset(doomed[i]))
                {
                    deleteFailures++;
                    report.AppendLine("  FAILED to delete " + doomed[i]);
                    continue;
                }

                deleted++;
                report.AppendLine("  deleted " + doomed[i] + "  (guid " + guid + ")");
            }

            // DeleteAsset writes each deletion immediately; there is no in-memory object to flush.
            AssetDatabase.Refresh();

            report.AppendLine();
            report.AppendLine("deleted=" + deleted + " failed=" + deleteFailures + " refused=" + refused);

            CleanupItemSaveRegistry(report);

            report.AppendLine();
            report.AppendLine("NEXT: re-run UmaAssetReferenceScan to confirm the survivor kept its referrers, " +
                              "then re-run UmaItemConsolidation to complete the move.");

            // A PARTIAL deletion is a failure, not a success. Deleting 2 of 3 duplicates leaves this item
            // exactly as unresolved as deleting none, and the old `deleted > 0` test reported ok for it -
            // which is the same false green this migration was fixed for.
            if (deleteFailures > 0)
                return EditorJobResult.Failure(deleteFailures + " duplicate(s) could not be deleted.",
                    report.ToString());

            // A refusal is a failure too: the group is still unresolved, and the KEPT line names what blocked
            // it, so the job outcome has to carry the refusal rather than leave a green run behind.
            if (refused > 0)
                return EditorJobResult.Failure(refused + " duplicate(s) NOT deleted: the reference scan could " +
                                               "not confirm they are unreferenced (see the KEPT lines).",
                    report.ToString());

            return deleted > 0
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure("no asset was deleted.", report.ToString());
        }

        /// <summary>
        ///     The reference verdict for one duplicate: deletable only when <see cref="UmaAssetReferenceScan" />
        ///     read the whole project AND nothing it read points at the asset.
        ///     <para>
        ///     An incomplete scan REFUSES instead of passing. The scan states that itself by putting an
        ///     INCOMPLETE marker at the head of every referrer list, so any entry that is not an asset path is
        ///     read as that marker and the reason carries its text - coverage is unknown, and an unknown is not
        ///     an absence. The marker's wording is deliberately not matched, so changing it cannot turn a
        ///     refusal into a pass.
        ///     </para>
        /// </summary>
        private static bool TryApproveDelete(
            string guid,
            Dictionary<string, List<string>> referrers,
            out string reason)
        {
            reason = null;

            if (string.IsNullOrEmpty(guid))
            {
                reason = "it has no GUID, so the scan cannot have looked for it";
                return false;
            }

            if (!referrers.TryGetValue(guid, out var found) || found == null)
            {
                reason = "the scan returned no verdict for guid " + guid + ", so coverage is unknown";
                return false;
            }

            var incoming = new List<string>(found.Count);
            for (var i = 0; i < found.Count; i++)
            {
                if (!IsAssetPath(found[i]))
                {
                    reason = "the reference scan could not confirm it is unused: " + found[i];
                    return false;
                }

                incoming.Add(found[i]);
            }

            if (incoming.Count == 0)
                return true;

            // Expected to fire for the two catalog sweepers (ItemSaveRegistry, PlayerSpawner), which reference
            // every ItemDefinition; they are named here so a human can tell a sweep edge from a scene or prefab
            // that would actually be left dangling.
            reason = "still referenced by " + incoming.Count + " scanned asset(s): " +
                     string.Join(", ", incoming.ToArray());
            return false;
        }

        /// <summary>A scanned referrer is an asset path; the scan's own marker is not.</summary>
        private static bool IsAssetPath(string entry) =>
            !string.IsNullOrEmpty(entry) &&
            entry.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>
        ///     Drops the now-null entries and any remaining duplicate itemIds from <c>ItemSaveRegistry</c>.
        ///     <para>
        ///     This is done HERE rather than by re-running <c>ItemsCatalogBuildTool</c>, which is the tool that
        ///     built the list: that entry point ends in <c>EditorUtility.DisplayDialog</c>, and a modal dialog
        ///     inside an editor job BLOCKS until someone clicks it. A job that hangs on a dialog wedges the
        ///     queue and every later MCP call with it.
        ///     </para>
        ///     <para>
        ///     Removing duplicates matters because <c>Initialize</c> only WARNS on a duplicate itemId and keeps
        ///     whichever it meets first - so the save system's choice of which Katana it resolves to was
        ///     list-order dependent. After this it is not.
        ///     </para>
        /// </summary>
        private static void CleanupItemSaveRegistry(StringBuilder report)
        {
            var guids = AssetDatabase.FindAssets("t:ItemSaveRegistry");
            if (guids == null || guids.Length == 0)
            {
                report.AppendLine("No ItemSaveRegistry found; nothing to clean.");
                return;
            }

            for (var g = 0; g < guids.Length; g++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[g]);
                var registry = AssetDatabase.LoadAssetAtPath<Zombera.Inventory.ItemSaveRegistry>(path);
                if (registry == null || registry.items == null)
                    continue;

                var before = registry.items.Count;
                var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
                var kept = new List<Zombera.Inventory.ItemDefinition>(before);
                var nulls = 0;
                var dupes = 0;

                for (var i = 0; i < registry.items.Count; i++)
                {
                    var item = registry.items[i];
                    if (item == null)
                    {
                        nulls++;
                        continue;
                    }

                    if (!seen.Add(item.itemId))
                    {
                        dupes++;
                        continue;
                    }

                    kept.Add(item);
                }

                if (nulls == 0 && dupes == 0)
                {
                    report.AppendLine("ItemSaveRegistry unchanged (" + before + " entries)");
                    continue;
                }

                registry.items = kept;
                EditorUtility.SetDirty(registry);
                UmaScopedSave.Save(registry);

                report.AppendLine("ItemSaveRegistry cleaned: " + before + " -> " + kept.Count +
                                  " (removed " + nulls + " null, " + dupes + " duplicate itemId)");
            }
        }
    }
}
#endif
