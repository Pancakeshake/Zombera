// Loads the crafting item source tables (data/material-items.json + data/tool-items.json): the M1
// materials, the M1b tools and medical item, and the M4 tools and traps. Problems are collected, never thrown.
using System;
using System.Collections.Generic;
using Zombera.Crafting;
namespace Zombera.OfflineCrafting.Lab
{
    public sealed class CraftingItem
    {
        public string Folder = ItemFolders.Materials;
        public string ItemId = "";
        public string DisplayName = "";
        public string Description = "";
        public int ItemType;
        public float Weight;
        public float VolumeL;
        public bool Stackable;
        public int MaxStack;
        public int EconomyValue;
        public string Rarity = "";
        public List<string> Tags = new List<string>();
        public bool HasInventoryIcon;
        public float HealAmount;
        public float MealQuality;
        public int MaxDurability;
        public int ToolTier;
        public float CarryBonusKg;
        public string RecipeBaseName = "";
        public string EquipSlotHint = "";

        public string WeightSource = "";
        public string VolumeSource = "";
        public string MaxStackSource = "";
        public string ValueSource = "";
        public string MaxDurabilitySource = "";
        public string HealAmountSource = "";
    }

    public sealed partial class CraftingItemTable
    {
        public string Status = "";
        public string Snapshot = "";
        public List<string> Decisions = new List<string>();
        public List<string> LootIds = new List<string>();
        public Dictionary<string, string> LootIdAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<CraftingItem> Items = new List<CraftingItem>();
        public List<string> Errors = new List<string>();

        private readonly Dictionary<string, CraftingItem> _byId = new Dictionary<string, CraftingItem>(StringComparer.Ordinal);

        public int Count
        {
            get { return Items.Count; }
        }

        public bool TryGet(string itemId, out CraftingItem item)
        {
            return _byId.TryGetValue(itemId, out item);
        }

        public static CraftingItemTable Load(IEnumerable<string> paths)
        {
            var table = new CraftingItemTable();
            foreach (var path in paths)
            {
                table.LoadFile(path);
            }

            ValidateLoot(table);
            ValidateLootOrder(table);
            return table;
        }

        private void LoadFile(string path)
        {
            if (!System.IO.File.Exists(path))
            {
                Errors.Add("item table not found: " + path);
                return;
            }

            string text;
            var readErrors = new List<string>();
            var root = JsonAccess.Object(JsonAccess.ParseFile(path, out readErrors, out text));
            Errors.AddRange(readErrors);
            if (root == null)
            {
                return;
            }

            var file = System.IO.Path.GetFileName(path);
            if (string.IsNullOrEmpty(Status))
            {
                Status = JsonAccess.String(root, "status", "");
            }

            Snapshot = JsonAccess.String(root, "snapshot", "");
            if (!string.Equals(Snapshot, LabPaths.ItemDataSnapshot, StringComparison.Ordinal))
            {
                Errors.Add(file + ": snapshot '" + Snapshot + "' must be " + LabPaths.ItemDataSnapshot);
            }

            Decisions.AddRange(JsonAccess.Strings(root, "decisions"));
            LootIds.AddRange(JsonAccess.Strings(root, "lootIds"));

            var aliases = JsonAccess.Object(Value(root, "lootIdAliases"));
            if (aliases != null)
            {
                foreach (var pair in aliases)
                {
                    var target = pair.Value as string;
                    if (string.IsNullOrEmpty(target))
                    {
                        Errors.Add(file + ": lootIdAliases." + pair.Key + " target must be a non-empty string");
                        continue;
                    }

                    LootIdAliases[pair.Key] = target;
                }
            }

            var items = JsonAccess.Array(Value(root, "items"));
            if (items == null || items.Count == 0)
            {
                Errors.Add(file + ": missing or empty 'items' array");
                return;
            }

            for (var i = 0; i < items.Count; i++)
            {
                var item = ReadItem(JsonAccess.Object(items[i]), i, file, Errors);
                if (item == null)
                {
                    continue;
                }

                if (_byId.ContainsKey(item.ItemId))
                {
                    Errors.Add(file + ": duplicate itemId '" + item.ItemId + "'");
                    continue;
                }

                _byId[item.ItemId] = item;
                Items.Add(item);
            }
        }

