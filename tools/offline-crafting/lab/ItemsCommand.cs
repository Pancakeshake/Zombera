// `items [--write]`: author/verify the M1/M1b/M4 crafting ItemDefinition assets (materials, tools,
// medical, traps).
// --write creates each used folder meta plus one <itemId>.asset/.asset.meta per table row, then proves
// the result against snapshot 462802f38. Plain `items` checks only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Zombera.OfflineCrafting.Lab
{
    public static class ItemsCommand
    {
        private static readonly Regex ScriptLine =
            new Regex("m_Script: \\{fileID: 11500000, guid: ([0-9a-f]+), type: 3\\}", RegexOptions.Compiled);

        public static CommandResult Run(bool write)
        {
            var proof = new List<string>();
            var valuesLog = new List<string>();
            var failures = 0;
            var documents = new List<ItemAssetDocument>();
            var context = new ItemAssetContext();
            var sourceErrors = new List<string>();
            var freshness = new List<string>();
            var writeLog = new List<string>();
            var table = CraftingItemTable.Load(new[] { LabPaths.MaterialItemsJson, LabPaths.ToolItemsJson });
            sourceErrors.AddRange(table.Errors);
            var folders = ItemFolders.UsedBy(table.Items);

            var gitErrors = new List<string>();
            LoadContext(context, gitErrors);
            if (gitErrors.Count > 0)
            {
                sourceErrors.AddRange(gitErrors);
            }

            var money = MoneySource.Load();

            if (sourceErrors.Count == 0)
            {
                documents = ItemAssetFormat.BuildDocuments(table, context.ScriptGuid);
                sourceErrors.AddRange(ItemsExisting.Reconcile(context, documents, folders));
            }

            if (sourceErrors.Count == 0)
            {
                if (write)
                {
                    WriteAssets(documents, folders, writeLog);
                }

                documents = ReadBack(documents, folders, freshness, sourceErrors);
            }

            sourceErrors.AddRange(money.Errors);

            var sections = new List<ProofSection>();
            sections.Add(new ProofSection("a", "m_Script guid vs ItemDefinition.cs.meta at " + LabPaths.Snapshot,
                CheckScriptGuid(documents, context)));
            var fieldIssues = new List<string>(ItemsCheck.CheckFieldNames(documents, context.AllowedFields));
            fieldIssues.AddRange(ItemsCheck.CheckRequiredFields(documents, context.RequiredFields));
            sections.Add(new ProofSection("b", "serialized field names (base + Inventory)", fieldIssues));
            sections.Add(new ProofSection("c", "itemId collisions (case-insensitive)", ItemsCheck.CheckItemIds(documents, context)));
            var guidIssues = new List<string>(ItemsCheck.CheckGuids(documents, context));
            guidIssues.AddRange(ItemsFolderCheck.CheckGuids(documents, context, folders));
            guidIssues.AddRange(ItemsFolderCheck.CheckPaths(documents, context, folders));
            sections.Add(new ProofSection("d", "GUID, folder + path collisions at " + LabPaths.Snapshot, guidIssues));
            sections.Add(new ProofSection("e", "crafting id/loot coverage + recipe-output ids", ItemsCheck.CheckCoverage(table, context)));
            sections.Add(new ProofSection("f", "weight/volumeL/maxStack/economyValue rules", ItemsCheck.CheckValues(table, context)));
            sections.Add(CheckControl(documents, context));
            sections.Add(new ProofSection("h", "itemId collision (case-insensitive): Crafting " + documents.Count
                + " vs Money " + money.Items.Count + " at " + LabPaths.MoneySnapshot,
                ItemsCrossMemberCheck.CheckIds(documents, money)));
            sections.Add(new ProofSection("i", "GUID collision: Crafting " + documents.Count + "+" + folders.Count
                + " folder metas vs Money " + money.MetaGuids.Count + " .meta guids",
                ItemsCrossMemberCheck.CheckGuids(documents, folders, money)));
            sections.Add(new ProofSection("j", "asset path overlap: Crafting " + (documents.Count * 2 + folders.Count)
                + " paths vs Money " + money.Files.Count + " files",
                ItemsCrossMemberCheck.CheckPaths(documents, folders, money)));
            sections.Add(new ProofSection("freshness", "disk output matches the source table", freshness));

            for (var i = 0; i < sections.Count; i++)
            {
                failures += sections[i].Issues.Count;
            }

            failures += sourceErrors.Count;
            var pass = failures == 0 && table.Count > 0 && documents.Count == table.Count;
            ItemsProof.BuildProof(proof, table, context, documents, folders, sections, sourceErrors, writeLog, money, failures, pass);
            ItemsProof.BuildValuesLog(valuesLog, table, context, pass);
            WriteOutputs(proof, valuesLog);

            var summary = "items " + (pass ? "PASS" : "FAIL")
                + " items=" + table.Count
                + " folders=" + folders.Count
                + " fields=" + context.RequiredFields.Count
                + " inventoryOnly=" + context.InventoryOnlyFields().Count
                + " loot=" + table.LootIds.Count + "/" + table.LootIds.Count
                + " refs=" + context.ReferencedMatIds.Count
                + " moneyAssets=" + money.AssetCount
                + " failures=" + failures
                + " write=" + (write ? "yes" : "no");
            return CommandResult.Create("items", pass, summary);
        }

        private static void LoadContext(ItemAssetContext context, List<string> errors)
        {
            if (!File.Exists(LabPaths.MaterialItemsJson))
            {
                errors.Add("material-items.json not found: " + LabPaths.MaterialItemsJson);
            }

            if (!File.Exists(LabPaths.ToolItemsJson))
            {
                errors.Add("tool-items.json not found: " + LabPaths.ToolItemsJson);
            }

            var metaText = Show(LabPaths.Snapshot, "Assets/01_Game/06_Inventory/Items/ItemDefinition.cs.meta", errors);
            context.ScriptGuid = ItemsCheck.MetaGuidFromText(metaText);
            if (!string.Equals(context.ScriptGuid, ItemAssetFormat.ExpectedScriptGuid, StringComparison.Ordinal))
            {
                errors.Add("ItemDefinition.cs.meta at " + LabPaths.Snapshot + " has guid '" + context.ScriptGuid
                           + "', expected " + ItemAssetFormat.ExpectedScriptGuid);
            }

            var baseText = Show(LabPaths.Snapshot, "Assets/01_Game/06_Inventory/Items/ItemDefinition.cs", errors);
            context.BaseFields = ItemsCheck.ExtractItemDefinitionFields(baseText, errors);
            var inventoryText = Show(
                LabPaths.InventoryCommit, LabPaths.InventoryItemDefinitionRelativePath, errors);
            context.InventoryFields = ItemsCheck.ExtractItemDefinitionFields(inventoryText, errors);

            context.AllowedFields = new HashSet<string>(context.BaseFields, StringComparer.Ordinal);
            context.AllowedFields.UnionWith(context.InventoryFields);
            context.RequiredFields = new HashSet<string>(context.AllowedFields, StringComparer.Ordinal);

            LoadExistingItemIds(context, errors);
            LoadExistingGuids(context, errors);

            List<string> paths;
            string pathError;
            if (LabGit.TryListTree(LabPaths.Snapshot, "Assets/02_Shared/ScriptableObjects/Items/Crafting", out paths, out pathError))
            {
                context.ExistingPaths.UnionWith(paths);
            }
            else
            {
                errors.Add(pathError);
            }

            if (File.Exists(LabPaths.MoneyValuesPath))
            {
                ItemSources.LoadMoney(LabPaths.MoneyValuesPath, context, errors);
            }
            else
            {
                errors.Add("Money item-values.json not found: " + LabPaths.MoneyValuesPath);
            }

            context.ReferencedMatIds = ItemSources.ScanMatReferences(new[]
            {
                LabPaths.RecipesJson,
                LabPaths.BlockedRecipesJson,
                LabPaths.SalvageJson,
                LabPaths.ItemTagsJson
            }, errors);
            context.RecipeOutputIds = ItemSources.LoadRecipeOutputIds(LabPaths.RecipesJson, errors);

            var tags = ItemTagCatalog.Load(LabPaths.ItemTagsJson);
            for (var i = 0; i < tags.Items.Count; i++)
            {
                context.ItemTagIds.Add(tags.Items[i].DefId);
                if (tags.Items[i].DefId.StartsWith("mat_", StringComparison.Ordinal))
                {
                    context.ItemTagMatIds.Add(tags.Items[i].DefId);
                }
            }

            // M1b: the exact ids recipes/item-tags already use. A missing recipe output is reported, never renamed.
            context.RequiredCraftingIds.AddRange(new[]
            {
                "tool_knife", "tool_pickaxe", "tool_shovel", "med_disinfectant"
            });
            context.RequiredRecipeOutputIds.AddRange(new[]
            {
                "tool_pickaxe", "tool_shovel", "med_disinfectant"
            });
        }

        private static void LoadExistingItemIds(ItemAssetContext context, List<string> errors)
        {
            List<string> lines;
            string error;
            if (!LabGit.TryGrep(LabPaths.Snapshot, "^  itemId:", "*.asset", out lines, out error))
            {
                errors.Add(error);
                return;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var index = lines[i].IndexOf("itemId:", StringComparison.Ordinal);
                if (index < 0)
                {
                    continue;
                }

                var id = lines[i].Substring(index + 7).Trim();
                if (id.Length > 0)
                {
                    context.ExistingItemIds.Add(id);
                }
            }
        }

        private static void LoadExistingGuids(ItemAssetContext context, List<string> errors)
        {
            List<string> lines;
            string error;
            if (!LabGit.TryGrep(LabPaths.Snapshot, "^guid:", "*.meta", out lines, out error))
            {
                errors.Add(error);
                return;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var index = lines[i].IndexOf("guid:", StringComparison.Ordinal);
                if (index < 0)
                {
                    continue;
                }

                var guid = lines[i].Substring(index + 5).Trim();
                if (guid.Length > 0)
                {
                    context.ExistingGuids.Add(guid);
                }
            }
        }

        private static string Show(string snapshot, string path, List<string> errors)
        {
            string text;
            string error;
            if (!LabGit.TryShow(snapshot, path, out text, out error))
            {
                errors.Add(error);
                return "";
            }

            return text;
        }

        private static void WriteAssets(
            List<ItemAssetDocument> documents, List<CraftingItemFolder> folders, List<string> writeLog)
        {
            var encoding = new UTF8Encoding(false);
            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                Directory.CreateDirectory(folder.DiskDir);
                var folderMeta = ItemAssetFormat.BuildFolderMeta(ItemFolders.GuidFor(folder));
                File.WriteAllText(folder.MetaDiskPath, folderMeta, encoding);
                writeLog.Add("wrote " + Relative(folder.MetaDiskPath));
            }

            for (var i = 0; i < documents.Count; i++)
            {
                File.WriteAllText(documents[i].AssetDiskPath, documents[i].AssetText, encoding);
                File.WriteAllText(documents[i].MetaDiskPath, documents[i].MetaText, encoding);
            }

            writeLog.Add("wrote " + documents.Count + " .asset + " + documents.Count + " .asset.meta files");
        }

        private static List<ItemAssetDocument> ReadBack(
            List<ItemAssetDocument> expected,
            List<CraftingItemFolder> folders,
            List<string> freshness,
            List<string> errors)
        {
            var actual = new List<ItemAssetDocument>(expected.Count);
            for (var i = 0; i < expected.Count; i++)
            {
                var source = expected[i];
                var doc = new ItemAssetDocument
                {
                    Item = source.Item,
                    Folder = source.Folder,
                    ItemId = source.ItemId,
                    Guid = source.Guid,
                    AssetPath = source.AssetPath,
                    AssetDiskPath = source.AssetDiskPath,
                    MetaDiskPath = source.MetaDiskPath,
                    AssetText = source.AssetText,
                    MetaText = source.MetaText
                };
                if (File.Exists(source.AssetDiskPath))
                {
                    doc.AssetText = File.ReadAllText(source.AssetDiskPath);
                    if (!string.Equals(doc.AssetText, source.AssetText, StringComparison.Ordinal))
                    {
                        freshness.Add(source.ItemId + ": .asset on disk differs from the generated table output");
                    }
                }
                else
                {
                    errors.Add(source.ItemId + ": missing asset on disk: " + Relative(source.AssetDiskPath));
                }

                if (File.Exists(source.MetaDiskPath))
                {
                    doc.MetaText = File.ReadAllText(source.MetaDiskPath);
                    if (!string.Equals(doc.MetaText, source.MetaText, StringComparison.Ordinal))
                    {
                        freshness.Add(source.ItemId + ": .asset.meta on disk differs from the generated guid");
                    }
                }
                else
                {
                    errors.Add(source.ItemId + ": missing .asset.meta on disk: " + Relative(source.MetaDiskPath));
                }

                actual.Add(doc);
            }

            for (var f = 0; f < folders.Count; f++)
            {
                var folder = folders[f];
                var expectedMeta = ItemAssetFormat.BuildFolderMeta(ItemFolders.GuidFor(folder));
                if (File.Exists(folder.MetaDiskPath))
                {
                    var folderMeta = File.ReadAllText(folder.MetaDiskPath);
                    if (!string.Equals(folderMeta, expectedMeta, StringComparison.Ordinal))
                    {
                        freshness.Add(folder.Name + ".meta differs from md5('" + folder.GuidSeed + "')");
                    }
                }
                else
                {
                    errors.Add("missing folder meta on disk: " + Relative(folder.MetaDiskPath));
                }
            }

            return actual;
        }

        private static List<string> CheckScriptGuid(List<ItemAssetDocument> documents, ItemAssetContext context)
        {
            var issues = new List<string>();
            if (string.IsNullOrEmpty(context.ScriptGuid))
            {
                issues.Add("could not read the ItemDefinition.cs.meta guid at " + LabPaths.Snapshot);
                return issues;
            }

            for (var i = 0; i < documents.Count; i++)
            {
                var match = ScriptLine.Match(documents[i].AssetText);
                if (!match.Success)
                {
                    issues.Add(documents[i].ItemId + ": no m_Script line");
                    continue;
                }

                if (!string.Equals(match.Groups[1].Value, context.ScriptGuid, StringComparison.Ordinal))
                {
                    issues.Add(documents[i].ItemId + ": m_Script guid " + match.Groups[1].Value
                               + " != " + context.ScriptGuid);
                }
            }

            return issues;
        }

        private static ProofSection CheckControl(List<ItemAssetDocument> documents, ItemAssetContext context)
        {
            var section = new ProofSection("g", "EXPECT-FAIL control (bad field name + duplicate id)", new List<string>());
            if (documents.Count == 0)
            {
                section.Issues.Add("control could not run: no documents");
                return section;
            }

            var first = documents[0];
            var doctored = new ItemAssetDocument
            {
                Item = first.Item,
                Folder = first.Folder,
                ItemId = first.ItemId,
                Guid = first.Guid,
                AssetPath = first.AssetPath,
                AssetDiskPath = first.AssetDiskPath,
                MetaDiskPath = first.MetaDiskPath,
                MetaText = first.MetaText,
                IsDoctored = true,
                AssetText = first.AssetText.Replace(
                    "  m_EditorClassIdentifier: Zombera.Gameplay::Zombera.Inventory.ItemDefinition",
                    "  m_EditorClassIdentifier: Zombera.Gameplay::Zombera.Inventory.ItemDefinition\n  notARealField: 1")
            };
            var controlDocs = new List<ItemAssetDocument> { first, doctored };
            var fieldIssues = ItemsCheck.CheckFieldNames(controlDocs, context.AllowedFields);
            var idIssues = ItemsCheck.CheckItemIds(controlDocs, context);
            var fieldCaught = HasIssueFor(fieldIssues, "notARealField");
            var idCaught = HasIssueFor(idIssues, "duplicate itemId");
            if (!fieldCaught)
            {
                section.Issues.Add("control NOT caught: a bad serialized field name did not fail");
            }

            if (!idCaught)
            {
                section.Issues.Add("control NOT caught: a duplicate itemId did not fail");
            }

            return section;
        }

        private static bool HasIssueFor(List<string> issues, string token)
        {
            for (var i = 0; i < issues.Count; i++)
            {
                if (issues[i].IndexOf(token, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void WriteOutputs(List<string> proof, List<string> valuesLog)
        {
            Directory.CreateDirectory(LabPaths.ItemsOutputDir);
            File.WriteAllText(Path.Combine(LabPaths.ItemsOutputDir, "items-proof.txt"),
                string.Join("\n", proof) + "\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(LabPaths.ItemsOutputDir, "values-log.md"),
                string.Join("\n", valuesLog) + "\n", new UTF8Encoding(false));
        }

        private static string Relative(string diskPath)
        {
            var full = Path.GetFullPath(diskPath);
            var root = Path.GetFullPath(LabPaths.RepoRoot) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(root.Length).Replace('\\', '/')
                : full;
        }
    }
}
