// Folder-meta and asset-path checks for `items` (rule d). Split from ItemsCheck so both files stay
// well under the 500-line cap and each owns one concern: fields/ids/values vs paths/folders.
using System;
using System.Collections.Generic;

namespace Zombera.OfflineCrafting.Lab
{
    public static class ItemsFolderCheck
    {
        public static List<string> CheckPaths(
            List<ItemAssetDocument> documents, ItemAssetContext context, List<CraftingItemFolder> folders)
        {
            var issues = new List<string>();
            for (var d = 0; d < documents.Count; d++)
            {
                if (context.ExistingPaths.Contains(documents[d].AssetPath))
                {
                    issues.Add(documents[d].ItemId + ": asset path already exists at " + LabPaths.Snapshot);
                }

                if (context.ExistingPaths.Contains(documents[d].AssetPath + ".meta"))
                {
                    issues.Add(documents[d].ItemId + ": .meta path already exists at " + LabPaths.Snapshot);
                }
            }

            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                if (context.ExistingPaths.Contains(folder.RelativeMetaPath))
                {
                    issues.Add("folder meta already exists at " + LabPaths.Snapshot + ": " + folder.RelativeMetaPath);
                }

                if (context.ExistingPaths.Contains(folder.RelativeDir))
                {
                    issues.Add(folder.Name + " folder already exists at " + LabPaths.Snapshot + ": " + folder.RelativeDir);
                }
            }

            return issues;
        }

        // (d) folder metas: deterministic GUIDs, unique, and absent from the snapshot.
        public static List<string> CheckGuids(
            List<ItemAssetDocument> documents, ItemAssetContext context, List<CraftingItemFolder> folders)
        {
            var issues = new List<string>();
            var documentGuids = new HashSet<string>(StringComparer.Ordinal);
            for (var d = 0; d < documents.Count; d++)
            {
                documentGuids.Add(documents[d].Guid);
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                var guid = ItemFolders.GuidFor(folder);
                if (!seen.Add(guid))
                {
                    issues.Add(folder.Name + ": folder GUID " + guid + " is not unique");
                }

                if (context.ExistingGuids.Contains(guid))
                {
                    issues.Add(folder.Name + ": folder GUID " + guid + " collides with a .meta GUID at " + LabPaths.Snapshot);
                }

                if (documentGuids.Contains(guid))
                {
                    issues.Add(folder.Name + ": folder GUID " + guid + " collides with an item GUID in our set");
                }
            }

            return issues;
        }
    }
}
