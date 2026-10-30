using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    internal static class InventoryFixtures
    {
        public const string Generic = "mat_cloth";
        public const string Food = "food_can";
        public const string Vitamin = "med_vitamins";
        public const string Bandage = "bandage";
        public const string Knife = "tool_knife";
        public const string Sword = "sword";
        public const string Blade120 = "blade_120";
        public const string Ammo = "ammo_9mm";
        public const string Wood = "mat_plank";
        public const string Dirt = "mat_dirt";
        public const string Cash = "currency_cash";
        public const string Backpack = "backpack";
        public const string Straps = "backpack_straps";
        public const string HeavyPlate = "heavy_plate";
        public const string Bulky = "bulky_1kg";
        public const string Dense = "dense_1kg";

        public static ItemCatalog BuildCatalog()
        {
            var defs = new List<ItemDef>
            {
                Def(Generic, ItemCategory.Generic, Tags("junk"), 0.1f, 0.2f, maxStack: 20),
                Def(Food, ItemCategory.Food, Tags("food"), 0.4f, 0.5f, maxStack: 10),
                Def(Vitamin, ItemCategory.Vitamin, Tags("medical"), 0.05f, 0.05f, maxStack: 30),
                Def(Bandage, ItemCategory.Medical, Tags("medical"), 0.1f, 0.3f, maxStack: 10),
                Def(Knife, ItemCategory.Weapon, Tags("weapon"), 0.4f, 0.5f,
                    stackable: false, maxStack: 1, hint: EquipSlotHint.Melee),
                Def(Sword, ItemCategory.Weapon, Tags("weapon"), 1.5f, 1.0f,
                    stackable: false, maxStack: 1, hint: EquipSlotHint.Primary),
                Def(Blade120, ItemCategory.Weapon, Tags("weapon"), 1.0f, 1.0f,
                    stackable: false, maxStack: 1, maxDurability: 120, hint: EquipSlotHint.Melee),
                Def(Ammo, ItemCategory.Ammo, Tags("ammo"), 0.01f, 0.02f, maxStack: 60),
                Def(Wood, ItemCategory.Material, Tags("material"), 1.0f, 2.0f, maxStack: 20),
                Def(Dirt, ItemCategory.Material, Tags("material", "bulk"), 2.0f, 0.1f, maxStack: 100),
                Def(Cash, ItemCategory.Currency, Tags("currency"), 0f, 0f, maxStack: 1000000),
                Def(Backpack, ItemCategory.Generic, Tags("gear"), 1.0f, 5.0f,
                    stackable: false, maxStack: 1, wardrobe: "Cape", recipe: "Backpack",
                    carryBonus: 20f, hint: EquipSlotHint.Garment),
                Def(Straps, ItemCategory.Generic, Tags("gear"), 0.5f, 3.0f,
                    stackable: false, maxStack: 1, wardrobe: "Shoulders",
                    recipe: "Backpack_Straps", hint: EquipSlotHint.Garment),
                Def(HeavyPlate, ItemCategory.Material, Tags("material"), 5.0f, 1.0f,
                    stackable: false, maxStack: 1),
                Def(Bulky, ItemCategory.Material, Tags("material"), 1.0f, 6.0f,
                    stackable: false, maxStack: 1),
                Def(Dense, ItemCategory.Material, Tags("material"), 1.0f, 1.0f,
                    stackable: false, maxStack: 1)
            };
            return new ItemCatalog(defs);
        }

        public static ItemContainer NewWeightBag(
            string id,
            ItemOwner owner,
            Func<float> limitKg,
            ItemInstanceIdAllocator ids,
            ItemCatalog catalog)
        {
            return new ItemContainer(id, owner, new WeightCapacity(limitKg), ids, catalog);
        }

        public static ItemContainer NewVolumeBag(
            string id,
            ItemOwner owner,
            float volumeL,
            string[] filterTags,
            ItemInstanceIdAllocator ids,
            ItemCatalog catalog)
        {
            return new ItemContainer(
                id,
                owner,
                new VolumeCapacity(volumeL, filterTags),
                ids,
                catalog);
        }

        public static ItemContainer NewCompositeBag(
            string id,
            ItemOwner owner,
            Func<float> limitKg,
            float volumeL,
            ItemInstanceIdAllocator ids,
            ItemCatalog catalog)
        {
            var capacity = new CompositeCapacity(
                new WeightCapacity(limitKg),
                new VolumeCapacity(volumeL, Array.Empty<string>()));
            return new ItemContainer(id, owner, capacity, ids, catalog);
        }

        public static ItemStackKey Key(
            string defId,
            ItemQuality quality = ItemQuality.Common,
            long stolen = 0L)
        {
            return new ItemStackKey(defId, (byte)quality, stolen);
        }

        public static void Add(
            ItemContainer bag,
            string defId,
            int quantity,
            ItemQuality quality = ItemQuality.Common,
            long stolen = 0L)
        {
            var key = Key(defId, quality, stolen);
            for (var i = 0; i < quantity; i++)
            {
                if (!bag.TryAdd(key, 1))
                {
                    throw new InvalidOperationException(
                        "Fixture add failed: " + defId + " x" + quantity);
                }
            }
        }

        public static ItemInstance Single(ItemContainer bag, string defId)
        {
            var contents = bag.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (string.Equals(contents[i].DefId, defId, StringComparison.Ordinal))
                {
                    return contents[i];
                }
            }

            throw new InvalidOperationException("Fixture item not found: " + defId);
        }

        private static string[] Tags(params string[] tags)
        {
            return tags;
        }

        private static ItemDef Def(
            string id,
            ItemCategory category,
            string[] tags,
            float weightKg,
            float volumeL,
            bool stackable = true,
            int maxStack = 10,
            int maxDurability = 0,
            int toolTier = 0,
            int economyValue = 1,
            string wardrobe = "",
            string recipe = "",
            float carryBonus = 0f,
            EquipSlotHint hint = EquipSlotHint.None)
        {
            return new ItemDef(
                id,
                id,
                category,
                tags,
                weightKg,
                volumeL,
                stackable,
                maxStack,
                maxDurability,
                toolTier,
                economyValue,
                wardrobe,
                recipe,
                carryBonus,
                hint);
        }
    }
}