        private static CraftingItem ReadItem(Dictionary<string, object> entry, int index, string file, List<string> errors)
        {
            if (entry == null)
            {
                errors.Add(file + ": items[" + index + "] must be an object");
                return null;
            }

            var item = new CraftingItem
            {
                Folder = JsonAccess.String(entry, "folder", ItemFolders.Materials),
                ItemId = JsonAccess.String(entry, "itemId", ""),
                DisplayName = JsonAccess.String(entry, "displayName", ""),
                Description = JsonAccess.String(entry, "description", ""),
                ItemType = JsonAccess.Int(entry, "itemType", -1),
                Weight = (float)JsonAccess.Number(entry, "weight", -1),
                VolumeL = (float)JsonAccess.Number(entry, "volumeL", -1),
                Stackable = Bool(entry, "stackable", false),
                MaxStack = JsonAccess.Int(entry, "maxStack", -1),
                EconomyValue = JsonAccess.Int(entry, "economyValue", -1),
                Rarity = JsonAccess.String(entry, "rarity", ""),
                Tags = JsonAccess.Strings(entry, "tags"),
                HasInventoryIcon = Value(entry, "inventoryIcon") != null,
                HealAmount = (float)JsonAccess.Number(entry, "healAmount", -1),
                MealQuality = (float)JsonAccess.Number(entry, "mealQuality", -1),
                MaxDurability = JsonAccess.Int(entry, "maxDurability", -1),
                ToolTier = JsonAccess.Int(entry, "toolTier", -1),
                CarryBonusKg = (float)JsonAccess.Number(entry, "carryBonusKg", -1),
                RecipeBaseName = JsonAccess.String(entry, "recipeBaseName", ""),
                EquipSlotHint = JsonAccess.String(entry, "equipSlotHint", "")
            };

            var sources = JsonAccess.Object(Value(entry, "sources"));
            item.WeightSource = JsonAccess.String(sources, "weight", "");
            item.VolumeSource = JsonAccess.String(sources, "volumeL", "");
            item.MaxStackSource = JsonAccess.String(sources, "maxStack", "");
            item.ValueSource = JsonAccess.String(sources, "economyValue", "");
            item.MaxDurabilitySource = JsonAccess.String(sources, "maxDurability", "");
            item.HealAmountSource = JsonAccess.String(sources, "healAmount", "");
            ValidateItem(item, file, errors);
            return item;
        }

        private static void ValidateItem(CraftingItem item, string file, List<string> errors)
        {
            var folder = ItemFolders.For(item.Folder);
            if (folder == null)
            {
                errors.Add(file + ": item '" + item.ItemId + "' has unknown folder '" + item.Folder + "'");
                return;
            }

            item.Folder = folder.Name;
            var prefix = string.IsNullOrEmpty(item.ItemId) ? file + ": a row is missing itemId" : item.ItemId;
            if (string.IsNullOrEmpty(item.ItemId))
            {
                errors.Add(prefix);
                return;
            }

            if (item.ItemId.StartsWith("generic_", StringComparison.Ordinal))
            {
                errors.Add(prefix + ": generic_* ids are explicitly not authored");
            }

            if (string.IsNullOrEmpty(item.DisplayName) || HasUnsafeYaml(item.DisplayName))
            {
                errors.Add(prefix + ": displayName is empty or would need YAML quoting");
            }

            if (string.IsNullOrEmpty(item.Description) || HasUnsafeYaml(item.Description))
            {
                errors.Add(prefix + ": description is empty or would need YAML quoting");
            }

            if (item.HasInventoryIcon)
            {
                errors.Add(prefix + ": inventoryIcon must stay null (placeholder until art exists)");
            }

            if (item.MealQuality != 1)
            {
                errors.Add(prefix + ": mealQuality must be 1");
            }

            if (item.CarryBonusKg != 0)
            {
                errors.Add(prefix + ": carryBonusKg must be 0");
            }

            if (!string.IsNullOrEmpty(item.RecipeBaseName))
            {
                errors.Add(prefix + ": recipeBaseName must be empty");
            }

            if (!string.Equals(item.EquipSlotHint, "None", StringComparison.Ordinal))
            {
                errors.Add(prefix + ": equipSlotHint must be None (not equippable in v1)");
            }

            if (!IsRarity(item.Rarity))
            {
                errors.Add(prefix + ": rarity must be Common or Uncommon (got '" + item.Rarity + "')");
            }

            for (var i = 0; i < item.Tags.Count; i++)
            {
                if (string.IsNullOrEmpty(item.Tags[i]) || item.Tags[i].IndexOf('#') >= 0)
                {
                    errors.Add(prefix + ": tag '" + item.Tags[i] + "' must be bare (no '#')");
                }
            }

            ValidateFolderRules(item, folder.Name, prefix, errors);
            ValidateSources(item, prefix, errors);
        }

