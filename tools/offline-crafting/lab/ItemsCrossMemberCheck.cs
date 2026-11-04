// M3 cross-member checks h-j: Crafting's documents against Money's read-only snapshot.
// Kept out of ItemsCommand so the orchestration stays under the 500-line cap.
using System;
using System.Collections.Generic;

namespace Zombera.OfflineCrafting.Lab
{
    public static class ItemsCrossMemberCheck
    {
        // (h) case-insensitive itemId collision between ours and Money's 22.
        public static List<string> CheckIds(List<ItemAssetDocument> documents, MoneySource money)
        {
            var issues = Incomplete(money);
            var byId = new Dictionary<string, MoneyItemAsset>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in money.Items)
            {
                if (!byId.ContainsKey(item.ItemId))
                {
                    byId[item.ItemId] = item;
                }
            }

            foreach (var document in documents)
            {
                MoneyItemAsset other;
                if (byId.TryGetValue(document.ItemId, out other))
                {
                    issues.Add(document.ItemId + ": crafting " + document.AssetPath + " <-> money " + other.Path);
                }
            }

            return issues;
        }

        // (i) GUID collision between our item metas + folder metas and Money's .meta guids.
        public static List<string> CheckGuids(
            List<ItemAssetDocument> documents, List<CraftingItemFolder> folders, MoneySource money)
        {
            var issues = Incomplete(money);
            var byGuid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in money.MetaGuids)
            {
                if (!byGuid.ContainsKey(pair.Value))
                {
                    byGuid[pair.Value] = pair.Key;
                }
            }

            foreach (var document in documents)
            {
                AddGuidCollision(issues, byGuid, document.Guid, document.AssetPath);
            }

            foreach (var folder in folders)
            {
                AddGuidCollision(issues, byGuid, ItemFolders.GuidFor(folder), folder.RelativeMetaPath);
            }

            return issues;
        }

        // (j) no asset path (or .meta path) is used by both members.
        public static List<string> CheckPaths(
            List<ItemAssetDocument> documents, List<CraftingItemFolder> folders, MoneySource money)
        {
            var issues = Incomplete(money);
            var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var document in documents)
            {
                ours.Add(document.AssetPath);
                ours.Add(document.AssetPath + ".meta");
            }

            foreach (var folder in folders)
            {
                ours.Add(folder.RelativeMetaPath);
            }

            foreach (var file in money.Files)
            {
                if (ours.Contains(file))
                {
                    issues.Add("path used by both members: " + file);
                }
            }

            return issues;
        }

        private static void AddGuidCollision(
            List<string> issues, Dictionary<string, string> byGuid, string guid, string oursPath)
        {
            string other;
            if (byGuid.TryGetValue(guid, out other))
            {
                issues.Add(guid + ": " + oursPath + " <-> money " + other);
            }
        }

        private static List<string> Incomplete(MoneySource money)
        {
            var issues = new List<string>();
            if (money.Errors.Count > 0)
            {
                issues.Add("money source incomplete (" + money.Errors.Count
                           + " errors) - this check is not conclusive");
            }

            return issues;
        }
    }
}
