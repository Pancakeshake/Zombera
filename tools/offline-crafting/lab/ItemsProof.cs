// Proof + values-log rendering for the M1/M1b item assets. Kept apart from ItemsCommand so the
// orchestration and this reporting each stay well under the 500-line cap.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class ProofSection
    {
        public readonly string Name;
        public readonly string Title;
        public readonly List<string> Issues;

        public ProofSection(string name, string title, List<string> issues)
        {
            Name = name;
            Title = title;
            Issues = issues;
        }
    }

    public static class ItemsProof
    {
        public static void BuildProof(
            List<string> proof,
            CraftingItemTable table,
            ItemAssetContext context,
            List<ItemAssetDocument> documents,
            List<CraftingItemFolder> folders,
            List<ProofSection> sections,
            List<string> sourceErrors,
            List<string> writeLog,
            MoneySource money,
            int failures,
            bool pass)
        {
            var inventoryOnly = context.InventoryOnlyFields();
            proof.Add("Zombera offline crafting item assets proof");
            proof.Add("generated: " + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            proof.Add("worktree: " + LabPaths.RepoRoot);
            proof.Add("live snapshot: " + LabPaths.Snapshot);
            proof.Add("inventory commit: " + LabPaths.InventoryCommit);
            proof.Add("money commit: " + LabPaths.MoneySnapshot);
            proof.Add("authored data snapshot: " + LabPaths.ItemDataSnapshot);
            proof.Add("folders: " + FormatFolders(folders, table));
            proof.Add("items: " + table.Count + " (documents read: " + documents.Count + "; already at "
                      + LabPaths.Snapshot + ": " + context.AlreadyPresentAssets + " assets + "
                      + context.AlreadyPresentFolders + " folder metas, byte-identical)");
            proof.Add("money source: worktree=" + LabPaths.MoneyWorktree
                      + " assets=" + money.AssetCount + " files=" + money.Files.Count
                      + " ids=" + money.Items.Count + " guids=" + money.MetaGuids.Count);
            proof.Add("script guid: " + context.ScriptGuid + " (ItemDefinition.cs.meta at " + LabPaths.Snapshot + ")");
            proof.Add("fields: base=" + context.BaseFields.Count + " (live " + LabPaths.Snapshot + ")"
                      + " inventory=" + context.InventoryFields.Count + " (inventory " + LabPaths.InventoryCommit + ")"
                      + " required=" + context.RequiredFields.Count + " inventoryOnly=" + inventoryOnly.Count
                      + " [" + string.Join(", ", inventoryOnly) + "]");
            proof.Add("loot ids covered: " + table.LootIds.Count + "/" + table.LootIds.Count
                      + " rename=" + FormatAliases(table));
            proof.Add("mat ids referenced by crafting data: " + context.ReferencedMatIds.Count);
            proof.Add("item-tags ids: " + context.ItemTagIds.Count + " (mat ids " + context.ItemTagMatIds.Count + ")");
            proof.Add("required M1b ids: " + string.Join(", ", context.RequiredCraftingIds)
                      + " (all in item-tags: " + AllPresent(context.RequiredCraftingIds, context.ItemTagIds) + ")");
            proof.Add("recipe outputs checked: " + string.Join(", ", context.RequiredRecipeOutputIds)
                      + " (all present: " + AllPresent(context.RequiredRecipeOutputIds, context.RecipeOutputIds) + ")");
            proof.Add("durability scale: " + FormatDurability(table));
            proof.Add("money planned ids checked: " + context.MoneyPlannedIds.Count
                      + " (rule: item-values entries that are not mat_* and not source=crafting)");
            proof.Add("Money value conflicts: " + CountConflicts(table, context));
            for (var i = 0; i < table.Decisions.Count; i++)
            {
                proof.Add("decision: " + table.Decisions[i]);
            }

            for (var i = 0; i < writeLog.Count; i++)
            {
                proof.Add("[write] " + writeLog[i]);
            }

            proof.Add("");
            if (sourceErrors.Count > 0)
            {
                proof.Add("[source] FAIL " + sourceErrors.Count + " source/table problems");
                for (var i = 0; i < sourceErrors.Count; i++)
                {
                    proof.Add("  - " + sourceErrors[i]);
                }
            }
            else
            {
                proof.Add("[source] PASS source table + read-only snapshot loaded");
            }

            for (var s = 0; s < sections.Count; s++)
            {
                var section = sections[s];
                proof.Add("[" + section.Name + "] " + (section.Issues.Count == 0 ? "PASS" : "FAIL") + " " + section.Title);
                for (var i = 0; i < section.Issues.Count; i++)
                {
                    proof.Add("  - " + section.Issues[i]);
                }
            }

            proof.Add("");
            proof.Add("RESULT: " + (pass ? "PASS" : "FAIL") + " (items=" + table.Count
                      + ", failures=" + failures + ", recommendedValues=" + CountRecommended(table) + ")");
        }

        public static void BuildValuesLog(
            List<string> log, CraftingItemTable table, ItemAssetContext context, bool pass)
        {
            log.Add("# Crafting item values (M1 + M1b + M4)");
            log.Add("");
            log.Add("Source tables: `tools/offline-crafting/data/material-items.json` + `tool-items.json`. Assets: `"
                    + ItemFolders.For(ItemFolders.Materials).RelativeDir + "`, `"
                    + ItemFolders.For(ItemFolders.Tools).RelativeDir + "`, `"
                    + ItemFolders.For(ItemFolders.Medical).RelativeDir + "`, `"
                    + ItemFolders.For(ItemFolders.Traps).RelativeDir + "`. Authored against live snapshot `"
                    + LabPaths.ItemDataSnapshot + "`; proof rerun against `" + LabPaths.Snapshot + "`.");
            log.Add("Generated by `items --write`; proof result: **" + (pass ? "PASS" : "FAIL") + "**.");
            log.Add("");
            log.Add("| folder | itemId | displayName | weight kg | volumeL | maxStack | value | value source | maxDurability | healAmount | rarity | tags | for review |");
            log.Add("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            for (var i = 0; i < table.Items.Count; i++)
            {
                var item = table.Items[i];
                log.Add("| " + item.Folder + " | `" + item.ItemId + "` | " + item.DisplayName + " | "
                        + ItemAssetFormat.Float(item.Weight) + " | " + ItemAssetFormat.Float(item.VolumeL) + " | "
                        + item.MaxStack + " | " + item.EconomyValue + " | " + item.ValueSource + " | "
                        + item.MaxDurability + " | " + ItemAssetFormat.Float(item.HealAmount) + " | "
                        + item.Rarity + " | " + string.Join(", ", item.Tags) + " | " + ReviewFields(item) + " |");
            }

            log.Add("");
            log.Add("`for review` lists fields whose value is a crafting recommendation (non-sourced). "
                    + "`money` = Money's item-values.json; `lab-fixture` = the reference values in item-asset-spec.md.");
            log.Add("");
            log.Add("## Decisions");
            log.Add("");
            for (var i = 0; i < table.Decisions.Count; i++)
            {
                log.Add("- " + table.Decisions[i]);
            }

            log.Add("");
            log.Add("## Conflicts");
            log.Add("");
            var conflicts = 0;
            for (var i = 0; i < table.Items.Count; i++)
            {
                var item = table.Items[i];
                int money;
                if (context.MoneyMaxStacks.TryGetValue(item.ItemId, out money) && money != item.MaxStack)
                {
                    log.Add("- `" + item.ItemId + "`: maxStack " + item.MaxStack
                            + " (Inventory lab fixture) vs Money " + money + " -> using " + item.MaxStack
                            + " (source " + item.MaxStackSource + ").");
                    conflicts++;
                }
            }

            if (conflicts == 0)
            {
                log.Add("- none");
            }

            log.Add("");
            log.Add("## MISSING ART");
            log.Add("");
            log.Add("One inventory icon is missing per item id (inventoryIcon is null in every asset).");
            for (var i = 0; i < table.Items.Count; i++)
            {
                var folder = ItemFolders.For(table.Items[i].Folder);
                log.Add("- `" + table.Items[i].ItemId + "` -> `" + folder.RelativeDir + "/Icons/"
                        + table.Items[i].ItemId + ".png` (not authored)");
            }
        }

        private static string ReviewFields(CraftingItem item)
        {
            var fields = new List<string>();
            if (item.WeightSource == "crafting-recommended")
            {
                fields.Add("weight");
            }

            if (item.VolumeSource == "crafting-recommended")
            {
                fields.Add("volumeL");
            }

            if (item.MaxStackSource == "crafting-recommended")
            {
                fields.Add("maxStack");
            }

            if (item.ValueSource == "crafting-recommended")
            {
                fields.Add("value");
            }

            if (item.MaxDurabilitySource == "crafting-recommended")
            {
                fields.Add("maxDurability");
            }

            if (item.HealAmountSource == "crafting-recommended")
            {
                fields.Add("healAmount");
            }

            return fields.Count == 0 ? "—" : string.Join(", ", fields);
        }

        private static int CountRecommended(CraftingItemTable table)
        {
            var count = 0;
            for (var i = 0; i < table.Items.Count; i++)
            {
                if (table.Items[i].ValueSource == "crafting-recommended")
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountConflicts(CraftingItemTable table, ItemAssetContext context)
        {
            var count = 0;
            for (var i = 0; i < table.Items.Count; i++)
            {
                int money;
                if (context.MoneyMaxStacks.TryGetValue(table.Items[i].ItemId, out money)
                    && money != table.Items[i].MaxStack)
                {
                    count++;
                }
            }

            return count;
        }

        private static string FormatAliases(CraftingItemTable table)
        {
            var parts = new List<string>();
            foreach (var pair in table.LootIdAliases)
            {
                parts.Add(pair.Key + "->" + pair.Value);
            }

            parts.Sort(StringComparer.Ordinal);
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }

        private static string FormatFolders(List<CraftingItemFolder> folders, CraftingItemTable table)
        {
            var parts = new List<string>();
            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                var count = 0;
                for (var i = 0; i < table.Items.Count; i++)
                {
                    if (string.Equals(table.Items[i].Folder, folder.Name, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }

                parts.Add(folder.Name + "=" + count + " guid=" + ItemFolders.GuidFor(folder));
            }

            return string.Join("; ", parts);
        }

        private static string FormatDurability(CraftingItemTable table)
        {
            var tools = new List<string>();
            for (var i = 0; i < table.Items.Count; i++)
            {
                var item = table.Items[i];
                if (string.Equals(item.Folder, ItemFolders.Tools, StringComparison.Ordinal))
                {
                    tools.Add(item.ItemId + "=" + item.MaxDurability);
                }
            }

            return "uses (ItemDurability.ApplyWear subtracts uses / MaxDurability; 0 = non-degradable); tools "
                   + string.Join(", ", tools);
        }

        private static string AllPresent(List<string> wanted, HashSet<string> available)
        {
            var missing = new List<string>();
            for (var i = 0; i < wanted.Count; i++)
            {
                if (!available.Contains(wanted[i]))
                {
                    missing.Add(wanted[i]);
                }
            }

            return missing.Count == 0 ? "yes" : "missing " + string.Join(", ", missing);
        }
    }
}