        private static void ValidateFolderRules(
            CraftingItem item, string folder, string prefix, List<string> errors)
        {
            if (folder == ItemFolders.Materials)
            {
                RequirePrefix(item, "mat_", prefix, errors);
                RequireItemType(item, 6, "ItemType.Material", prefix, errors);
                RequireStackable(item, true, prefix, errors);
                RequireTag(item, "material", prefix, errors);
                RequireFirstTag(item, "material", prefix, errors);
                RequireZero(item.MaxDurability, "maxDurability", prefix, errors);
                RequireZero(item.ToolTier, "toolTier", prefix, errors);
                RequireHeal(item, false, prefix, errors);
                return;
            }

            if (folder == ItemFolders.Tools)
            {
                RequirePrefix(item, "tool_", prefix, errors);
                RequireItemType(item, 0, "ItemType.Generic", prefix, errors);
                RequireStackable(item, false, prefix, errors);
                RequireTag(item, "tool", prefix, errors);
                if (item.MaxStack != 1)
                {
                    errors.Add(prefix + ": tools are non-stackable, maxStack must be 1");
                }

                if (item.MaxDurability <= 0)
                {
                    errors.Add(prefix + ": tools need maxDurability > 0 (uses)");
                }

                if (item.ToolTier < 0)
                {
                    errors.Add(prefix + ": tools need toolTier >= 0 (0 = improvised)");
                }

                RequireHeal(item, false, prefix, errors);
                return;
            }
            if (folder == ItemFolders.Traps)
            {
                ValidateTraps(item, prefix, errors);
                return;
            }

            RequirePrefix(item, "med_", prefix, errors);
            RequireItemType(item, 3, "ItemType.Medical", prefix, errors);
            RequireStackable(item, true, prefix, errors);
            RequireTag(item, "medical", prefix, errors);
            RequireTag(item, "consumable", prefix, errors);
            RequireZero(item.MaxDurability, "maxDurability", prefix, errors);
            RequireZero(item.ToolTier, "toolTier", prefix, errors);
            if (!(item.HealAmount > 0f))
            {
                errors.Add(prefix + ": medical consumables need healAmount > 0");
            }
        }

        private static void ValidateSources(CraftingItem item, string prefix, List<string> errors)
        {
            ValidateSource(prefix, "weight", item.WeightSource, errors);
            ValidateSource(prefix, "volumeL", item.VolumeSource, errors);
            ValidateSource(prefix, "maxStack", item.MaxStackSource, errors);
            ValidateSource(prefix, "economyValue", item.ValueSource, errors);
            ValidateOptionalSource(prefix, "maxDurability", item.MaxDurability, item.MaxDurabilitySource, errors);
            ValidateOptionalSource(prefix, "healAmount", item.HealAmount, item.HealAmountSource, errors);

            if (item.ValueSource == "money" && item.EconomyValue < 0)
            {
                errors.Add(prefix + ": money-sourced economyValue is missing");
            }
        }

        private static void RequirePrefix(CraftingItem item, string prefix, string label, List<string> errors)
        {
            if (!item.ItemId.StartsWith(prefix, StringComparison.Ordinal))
            {
                errors.Add(label + ": itemId must start with " + prefix);
            }
        }

        private static void RequireItemType(CraftingItem item, int expected, string label, string prefix, List<string> errors)
        {
            if (item.ItemType != expected)
            {
                errors.Add(prefix + ": itemType must be " + expected + " (" + label + ")");
            }
        }

