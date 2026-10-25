#if UNITY_EDITOR
// UmaItemAuditAll.cs
// Project-wide duplicate audit for ItemDefinitions, with the reference evidence for every group.
//
// WHY IT EXISTS. Deduplicating Katana revealed that ItemSaveRegistry held TEN duplicate itemIds, not the
// two Katana accounted for - so roughly eight other items have the same duplicated-asset problem, each one
// silently resolved by ItemSaveRegistry.Initialize keeping whichever copy it meets first. Handling those
// one item at a time means one reference scan each; this does ONE pass for the whole project and reports
// every group together, so the decisions can be made side by side instead of serialised behind eight runs.
//
// It REPORTS ONLY. It deletes nothing and moves nothing - UmaItemDeduplication and UmaItemConsolidation
// still require an explicitly named survivor for each item.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>Lists every duplicate-itemId group with referrer evidence, without changing anything.</summary>
    public static class UmaItemAuditAll
    {
        public static string Run() => Audit();

        /// <summary>
        ///     MCP/console entry point. QUEUED, not inline: the audit reads every project text asset, which is
        ///     far too much work to do inside an MCP request (AGENTS.md section 9).
        /// </summary>
        public static string QueueAudit()
        {
            return EditorJobQueue.TryBegin(
                "uma-audit-all-items",
                () => EditorJobResult.Success(Audit()),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Audit()
        {
            var builder = new StringBuilder();

            var guids = AssetDatabase.FindAssets("t:ItemDefinition");
            builder.AppendLine("ItemDefinitions found: " + guids.Length);
            builder.AppendLine();

            // itemId -> the assets claiming it.
            var byId = new Dictionary<string, List<string>>(System.StringComparer.OrdinalIgnoreCase);
            var allPaths = new List<string>();

            // An empty itemId is a defect, not a shared identity. Keeping these out of byId is the
            // whole point: bucketed together they look like N copies of one asset, get pushed into
            // duplicateGuids, and the report tells the reader to deduplicate unrelated items.
            var emptyIdPaths = new List<string>();

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
                if (item == null)
                    continue;

                allPaths.Add(path);

                if (string.IsNullOrWhiteSpace(item.itemId))
                {
                    emptyIdPaths.Add(path);
                    continue;
                }

                var id = item.itemId;
                if (!byId.TryGetValue(id, out var list))
                {
                    list = new List<string>();
                    byId[id] = list;
                }

                list.Add(path);
            }

            // One reference pass for every asset in every duplicate group.
            var duplicateGuids = new List<string>();
            foreach (var pair in byId)
            {
                if (pair.Value.Count <= 1) continue;
                for (var i = 0; i < pair.Value.Count; i++)
                {
                    var guid = AssetDatabase.AssetPathToGUID(pair.Value[i]);
                    if (!string.IsNullOrEmpty(guid))
                        duplicateGuids.Add(guid);
                }
            }

            var referrers = duplicateGuids.Count > 0
                ? UmaAssetReferenceScan.FindReferrers(duplicateGuids)
                : new Dictionary<string, List<string>>();

            var groups = new List<KeyValuePair<string, List<string>>>();
            foreach (var pair in byId)
            {
                if (pair.Value.Count > 1)
                    groups.Add(pair);
            }

            builder.AppendLine("duplicate itemId groups: " + groups.Count);
            builder.AppendLine("total ItemDefinitions involved: " + duplicateGuids.Count);
            builder.AppendLine();

            if (emptyIdPaths.Count > 0)
            {
                builder.AppendLine("empty itemId (NOT duplicate groups - each asset stands alone): "
                                   + emptyIdPaths.Count);
                for (var i = 0; i < emptyIdPaths.Count; i++)
                    builder.AppendLine("  " + emptyIdPaths[i]);
                builder.AppendLine();
            }

            if (groups.Count == 0)
            {
                builder.AppendLine("No duplicate itemIds. Nothing to deduplicate.");
                return builder.ToString();
            }

            for (var g = 0; g < groups.Count; g++)
            {
                builder.AppendLine("=== " + groups[g].Key + "  (" + groups[g].Value.Count + " copies) ===");

                for (var i = 0; i < groups[g].Value.Count; i++)
                {
                    var path = groups[g].Value[i];
                    var guid = AssetDatabase.AssetPathToGUID(path);

                    referrers.TryGetValue(guid, out var paths);

                    // Self-references are already excluded by the scan; these are real incoming edges.
                    var count = paths != null ? paths.Count : 0;
                    builder.AppendLine("  [" + count + " referrer(s)] " + path);

                    if (paths == null) continue;
                    for (var r = 0; r < paths.Count; r++)
                        builder.AppendLine("        <- " + paths[r]);
                }

                builder.AppendLine();
            }

            builder.AppendLine("HOW TO READ THIS: a high referrer count from ItemSaveRegistry or PlayerSpawner " +
                               "means nothing - both SWEEP every ItemDefinition in the project. Weight scene and " +
                               "prefab references, and which copy owns the referenced WeaponData/ArmorData. " +
                               "Then call UmaItemDeduplication.QueueDeleteDuplicates with the survivor, followed " +
                               "by UmaItemConsolidation.QueueConsolidate. An empty itemId is listed separately " +
                               "above and is never a group - give it an id instead of deduplicating it.");

            return builder.ToString();
        }
    }
}
#endif
