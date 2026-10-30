using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Inventory
{
    /// <summary>
    ///     The ONE authored loot data source. The same JSON files the offline lab reads live in
    ///     <c>Assets/01_Game/06_Inventory/Data/Resources/Inventory</c>; this loads them as Unity
    ///     TextAssets and builds the core <see cref="ContainerKindCatalog" /> and
    ///     <see cref="LootTableSet" /> that <see cref="InventoryWorld" /> installs.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Loot entries are validated against the REAL runtime item catalog
    ///     (<see cref="ItemCatalogProvider" /> through <see cref="InventoryRuntime.Catalog" />). An entry
    ///     whose <c>defId</c> the catalog does not know is DROPPED, because a kept unknown id would
    ///     consume a weighted roll and then produce nothing. The drop is reported in one line with the
    ///     count and the first ten ids.
    ///     </para>
    ///     <para>
    ///     Loading is idempotent and only happens once per process. <see cref="InventoryWorldDriver" />
    ///     calls <see cref="EnsureInstalled" /> at boot; nothing loads per frame and nothing allocates
    ///     after installation.
    ///     </para>
    /// </remarks>
    public static class InventoryLootData
    {
        public const string ContainerKindsResource = "Inventory/container_kinds";
        public const string LootTablesResource = "Inventory/loot_tables";

        private const int MaxLoggedIds = 10;

        private static bool _installed;
        private static bool _failed;

        /// <summary>True once the authored tables were built and installed into <see cref="InventoryWorld" />.</summary>
        public static bool IsInstalled { get { return _installed; } }

        /// <summary>
        ///     Idempotent boot install. A missing/broken TextAsset is logged once and leaves the world on
        ///     its empty table set instead of throwing during boot.
        /// </summary>
        public static bool EnsureInstalled()
        {
            if (_installed)
            {
                return true;
            }

            if (_failed)
            {
                return false;
            }

            if (!TryLoad(InventoryRuntime.Catalog, out var kinds, out var tables, out var report))
            {
                _failed = true;
                return false;
            }

            InventoryWorld.InstallLootAssets(kinds, tables);
            _installed = true;
            LogInstalled(kinds, tables, report);
            return true;
        }

        /// <summary>
        ///     Loads and validates the authored data without installing it. Public so an editor test or a
        ///     probe can ask "what would boot install?" against an explicit catalog.
        /// </summary>
        public static bool TryLoad(
            ItemCatalog catalog,
            out ContainerKindCatalog kinds,
            out LootTableSet tables,
            out LootDataLoadReport report)
        {
            kinds = null;
            tables = null;
            report = default;
            if (catalog == null)
            {
                Debug.LogError("[InventoryLootData] No item catalog is available; loot data cannot be validated.");
                return false;
            }

            if (!TryRead(ContainerKindsResource, out LootKindFileDto kindFile) ||
                !TryRead(LootTablesResource, out LootTableFileDto lootFile))
            {
                return false;
            }

            if (!TryBuildKinds(kindFile, out kinds) || !TryBuildTables(lootFile, catalog, out tables, out report))
            {
                kinds = null;
                tables = null;
                return false;
            }

            return true;
        }

        /// <summary>Test hook: forgets the install so the next call reloads the Resources assets.</summary>
        public static void ResetForTests()
        {
            _installed = false;
            _failed = false;
        }

        private static bool TryBuildKinds(LootKindFileDto file, out ContainerKindCatalog kinds)
        {
            var defs = new List<ContainerKindDef>(file.kinds == null ? 0 : file.kinds.Length);
            var rows = file.kinds ?? Array.Empty<LootKindDto>();
            for (var i = 0; i < rows.Length; i++)
            {
                var dto = rows[i];
                if (dto == null)
                {
                    continue;
                }

                defs.Add(new ContainerKindDef(
                    ParseKind(dto.kind),
                    dto.volumeL,
                    dto.baseSearchSeconds,
                    dto.noiseRadiusM,
                    dto.defaultLootTable,
                    dto.filterTags ?? Array.Empty<string>()));
            }

            kinds = new ContainerKindCatalog(defs);
            var problems = kinds.Validate();
            if (problems.Count == 0)
            {
                return true;
            }

            for (var i = 0; i < problems.Count; i++)
            {
                Debug.LogError("[InventoryLootData] " + problems[i]);
            }

            return false;
        }

        private static bool TryBuildTables(
            LootTableFileDto file,
            ItemCatalog catalog,
            out LootTableSet tables,
            out LootDataLoadReport report)
        {
            tables = null;
            report = default;
            var globals = BuildModifiers(file.stageModifiers);
            var dropped = new DroppedEntryCollector(MaxLoggedIds);
            var defs = new List<LootTableDef>(file.tables == null ? 0 : file.tables.Length);
            var rows = file.tables ?? Array.Empty<LootTableDto>();
            for (var i = 0; i < rows.Length; i++)
            {
                var dto = rows[i];
                if (dto == null)
                {
                    continue;
                }

                var modifiers = new List<LootRuleModifier>();
                AddModifiers(modifiers, dto.modifiers);
                modifiers.AddRange(globals);
                defs.Add(new LootTableDef(
                    dto.id,
                    BuildEntries(dto.entries, catalog, dropped),
                    modifiers,
                    dto.rolls,
                    dto.version,
                    ParseKind(dto.kind),
                    dto.roomType,
                    dto.archetypeKey));
            }

            if (defs.Count == 0)
            {
                Debug.LogError("[InventoryLootData] No loot tables were loaded from " + LootTablesResource + ".");
                return false;
            }

            tables = new LootTableSet(defs);
            report = new LootDataLoadReport(dropped.Count, dropped.FirstIds.ToArray());
            return true;
        }

        private static List<LootEntry> BuildEntries(
            LootEntryDto[] rows,
            ItemCatalog catalog,
            DroppedEntryCollector dropped)
        {
            var entries = new List<LootEntry>(rows == null ? 0 : rows.Length);
            if (rows == null)
            {
                return entries;
            }

            for (var i = 0; i < rows.Length; i++)
            {
                var dto = rows[i];
                if (dto == null)
                {
                    continue;
                }

                if (!IsKnownDefId(dto.defId, catalog))
                {
                    dropped.Add(dto.defId);
                    continue;
                }

                entries.Add(new LootEntry(
                    dto.defId,
                    dto.tag,
                    dto.weight,
                    dto.minQty,
                    dto.maxQty,
                    dto.chance,
                    ParseQuality(dto.minQuality),
                    ParseQuality(dto.maxQuality)));
            }

            return entries;
        }

        private static bool IsKnownDefId(string defId, ItemCatalog catalog)
        {
            // A tag-only entry has no defId to resolve: it is valid and resolves through ItemCatalog.ByTag.
            if (string.IsNullOrEmpty(defId))
            {
                return true;
            }

            return catalog.TryGet(defId, out _);
        }

        private static List<LootRuleModifier> BuildModifiers(LootModifierDto[] rows)
        {
            var modifiers = new List<LootRuleModifier>();
            AddModifiers(modifiers, rows);
            return modifiers;
        }

        private static void AddModifiers(List<LootRuleModifier> target, LootModifierDto[] rows)
        {
            if (rows == null)
            {
                return;
            }

            for (var i = 0; i < rows.Length; i++)
            {
                var dto = rows[i];
                if (dto == null)
                {
                    continue;
                }

                ItemCategory? category = null;
                if (!string.IsNullOrEmpty(dto.category))
                {
                    category = ParseCategory(dto.category);
                }

                target.Add(new LootRuleModifier(
                    ParseStage(dto.stage),
                    category,
                    dto.tag,
                    dto.quantity,
                    dto.chance,
                    dto.qualityShift));
            }
        }

        private static bool TryRead<T>(string resource, out T value)
            where T : class
        {
            value = null;
            var asset = Resources.Load<TextAsset>(resource);
            if (asset == null)
            {
                Debug.LogError("[InventoryLootData] Missing TextAsset Resources/" + resource + ".");
                return false;
            }

            try
            {
                value = JsonUtility.FromJson<T>(asset.text);
            }
            catch (Exception exception)
            {
                Debug.LogError("[InventoryLootData] Could not parse Resources/" + resource + ": " + exception.Message);
                return false;
            }

            if (value != null)
            {
                return true;
            }

            Debug.LogError("[InventoryLootData] Resources/" + resource + " parsed to null.");
            return false;
        }

        private static void LogInstalled(ContainerKindCatalog kinds, LootTableSet tables, LootDataLoadReport report)
        {
            var line = "[InventoryLootData] Installed " + kinds.All.Count + " kind(s) and " + tables.Count +
                       " loot table(s); dropped " + report.DroppedEntries +
                       " loot entr(y/ies) with unknown defId(s)";
            if (report.DroppedEntries > 0)
            {
                var ids = report.FirstDroppedIds;
                line += " (first " + ids.Count + "): ";
                for (var i = 0; i < ids.Count; i++)
                {
                    if (i > 0)
                    {
                        line += ", ";
                    }

                    line += ids[i];
                }
            }

            if (report.DroppedEntries > 0)
            {
                Debug.LogWarning(line);
            }
            else
            {
                Debug.Log(line);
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

        private static OutbreakStage ParseStage(string value)
        {
            if (!string.IsNullOrEmpty(value) &&
                Enum.TryParse<OutbreakStage>(value, true, out var stage))
            {
                return stage;
            }

            return OutbreakStage.PreOutbreak;
        }

        /// <summary>Counts dropped rows and remembers the first ten DISTINCT unknown ids.</summary>
        private sealed class DroppedEntryCollector
        {
            private readonly int _limit;
            private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);

            public DroppedEntryCollector(int limit)
            {
                _limit = limit;
            }

            public int Count { get; private set; }

            public List<string> FirstIds { get; } = new List<string>();

            public void Add(string defId)
            {
                Count++;
                var id = string.IsNullOrEmpty(defId) ? "<empty>" : defId;
                if (FirstIds.Count >= _limit || !_seen.Add(id))
                {
                    return;
                }

                FirstIds.Add(id);
            }
        }
    }
}
