using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal sealed class LabData
    {
        private LabData(string root, ItemCatalog catalog, ContainerKindCatalog kinds, LootTableSet tables)
        {
            Root = root;
            Catalog = catalog;
            Kinds = kinds;
            Tables = tables;
        }

        public string Root { get; }
        public ItemCatalog Catalog { get; }
        public ContainerKindCatalog Kinds { get; }
        public LootTableSet Tables { get; }

        /// <summary>
        ///     The authored loot data lives in ONE place, the Unity Resources folder the runtime also
        ///     loads. Only the lab-only item catalog stays under the lab.
        /// </summary>
        private static string SharedDataDir(string repoRoot)
        {
            return Path.Combine(
                repoRoot,
                "Assets",
                "01_Game",
                "06_Inventory",
                "Data",
                "Resources",
                "Inventory");
        }

        public static LabData Load(string repoRoot)
        {
            var dataDir = SharedDataDir(repoRoot);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var catalogFile = Read<CatalogFile>(
                Path.Combine(repoRoot, "tools", "offline-world", "inventory-lab", "data", "catalog.json"),
                options);
            var kindFile = Read<KindFile>(Path.Combine(dataDir, "container_kinds.json"), options);
            var lootFile = Read<LootFile>(Path.Combine(dataDir, "loot_tables.json"), options);
            var catalog = BuildCatalog(catalogFile);
            var kinds = BuildKinds(kindFile);
            var tables = BuildTables(lootFile);
            return new LabData(repoRoot, catalog, kinds, tables);
        }

        private static T Read<T>(string path, JsonSerializerOptions options)
            where T : class
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Inventory lab data file missing", path);
            }

            var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), options);
            if (value == null)
            {
                throw new InvalidDataException("Could not read inventory lab data: " + path);
            }

            return value;
        }

        private static ItemCatalog BuildCatalog(CatalogFile file)
        {
            var defs = new List<ItemDef>();
            foreach (var dto in file.Defs ?? new List<CatalogDefDto>())
            {
                defs.Add(new ItemDef(
                    dto.Id,
                    string.IsNullOrEmpty(dto.DisplayName) ? dto.Id : dto.DisplayName,
                    ParseCategory(dto.Category),
                    dto.Tags ?? Array.Empty<string>(),
                    dto.WeightKg,
                    dto.VolumeL,
                    dto.Stackable,
                    dto.MaxStack < 1 ? 1 : dto.MaxStack,
                    dto.MaxDurability,
                    dto.ToolTier,
                    dto.EconomyValue,
                    dto.WardrobeSlot,
                    dto.RecipeBaseName,
                    dto.CarryBonusKg,
                    ParseHint(dto.EquipSlotHint)));
            }

            var catalog = new ItemCatalog(defs);
            var problems = catalog.Validate();
            if (problems.Count > 0)
            {
                throw new InvalidDataException("Catalog invalid: " + string.Join("; ", problems));
            }

            return catalog;
        }

        private static ContainerKindCatalog BuildKinds(KindFile file)
        {
            var defs = new List<ContainerKindDef>();
            foreach (var dto in file.Kinds ?? new List<KindDto>())
            {
                defs.Add(new ContainerKindDef(
                    ParseKind(dto.Kind),
                    dto.VolumeL,
                    dto.BaseSearchSeconds,
                    dto.NoiseRadiusM,
                    dto.DefaultLootTable,
                    dto.FilterTags ?? Array.Empty<string>()));
            }

            var kinds = new ContainerKindCatalog(defs);
            var problems = kinds.Validate();
            if (problems.Count > 0)
            {
                throw new InvalidDataException("Container kinds invalid: " + string.Join("; ", problems));
            }

            return kinds;
        }

        private static LootTableSet BuildTables(LootFile file)
        {
            var tables = new List<LootTableDef>();
            var globals = BuildModifiers(file.StageModifiers);
            foreach (var dto in file.Tables ?? new List<TableDto>())
            {
                var modifiers = new List<LootRuleModifier>();
                AddModifiers(modifiers, dto.Modifiers);
                modifiers.AddRange(globals);
                tables.Add(new LootTableDef(
                    dto.Id,
                    BuildEntries(dto.Entries),
                    modifiers,
                    dto.Rolls,
                    dto.Version,
                    ParseKind(dto.Kind),
                    dto.RoomType,
                    dto.ArchetypeKey));
            }

            if (tables.Count == 0)
            {
                throw new InvalidDataException("No loot tables were loaded.");
            }

            return new LootTableSet(tables);
        }

        private static List<LootEntry> BuildEntries(List<EntryDto> dtos)
        {
            var entries = new List<LootEntry>();
            foreach (var dto in dtos ?? new List<EntryDto>())
            {
                entries.Add(new LootEntry(
                    dto.DefId,
                    dto.Tag,
                    dto.Weight,
                    dto.MinQty,
                    dto.MaxQty,
                    dto.Chance,
                    ParseQuality(dto.MinQuality),
                    ParseQuality(dto.MaxQuality)));
            }

            return entries;
        }

        private static List<LootRuleModifier> BuildModifiers(List<ModifierDto> dtos)
        {
            var modifiers = new List<LootRuleModifier>();
            AddModifiers(modifiers, dtos);
            return modifiers;
        }

        private static void AddModifiers(List<LootRuleModifier> target, List<ModifierDto> dtos)
        {
            foreach (var dto in dtos ?? new List<ModifierDto>())
            {
                ItemCategory? category = null;
                if (!string.IsNullOrEmpty(dto.Category))
                {
                    category = ParseCategory(dto.Category);
                }

                target.Add(new LootRuleModifier(
                    ParseStage(dto.Stage),
                    category,
                    dto.Tag,
                    dto.Quantity,
                    dto.Chance,
                    dto.QualityShift));
            }
        }

        private static ContainerKind ParseKind(string value)
        {
            if (!string.IsNullOrEmpty(value) &&
                Enum.TryParse<ContainerKind>(value, true, out var kind))
            {
                return kind;
            }

            return ContainerKind.None;
        }

        private static ItemCategory ParseCategory(string value)
        {
            if (!string.IsNullOrEmpty(value) &&
                Enum.TryParse<ItemCategory>(value, true, out var category))
            {
                return category;
            }

            return ItemCategory.Generic;
        }

        private static ItemQuality ParseQuality(string value)
        {
            if (!string.IsNullOrEmpty(value) &&
                Enum.TryParse<ItemQuality>(value, true, out var quality))
            {
                return quality;
            }

            return ItemQuality.Common;
        }

        private static EquipSlotHint ParseHint(string value)
        {
            if (!string.IsNullOrEmpty(value) &&
                Enum.TryParse<EquipSlotHint>(value, true, out var hint))
            {
                return hint;
            }

            return EquipSlotHint.None;
        }

        private static OutbreakStage ParseStage(string value)
        {
            if (!string.IsNullOrEmpty(value) &&
                Enum.TryParse<OutbreakStage>(value, true, out var stage))
            {
                return stage;
            }

            return OutbreakStage.PreOutbreak;
        }

        internal static string Format(float value)
        {
            return value.ToString("F3", CultureInfo.InvariantCulture);
        }

        private sealed class CatalogFile
        {
            public List<CatalogDefDto> Defs { get; set; }
        }

        private sealed class CatalogDefDto
        {
            public string Id { get; set; }
            public string DisplayName { get; set; }
            public string Category { get; set; }
            public string[] Tags { get; set; }
            public float WeightKg { get; set; }
            public float VolumeL { get; set; }
            public bool Stackable { get; set; }
            public int MaxStack { get; set; } = 1;
            public int MaxDurability { get; set; }
            public int ToolTier { get; set; }
            public int EconomyValue { get; set; }
            public string WardrobeSlot { get; set; }
            public string RecipeBaseName { get; set; }
            public float CarryBonusKg { get; set; }
            public string EquipSlotHint { get; set; }
        }

        private sealed class KindFile
        {
            public List<KindDto> Kinds { get; set; }
        }

        private sealed class KindDto
        {
            public string Kind { get; set; }
            public float VolumeL { get; set; }
            public float BaseSearchSeconds { get; set; }
            public float NoiseRadiusM { get; set; }
            public string DefaultLootTable { get; set; }
            public string[] FilterTags { get; set; }
        }

        private sealed class LootFile
        {
            public List<ModifierDto> StageModifiers { get; set; }
            public List<TableDto> Tables { get; set; }
        }

        private sealed class TableDto
        {
            public string Id { get; set; }
            public string Kind { get; set; }
            public string RoomType { get; set; }
            public string ArchetypeKey { get; set; }
            public int Rolls { get; set; } = 1;
            public int Version { get; set; } = 1;
            public List<EntryDto> Entries { get; set; }
            public List<ModifierDto> Modifiers { get; set; }
        }

        private sealed class EntryDto
        {
            public string DefId { get; set; }
            public string Tag { get; set; }
            public int Weight { get; set; } = 1;
            public int MinQty { get; set; } = 1;
            public int MaxQty { get; set; } = 1;
            public float Chance { get; set; } = 1f;
            public string MinQuality { get; set; }
            public string MaxQuality { get; set; }
        }

        private sealed class ModifierDto
        {
            public string Stage { get; set; }
            public string Category { get; set; }
            public string Tag { get; set; }
            public float Quantity { get; set; } = 1f;
            public float Chance { get; set; } = 1f;
            public int QualityShift { get; set; }
        }
    }
}
