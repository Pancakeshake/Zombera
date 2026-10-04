#if UNITY_EDITOR
// UmaContentFolderMigration.cs
// One-shot, idempotent rename of the clothing category folders from EquipmentSlot names to UMA
// wardrobe slot names.
//
// WHY: a category in this pipeline IS a UMA wardrobe slot (see UmaContentPipelineRegistry), but the
// folders were created years ago from the gameplay EquipmentSlot vocabulary, where the same concept has
// a different name - Head/Helmet, Back/Shoulders, Belt/Waist. Leaving both vocabularies in play is what
// produced the "Belt" bug: the folder said Belt, the mapping said Belt, and neither existed in UMA.
//
// Safe to run because Back, Belt and Head are all empty - verified before the rename, and re-verified
// here so a later content addition cannot be silently moved. Chest, Face, Feet and Legs already match
// both vocabularies and are left alone.
//
// Runs through EditorJobQueue so the AssetDatabase mutation happens outside an MCP request, matching
// how every other editor tool in this project does real work (AGENTS.md section 9).

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Renames legacy EquipmentSlot-named clothing folders to UMA wardrobe slot names.</summary>
    public static class UmaContentFolderMigration
    {
        private static readonly (string From, string To)[] ClothingRenames =
        {
            ("Back", "Shoulders"),
            ("Belt", "Waist"),
            ("Head", "Helmet")
        };

        /// <summary>MCP/console entry point: queues the rename and returns immediately.</summary>
        public static string QueueClothingCategoryRename()
        {
            return EditorJobQueue.TryBegin("uma-clothing-folder-rename", Run, out var error)
                ? "queued"
                : "refused: " + error;
        }

        [MenuItem("Zombera/Content/Migrate \u2014 Clothing Category Folders To Wardrobe Slot Names", priority = 1102)]
        private static void MenuRename()
        {
            if (!EditorJobQueue.TryBeginImmediate("uma-clothing-folder-rename", Run, out var error))
                Debug.LogWarning("[UmaContentFolderMigration] refused: " + error);
        }

        private static EditorJobResult Run()
        {
            var report = new StringBuilder();
            var renamed = 0;
            var skipped = 0;
            var problems = new List<string>();

            for (var i = 0; i < ClothingRenames.Length; i++)
            {
                var (from, to) = ClothingRenames[i];
                var fromPath = UmaContentPipelineRegistry.ClothingRoot + "/" + from;
                var toPath = UmaContentPipelineRegistry.ClothingRoot + "/" + to;

                var fromExists = AssetDatabase.IsValidFolder(fromPath);
                var toExists = AssetDatabase.IsValidFolder(toPath);

                if (!fromExists && toExists)
                {
                    report.AppendLine("  " + from + " -> " + to + ": already migrated, skipped");
                    skipped++;
                    continue;
                }

                if (!fromExists)
                {
                    report.AppendLine("  " + from + " -> " + to + ": source folder does not exist, skipped");
                    skipped++;
                    continue;
                }

                if (toExists)
                {
                    // Both present. Never merge automatically - that could bury content.
                    problems.Add("Both '" + fromPath + "' and '" + toPath + "' exist. Resolve by hand.");
                    report.AppendLine("  " + from + " -> " + to + ": CONFLICT, both exist");
                    continue;
                }

                var assetCount = CountAssets(fromPath);
                if (assetCount > 0)
                {
                    // The rename is only safe for empty folders. Refuse rather than move content whose
                    // references we have not inspected.
                    problems.Add("'" + fromPath + "' holds " + assetCount +
                                 " asset(s); expected an empty folder. Not moving.");
                    report.AppendLine("  " + from + " -> " + to + ": NOT EMPTY (" + assetCount + " assets), skipped");
                    continue;
                }

                var moved = AssetDatabase.MoveAsset(fromPath, toPath);
                if (string.IsNullOrEmpty(moved))
                {
                    report.AppendLine("  " + from + " -> " + to + ": renamed");
                    renamed++;
                }
                else
                {
                    problems.Add("MoveAsset failed " + fromPath + " -> " + toPath + ": " + moved);
                    report.AppendLine("  " + from + " -> " + to + ": FAILED " + moved);
                }
            }

            AssetDatabase.Refresh();

            var summary = "renamed=" + renamed + " skipped=" + skipped + " problems=" + problems.Count + "\n" +
                          report.ToString().TrimEnd();

            for (var i = 0; i < problems.Count; i++)
                Debug.LogWarning("[UmaContentFolderMigration] " + problems[i]);

            return problems.Count == 0
                ? EditorJobResult.Success(summary)
                : EditorJobResult.Failure(problems.Count + " problem(s) during folder rename.", summary);
        }

        /// <summary>Counts real assets, ignoring Unity's own <c>.meta</c> sidecars.</summary>
        private static int CountAssets(string folderPath)
        {
            var guids = AssetDatabase.FindAssets(string.Empty, new[] { folderPath });
            return guids == null ? 0 : guids.Length;
        }
    }
}
#endif
