using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    /// v1 to v2 migration. The old format has parallel item/qty lists and int equipment slots, and
    /// no instance ids, so every migrated instance gets a fresh id. Unknown def ids and unusable
    /// slots are skipped and counted; migration never throws for bad content.
    /// </summary>
    public static class InventorySaveMigration
    {
        public static UnitInventorySaveData FromV1(
            InventorySaveDataV1 legacy,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids)
        {
            return FromV1(string.Empty, legacy, null, catalog, ids, out _);
        }

        public static UnitInventorySaveData FromV1(
            string unitSaveId,
            InventorySaveDataV1 legacy,
            IReadOnlyList<EquipmentSaveDataV1> equipment,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids)
        {
            return FromV1(unitSaveId, legacy, equipment, catalog, ids, out _);
        }

        public static UnitInventorySaveData FromV1(
            string unitSaveId,
            InventorySaveDataV1 legacy,
            IReadOnlyList<EquipmentSaveDataV1> equipment,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            out int skipped)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            if (ids == null)
            {
                throw new ArgumentNullException(nameof(ids));
            }

            skipped = 0;
            var bag = new List<ItemInstanceSaveDataV2>();
            AddBag(legacy, bag, catalog, ids, ref skipped);
            var equipped = new List<EquippedSaveData>();
            AddEquipment(equipment, bag, equipped, catalog, ids, ref skipped);
            return new UnitInventorySaveData
            {
                unitSaveId = unitSaveId ?? string.Empty,
                bag = bag.ToArray(),
                equipped = equipped.ToArray(),
                activeSlot = 0
            };
        }

        public static ContainerSaveData ContainerFromV1(
            LootContainerSaveDataV1 legacy,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids)
        {
            return ContainerFromV1(legacy, catalog, ids, out _);
        }

        /// <summary>
        /// A v1 container that was never generated and holds nothing is untouched, so it migrates
        /// to null (nothing written) instead of the old "generated, empty" data-loss bug.
        /// </summary>
        public static ContainerSaveData ContainerFromV1(
            LootContainerSaveDataV1 legacy,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            out int skipped)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            if (ids == null)
            {
                throw new ArgumentNullException(nameof(ids));
            }

            skipped = 0;
            if (legacy == null || string.IsNullOrEmpty(legacy.containerId))
            {
                return null;
            }

            var hasItems = legacy.itemIds != null && legacy.itemIds.Count > 0;
            if (!legacy.lootGenerated && !hasItems)
            {
                return null;
            }

            var items = new List<ItemInstanceSaveDataV2>();
            if (hasItems)
            {
                AddParallel(legacy.itemIds, legacy.quantities, items, catalog, ids, ref skipped);
            }

            var position = legacy.position ?? new V1Position();
            return new ContainerSaveData
            {
                containerId = legacy.containerId,
                kind = (int)ContainerKind.None,
                ownerKind = (int)OwnerKind.None,
                ownerKey = string.Empty,
                ownerPersonId = 0,
                x = position.x,
                y = position.y,
                z = position.z,
                baseId = 0,
                hasGeneration = legacy.lootGenerated,
                generationSeed = 0UL,
                generationStage = (int)OutbreakStage.PreOutbreak,
                generationWealthTier = 0,
                generationTableId = string.Empty,
                generationTableVersion = 0,
                items = items.ToArray()
            };
        }

        /// <summary>
        /// Old EquipmentSlot int to new <see cref="EquipSlot"/>. Old Back (6) is split by the
        /// item's authored hint: straps/harness to Shoulders, anything else (backpacks) to Cape.
        /// </summary>
        public static EquipSlot MapLegacySlot(int legacySlot, ItemDef def)
        {
            switch (legacySlot)
            {
                case 0:
                    return EquipSlot.Primary;
                case 1:
                    return EquipSlot.Secondary;
                case 2:
                    return EquipSlot.Helmet;
                case 3:
                    return EquipSlot.Chest;
                case 4:
                    return EquipSlot.Tool;
                case 5:
                    return EquipSlot.Helmet;
                case 6:
                    return LegacyBackSlot(def);
                case 7:
                    return EquipSlot.Legs;
                case 8:
                    return EquipSlot.Feet;
                case 9:
                    return EquipSlot.Holster;
                default:
                    return EquipSlot.None;
            }
        }

        private static EquipSlot LegacyBackSlot(ItemDef def)
        {
            if (def != null &&
                EquipSlots.TryParse(def.WardrobeSlot, out var wardrobe) &&
                wardrobe == EquipSlot.Shoulders)
            {
                return EquipSlot.Shoulders;
            }

            return EquipSlot.Cape;
        }

        private static void AddBag(
            InventorySaveDataV1 legacy,
            List<ItemInstanceSaveDataV2> bag,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            ref int skipped)
        {
            if (legacy == null)
            {
                return;
            }

            if (legacy.itemInstances != null && legacy.itemInstances.Count > 0)
            {
                AddInstances(legacy.itemInstances, bag, catalog, ids, ref skipped);
                return;
            }

            AddParallel(legacy.itemIds, legacy.quantities, bag, catalog, ids, ref skipped);
        }

        private static void AddInstances(
            List<ItemInstanceSaveDataV1> instances,
            List<ItemInstanceSaveDataV2> bag,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            ref int skipped)
        {
            for (var i = 0; i < instances.Count; i++)
            {
                var instance = instances[i];
                if (instance == null)
                {
                    skipped++;
                    continue;
                }

                var condition = instance.durability > 0f ? instance.durability : 1f;
                AddStack(instance.itemId, instance.quantity, condition, bag, catalog, ids, ref skipped);
            }
        }

        private static void AddParallel(
            List<string> itemIds,
            List<int> quantities,
            List<ItemInstanceSaveDataV2> bag,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            ref int skipped)
        {
            if (itemIds == null)
            {
                return;
            }

            for (var i = 0; i < itemIds.Count; i++)
            {
                var quantity = quantities != null && i < quantities.Count ? quantities[i] : 1;
                AddStack(itemIds[i], quantity, 1f, bag, catalog, ids, ref skipped);
            }
        }

        private static void AddStack(
            string defId,
            int quantity,
            float condition,
            List<ItemInstanceSaveDataV2> bag,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            ref int skipped)
        {
            if (string.IsNullOrEmpty(defId) || !catalog.TryGet(defId, out var def))
            {
                skipped++;
                return;
            }

            bag.Add(new ItemInstanceSaveDataV2
            {
                id = ids.Allocate(),
                defId = def.Id,
                qty = quantity < 1 ? 1 : quantity,
                quality = (byte)ItemQuality.Common,
                condition = condition,
                maxCondition = 1f,
                loadedRounds = 0,
                stolenFrom = 0L,
                flags = 0
            });
        }

        private static void AddEquipment(
            IReadOnlyList<EquipmentSaveDataV1> equipment,
            List<ItemInstanceSaveDataV2> bag,
            List<EquippedSaveData> equipped,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            ref int skipped)
        {
            if (equipment == null)
            {
                return;
            }

            for (var i = 0; i < equipment.Count; i++)
            {
                var entry = equipment[i];
                if (entry == null || string.IsNullOrEmpty(entry.itemId) ||
                    !catalog.TryGet(entry.itemId, out var def))
                {
                    skipped++;
                    continue;
                }

                var slot = MapLegacySlot(entry.slot, def);
                if (slot == EquipSlot.None)
                {
                    skipped++;
                    continue;
                }

                var item = TakeFromBag(bag, def.Id, ids) ?? NewLegacyItem(def.Id, ids);
                equipped.Add(new EquippedSaveData { slot = (int)slot, item = item });
            }
        }

        /// <summary>
        /// v1 kept an equipped item in the inventory too. Take one matching bag entry so the
        /// migration does not duplicate it; a larger stack is decremented instead of moved.
        /// </summary>
        private static ItemInstanceSaveDataV2 TakeFromBag(
            List<ItemInstanceSaveDataV2> bag,
            string defId,
            ItemInstanceIdAllocator ids)
        {
            for (var i = 0; i < bag.Count; i++)
            {
                var candidate = bag[i];
                if (!string.Equals(candidate.defId, defId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (candidate.qty <= 1)
                {
                    bag.RemoveAt(i);
                    return candidate;
                }

                candidate.qty--;
                return NewLegacyItem(defId, ids);
            }

            return null;
        }

        private static ItemInstanceSaveDataV2 NewLegacyItem(string defId, ItemInstanceIdAllocator ids)
        {
            return new ItemInstanceSaveDataV2
            {
                id = ids.Allocate(),
                defId = defId,
                qty = 1,
                quality = (byte)ItemQuality.Common,
                condition = 1f,
                maxCondition = 1f,
                loadedRounds = 0,
                stolenFrom = 0L,
                flags = 0
            };
        }
    }
}