        private static void RequireStackable(CraftingItem item, bool expected, string prefix, List<string> errors)
        {
            if (item.Stackable != expected)
            {
                errors.Add(prefix + ": stackable must be " + (expected ? "true" : "false"));
            }
        }

        private static void RequireTag(CraftingItem item, string tag, string prefix, List<string> errors)
        {
            for (var i = 0; i < item.Tags.Count; i++)
            {
                if (string.Equals(item.Tags[i], tag, StringComparison.Ordinal))
                {
                    return;
                }
            }

            errors.Add(prefix + ": tags must contain '" + tag + "'");
        }

        private static void RequireFirstTag(CraftingItem item, string tag, string prefix, List<string> errors)
        {
            if (item.Tags.Count == 0 || !string.Equals(item.Tags[0], tag, StringComparison.Ordinal))
            {
                errors.Add(prefix + ": tags must start with '" + tag + "'");
            }
        }

        private static void RequireZero(int value, string field, string prefix, List<string> errors)
        {
            if (value != 0)
            {
                errors.Add(prefix + ": " + field + " must be 0");
            }
        }

        private static void RequireHeal(CraftingItem item, bool expected, string prefix, List<string> errors)
        {
            if (expected ? !(item.HealAmount > 0f) : item.HealAmount != 0f)
            {
                errors.Add(prefix + ": healAmount must be " + (expected ? "> 0" : "0"));
            }
        }

        private static void ValidateOptionalSource(
            string prefix, string field, float value, string source, List<string> errors)
        {
            if (value > 0f)
            {
                if (!string.Equals(source, "crafting-recommended", StringComparison.Ordinal))
                {
                    errors.Add(prefix + ": sources." + field + " must be crafting-recommended when non-zero");
                }

                return;
            }

            if (!string.IsNullOrEmpty(source)
                && !string.Equals(source, "crafting-recommended", StringComparison.Ordinal))
            {
                errors.Add(prefix + ": sources." + field + " must be empty or crafting-recommended when zero");
            }
        }

        private static void ValidateSource(string prefix, string field, string source, List<string> errors)
        {
            if (string.Equals(source, "money", StringComparison.Ordinal)
                || string.Equals(source, "lab-fixture", StringComparison.Ordinal)
                || string.Equals(source, "crafting-recommended", StringComparison.Ordinal))
            {
                return;
            }

            errors.Add(prefix + ": sources." + field + " must be money, lab-fixture or crafting-recommended");
        }

        private static void ValidateLoot(CraftingItemTable table)
        {
            for (var i = 0; i < table.LootIds.Count; i++)
            {
                var lootId = table.LootIds[i];
                if (table._byId.ContainsKey(lootId))
                {
                    continue;
                }

                string target;
                if (table.LootIdAliases.TryGetValue(lootId, out target) && table._byId.ContainsKey(target))
                {
                    continue;
                }

                table.Errors.Add("lootIds: '" + lootId + "' has no authored item and no resolvable alias");
            }
        }

        private static void ValidateLootOrder(CraftingItemTable table)
        {
            if (table.LootIds.Count == 0)
            {
                table.Errors.Add("material-items.json: missing 'lootIds'");
            }

            foreach (var pair in table.LootIdAliases)
            {
                if (!table._byId.ContainsKey(pair.Value))
                {
                    table.Errors.Add("lootIdAliases." + pair.Key + " -> '" + pair.Value + "' is not authored");
                }
            }
        }

        private static bool IsRarity(string rarity)
        {
            return string.Equals(rarity, "Common", StringComparison.Ordinal)
                   || string.Equals(rarity, "Uncommon", StringComparison.Ordinal);
        }

        private static bool HasUnsafeYaml(string value)
        {
            return value.IndexOf(':') >= 0
                   || value.IndexOf('#') >= 0
                   || value.IndexOf('\n') >= 0
                   || value.IndexOf('\r') >= 0;
        }

        private static bool Bool(Dictionary<string, object> obj, string key, bool fallback)
        {
            object raw;
            if (obj == null || !obj.TryGetValue(key, out raw) || !(raw is bool))
            {
                return fallback;
            }

            return (bool)raw;
        }

        private static object Value(Dictionary<string, object> obj, string key)
        {
            object raw;
            return obj != null && obj.TryGetValue(key, out raw) ? raw : null;
        }
    }
}
