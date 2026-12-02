// GodotLootTableCatalog.cs — Milestone G27 / L17 real Tier-1 Zombera.Inventory ItemCatalog
// augmentation, 9 district-authentic deterministic LootTableDef scavenging tables
// (medical in hospitals/pharmacies, ammo/firearms in police/gun-stores, groceries in markets,
// tools in hardware/houses), interior-prop/building classifiers, and CorpseLootPlanner outfits.

using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public readonly record struct LootContainerSpec(
        ContainerKind Kind, string RoomType, string ArchetypeKey, string DisplayName, bool IsShopOwned);

    public static class GodotLootTableCatalog
    {
        public const int TableCount = 9;

        public static void EnsureLootItemsRegistered(ItemCatalog cat)
        {
            if (cat == null) return;
            Ensure(cat, EconomyIds.CurrencyCash, "Cash", ItemCategory.Currency, 0.001f, true, 100000, 1, "", "", EquipSlotHint.None, "currency");
            // Groceries & food
            Ensure(cat, "canned_food", "Canned Beans", ItemCategory.Food, 0.45f, true, 10, 14, "", "", EquipSlotHint.None, "food", "canned", "grocery");
            Ensure(cat, "water_bottle", "Bottled Water", ItemCategory.Food, 0.50f, true, 8, 10, "", "", EquipSlotHint.None, "food", "water", "grocery");
            Ensure(cat, "energy_bar", "Ration Bar", ItemCategory.Food, 0.15f, true, 12, 12, "", "", EquipSlotHint.None, "food", "snack", "grocery");
            Ensure(cat, "soda_can", "Soda Can", ItemCategory.Food, 0.35f, true, 10, 8, "", "", EquipSlotHint.None, "food", "drink", "grocery");
            Ensure(cat, "pasta_box", "Dry Pasta", ItemCategory.Food, 0.40f, true, 8, 11, "", "", EquipSlotHint.None, "food", "grocery");
            // Medical & pharma
            Ensure(cat, "med_bandage", "Bandage", ItemCategory.Medical, 0.10f, true, 10, 15, "", "", EquipSlotHint.None, "medical", "bandage");
            Ensure(cat, "med_disinfectant", "Antiseptic Wipe", ItemCategory.Medical, 0.12f, true, 10, 22, "", "", EquipSlotHint.None, "medical", "pharma");
            Ensure(cat, "med_splint", "Splint", ItemCategory.Medical, 0.40f, true, 5, 25, "", "", EquipSlotHint.None, "medical", "splint");
            Ensure(cat, "medkit", "Field Medkit", ItemCategory.Medical, 1.10f, true, 3, 95, "", "", EquipSlotHint.None, "medical", "medkit");
            Ensure(cat, "antibiotics", "Antibiotics", ItemCategory.Medical, 0.15f, true, 6, 65, "", "", EquipSlotHint.None, "medical", "pharma");
            Ensure(cat, "painkillers", "Painkillers", ItemCategory.Medical, 0.10f, true, 8, 30, "", "", EquipSlotHint.None, "medical", "pharma");
            // Hardware, tools & materials
            Ensure(cat, "nails", "Box of Nails", ItemCategory.Material, 0.30f, true, 40, 8, "", "", EquipSlotHint.None, "material", "hardware");
            Ensure(cat, "wood_planks", "Timber Planks", ItemCategory.Material, 1.40f, true, 20, 12, "", "", EquipSlotHint.None, "material", "building");
            Ensure(cat, "scrap_metal", "Scrap Metal", ItemCategory.Material, 0.90f, true, 25, 16, "", "", EquipSlotHint.None, "material", "metal");
            Ensure(cat, "duct_tape", "Duct Tape", ItemCategory.Material, 0.22f, true, 10, 18, "", "", EquipSlotHint.Tool, "hardware", "tool");
            Ensure(cat, "hammer", "Claw Hammer", ItemCategory.Weapon, 0.95f, false, 1, 32, "", "", EquipSlotHint.Tool, "tool", "hardware");
            Ensure(cat, "wrench", "Pipe Wrench", ItemCategory.Weapon, 1.35f, false, 1, 38, "", "", EquipSlotHint.Tool, "tool", "hardware");
            Ensure(cat, "fuel_can", "Fuel Canister", ItemCategory.Material, 3.20f, true, 4, 48, "", "", EquipSlotHint.None, "fuel", "mechanic");
            Ensure(cat, "car_repair_kit", "Car Repair Kit", ItemCategory.Material, 2.50f, true, 5, 85, "", "", EquipSlotHint.Tool, "mechanic", "tool");
            Ensure(cat, "battery", "Lithium Battery", ItemCategory.Material, 0.12f, true, 12, 18, "", "", EquipSlotHint.None, "electronics");
            Ensure(cat, "flashlight", "Tactical Flashlight", ItemCategory.Generic, 0.35f, false, 1, 35, "", "", EquipSlotHint.Tool, "tool", "electronics");
            Ensure(cat, "crowbar", "Steel Crowbar", ItemCategory.Weapon, 2.20f, false, 1, 55, "", "", EquipSlotHint.Melee, "weapon", "tool", "hardware");
            Ensure(cat, "weapon_fire_axe", "Fire Axe", ItemCategory.Weapon, 3.10f, false, 1, 110, "", "", EquipSlotHint.Melee, "weapon", "axe", "tool");
            // Police / gun-store firearms & ammunition
            Ensure(cat, "weapon_pistol_9mm", "9mm Service Pistol", ItemCategory.Weapon, 0.95f, false, 1, 145, "", "", EquipSlotHint.Holster, "weapon", "firearm", "pistol");
            Ensure(cat, "weapon_shotgun_12ga", "12ga Pump Shotgun", ItemCategory.Weapon, 3.20f, false, 1, 220, "", "", EquipSlotHint.Primary, "weapon", "firearm", "shotgun");
            Ensure(cat, "weapon_rifle_556", "5.56 Carbine", ItemCategory.Weapon, 3.40f, false, 1, 280, "", "", EquipSlotHint.Primary, "weapon", "firearm", "rifle");
            Ensure(cat, "ammo_9mm", "9mm Rounds", ItemCategory.Ammo, 0.02f, true, 120, 3, "", "", EquipSlotHint.None, "ammo");
            Ensure(cat, "ammo_556", "5.56mm Rounds", ItemCategory.Ammo, 0.025f, true, 120, 5, "", "", EquipSlotHint.None, "ammo");
            Ensure(cat, "ammo_12gauge", "12ga Shells", ItemCategory.Ammo, 0.05f, true, 60, 5, "", "", EquipSlotHint.None, "ammo");
            Ensure(cat, "ammo_762", "7.62mm Rounds", ItemCategory.Ammo, 0.03f, true, 90, 6, "", "", EquipSlotHint.None, "ammo");
            // Garments with WardrobeSlot + RecipeBaseName for CorpseLootPlanner matching.
            Ensure(cat, "jacket_civilian", "Field Jacket", ItemCategory.Generic, 1.20f, false, 1, 45, "Chest", "Jacket_Civilian", EquipSlotHint.Garment, "garment", "clothing");
            Ensure(cat, "jacket_tactical", "Tactical Vest Jacket", ItemCategory.Generic, 2.10f, false, 1, 130, "Chest", "Jacket_Tactical", EquipSlotHint.Garment, "garment", "tactical");
            Ensure(cat, "pants_cargo", "Cargo Trousers", ItemCategory.Generic, 0.85f, false, 1, 40, "Legs", "Pants_Cargo", EquipSlotHint.Garment, "garment", "clothing");
            Ensure(cat, "boots_combat", "Combat Boots", ItemCategory.Generic, 1.35f, false, 1, 65, "Feet", "Boots_Combat", EquipSlotHint.Garment, "garment", "tactical");
        }

        public static LootTableSet BuildLootTableSet()
        {
            var mods = new[]
            {
                new LootRuleModifier(OutbreakStage.Outbreak, ItemCategory.Food, "", 0.85f, 0.92f, 0),
                new LootRuleModifier(OutbreakStage.Collapse, ItemCategory.Food, "", 0.65f, 0.80f, 0),
                new LootRuleModifier(OutbreakStage.Collapse, ItemCategory.Ammo, "", 1.15f, 1.10f, 1)
            };

            return new LootTableSet(new[]
            {
                // Markets / supermarkets / grocery stores -> groceries & hydration
                new LootTableDef("loot_supermarket_shelf", new[]
                {
                    E("canned_food", 36, 1, 3, 0.95f), E("water_bottle", 32, 1, 3, 0.92f),
                    E("pasta_box", 28, 1, 2, 0.90f), E("energy_bar", 26, 1, 4, 0.88f),
                    E("soda_can", 24, 1, 3, 0.86f), E("battery", 10, 1, 2, 0.65f),
                    E(EconomyIds.CurrencyCash, 12, 15, 65, 0.70f)
                }, mods, rolls: 4, version: 2, kind: ContainerKind.Pantry),

                // Hospitals / clinics / pharmacies -> strictly authentic medical supplies
                new LootTableDef("loot_pharmacy_cabinet", new[]
                {
                    E("med_bandage", 34, 1, 3, 0.96f), E("antibiotics", 26, 1, 2, 0.88f, ItemQuality.Good, ItemQuality.Excellent),
                    E("painkillers", 26, 1, 3, 0.90f), E("med_disinfectant", 24, 1, 3, 0.88f),
                    E("medkit", 20, 1, 1, 0.78f, ItemQuality.Good, ItemQuality.Excellent),
                    E("med_splint", 20, 1, 2, 0.82f)
                }, mods, rolls: 4, version: 2, kind: ContainerKind.MedicineCabinet),

                // Hardware stores / workshops / garages -> tools & building supplies
                new LootTableDef("loot_hardware_workshop", new[]
                {
                    E("hammer", 26, 1, 1, 0.86f, ItemQuality.Common, ItemQuality.Good),
                    E("wrench", 24, 1, 1, 0.84f, ItemQuality.Common, ItemQuality.Good),
                    E("duct_tape", 26, 1, 3, 0.90f), E("nails", 30, 4, 12, 0.94f),
                    E("crowbar", 20, 1, 1, 0.78f, ItemQuality.Common, ItemQuality.Good),
                    E("wood_planks", 22, 2, 5, 0.84f), E("scrap_metal", 24, 2, 6, 0.86f),
                    E("car_repair_kit", 16, 1, 1, 0.72f, ItemQuality.Good, ItemQuality.Excellent),
                    E("fuel_can", 14, 1, 1, 0.65f), E("flashlight", 16, 1, 1, 0.74f)
                }, mods, rolls: 4, version: 2, kind: ContainerKind.Workbench),

                new LootTableDef("loot_office_desk", new[]
                {
                    E(EconomyIds.CurrencyCash, 32, 25, 110, 0.92f), E("battery", 24, 1, 3, 0.85f),
                    E("flashlight", 18, 1, 1, 0.74f), E("water_bottle", 18, 1, 2, 0.78f),
                    E("painkillers", 16, 1, 2, 0.72f), E("duct_tape", 14, 1, 2, 0.68f)
                }, mods, rolls: 3, version: 2, kind: ContainerKind.Desk),

                // Residential houses -> pantry staples + everyday household tools
                new LootTableDef("loot_residential_home", new[]
                {
                    E("canned_food", 26, 1, 2, 0.90f), E("water_bottle", 24, 1, 2, 0.88f),
                    E("hammer", 22, 1, 1, 0.82f), E("duct_tape", 22, 1, 2, 0.82f),
                    E("med_bandage", 18, 1, 2, 0.78f), E("flashlight", 16, 1, 1, 0.72f),
                    E("nails", 18, 2, 6, 0.75f), E("wrench", 14, 1, 1, 0.68f),
                    E(EconomyIds.CurrencyCash, 14, 10, 55, 0.70f)
                }, mods, rolls: 4, version: 2, kind: ContainerKind.KitchenCupboard),

                new LootTableDef("loot_stockroom_crate", new[]
                {
                    E("wood_planks", 26, 2, 6, 0.90f), E("scrap_metal", 26, 2, 6, 0.90f),
                    E("nails", 24, 4, 12, 0.88f), E("duct_tape", 20, 1, 3, 0.82f),
                    E("canned_food", 18, 1, 3, 0.78f), E("fuel_can", 14, 1, 1, 0.68f),
                    E("car_repair_kit", 14, 1, 1, 0.66f), E("battery", 16, 1, 3, 0.75f)
                }, mods, rolls: 4, version: 2, kind: ContainerKind.Crate),

                // Police stations / gun-stores / armories -> firearms & ammunition
                new LootTableDef("loot_military_locker", new[]
                {
                    E("ammo_9mm", 32, 10, 28, 0.96f, ItemQuality.Good, ItemQuality.Excellent),
                    E("ammo_12gauge", 26, 6, 14, 0.92f, ItemQuality.Good, ItemQuality.Excellent),
                    E("ammo_556", 26, 10, 24, 0.90f, ItemQuality.Good, ItemQuality.Excellent),
                    E("ammo_762", 22, 8, 20, 0.86f, ItemQuality.Good, ItemQuality.Masterwork),
                    E("weapon_pistol_9mm", 22, 1, 1, 0.84f, ItemQuality.Good, ItemQuality.Excellent),
                    E("weapon_shotgun_12ga", 18, 1, 1, 0.76f, ItemQuality.Good, ItemQuality.Excellent),
                    E("weapon_rifle_556", 14, 1, 1, 0.68f, ItemQuality.Good, ItemQuality.Masterwork),
                    E("jacket_tactical", 10, 1, 1, 0.56f, ItemQuality.Good, ItemQuality.Excellent)
                }, mods, rolls: 4, version: 2, kind: ContainerKind.Locker),

                new LootTableDef("loot_corpse_drop", new[]
                {
                    E(EconomyIds.CurrencyCash, 30, 8, 45, 0.88f), E("med_bandage", 24, 1, 2, 0.82f),
                    E("ammo_9mm", 20, 3, 10, 0.74f), E("water_bottle", 18, 1, 1, 0.75f),
                    E("painkillers", 14, 1, 2, 0.68f), E("battery", 14, 1, 2, 0.68f)
                }, mods, rolls: 3, version: 2, kind: ContainerKind.Corpse),

                new LootTableDef("loot_supply_drop", new[]
                {
                    E("medkit", 24, 1, 2, 0.92f, ItemQuality.Good, ItemQuality.Masterwork),
                    E("antibiotics", 22, 1, 2, 0.88f, ItemQuality.Good, ItemQuality.Excellent),
                    E("ammo_762", 24, 10, 24, 0.90f, ItemQuality.Good, ItemQuality.Excellent),
                    E("ammo_12gauge", 20, 6, 14, 0.85f, ItemQuality.Good, ItemQuality.Excellent),
                    E("canned_food", 22, 2, 4, 0.90f), E("fuel_can", 16, 1, 2, 0.78f),
                    E("car_repair_kit", 14, 1, 1, 0.74f), E(EconomyIds.CurrencyCash, 16, 40, 140, 0.80f)
                }, mods, rolls: 5, version: 2, kind: ContainerKind.Stash)
            });
        }

        public static bool IsResidentialUse(string buildingUse) =>
            GodotInteriorBindingsLoader.IsResidentialUse(buildingUse);

        public static bool TryClassifyInteriorProp(GodotResolvedInteriorProp prop, string buildingUse, out LootContainerSpec spec)
        {
            spec = default;
            if (prop == null) return false;
            var k = $"{prop.PropKey} {prop.Role} {prop.RoomId}".ToLowerInvariant();
            if (IsResidentialUse(buildingUse)) return TryClassifyResidentialProp(k, out spec);
            var use = (buildingUse ?? "").ToLowerInvariant();

            if (ContainsAny(k, "med", "pharma", "clinic", "firstaid", "hospital"))
                { spec = new(ContainerKind.MedicineCabinet, "clinic", "clinic", "Pharmacy Cabinet", true); return true; }
            if (ContainsAny(k, "locker", "armory", "gun", "police", "security", "ammo", "rifle"))
                { spec = new(ContainerKind.Locker, "security", "police", "Armory Locker", true); return true; }
            if (ContainsAny(k, "workbench", "toolbox", "tool", "workshop"))
                { spec = new(ContainerKind.Workbench, "workshop", "workshop", "Hardware Workbench", false); return true; }

            // District-authentic override on generic shelves/racks/counters/cases inside specialized buildings!
            if (ContainsAny(k, "shelf", "rack", "cabinet", "counter", "display", "case", "crate", "storage", "box"))
            {
                if (IsMedicalDistrict(use))
                    { spec = new(ContainerKind.MedicineCabinet, "clinic", "clinic", "Medical Supply Cabinet", true); return true; }
                if (IsPoliceOrGunDistrict(use))
                    { spec = new(ContainerKind.Locker, "security", "police", "Gun & Ammo Case", true); return true; }
                if (IsHardwareDistrict(use))
                    { spec = new(ContainerKind.Workbench, "workshop", "workshop", "Hardware Tool Rack", false); return true; }
            }

            if (ContainsAny(k, "crate", "rack", "pallet", "stock", "box", "storage"))
                { spec = new(ContainerKind.Crate, "stockroom", "warehouse", "Stockroom Crate", use.Contains("retail") || use.Contains("shop")); return true; }
            if (ContainsAny(k, "shelf", "cooler", "checkout", "register", "display", "gondola"))
                { spec = new(ContainerKind.Pantry, "retail", "corner-shop", "Grocery Shelf", true); return true; }
            if (ContainsAny(k, "desk", "counter", "reception", "file"))
                { spec = new(ContainerKind.Desk, "office", "office", "Office Desk", use.Contains("office") || use.Contains("retail") || use.Contains("clinic")); return true; }
            if (ContainsAny(k, "fridge", "freezer", "cupboard", "kitchen", "cabinet", "dresser", "wardrobe", "nightstand"))
                { spec = new(ContainerKind.KitchenCupboard, "residential", "house-two-storey", "Household Cabinet", false); return true; }
            return false;
        }

        private static bool TryClassifyResidentialProp(string k, out LootContainerSpec spec)
        {
            spec = default;
            if (ContainsAny(k, "med", "pharma", "firstaid", "bath", "restroom"))
                { spec = new(ContainerKind.MedicineCabinet, "residential", "house-two-storey", "Medicine Cabinet", false); return true; }
            if (ContainsAny(k, "workbench", "toolbox", "tool", "garage"))
                { spec = new(ContainerKind.Workbench, "workshop", "house-two-storey", "Home Workbench", false); return true; }
            if (ContainsAny(k, "dresser", "wardrobe", "nightstand", "bed"))
                { spec = new(ContainerKind.KitchenCupboard, "residential", "house-two-storey", "Bedroom Dresser", false); return true; }
            if (ContainsAny(k, "book", "study"))
                { spec = new(ContainerKind.KitchenCupboard, "residential", "house-two-storey", "Bookshelf", false); return true; }
            if (ContainsAny(k, "shelf", "pantry", "crate", "rack", "box", "storage"))
                { spec = new(ContainerKind.Pantry, "residential", "house-two-storey", "Pantry Cabinet", false); return true; }
            if (ContainsAny(k, "desk"))
                { spec = new(ContainerKind.Desk, "residential", "house-two-storey", "Study Desk", false); return true; }
            if (ContainsAny(k, "fridge", "freezer", "cupboard", "kitchen", "cabinet", "counter"))
                { spec = new(ContainerKind.KitchenCupboard, "residential", "house-two-storey", "Kitchen Cupboard", false); return true; }
            return false;
        }

        // Strict district precedence: Medical -> Police/Gun-Store -> Hardware -> Market/Grocery -> Office -> Residential.
        public static LootContainerSpec ClassifyBuildingFallback(string buildingUse)
        {
            if (IsResidentialUse(buildingUse))
                return new(ContainerKind.KitchenCupboard, "residential", "house-two-storey", "Kitchen Cupboard", false);
            var u = (buildingUse ?? "").ToLowerInvariant();
            if (IsMedicalDistrict(u))
                return new(ContainerKind.MedicineCabinet, "clinic", "clinic", "Clinic Supply Cabinet", true);
            if (IsPoliceOrGunDistrict(u))
                return new(ContainerKind.Locker, "security", "police", "Tactical Armory Locker", true);
            if (IsHardwareDistrict(u))
                return new(ContainerKind.Workbench, "workshop", "workshop", "Hardware Tool Bench", false);
            if (ContainsAny(u, "supermarket", "grocery", "market", "convenience", "deli", "bakery", "shop", "retail", "store", "commercial"))
                return new(ContainerKind.Pantry, "retail", "corner-shop", "Grocery Supply Shelf", true);
            if (ContainsAny(u, "office", "civic", "bank", "hall", "post"))
                return new(ContainerKind.Desk, "office", "office", "Office Desk", true);
            return new(ContainerKind.KitchenCupboard, "residential", "house-two-storey", "Kitchen Cupboard", false);
        }

        private static bool IsMedicalDistrict(string u) =>
            ContainsAny(u, "clinic", "pharma", "hospital", "medical", "drugstore", "infirmary", "chemist");

        private static bool IsPoliceOrGunDistrict(string u) =>
            ContainsAny(u, "police", "gun", "armory", "military", "security", "precinct", "sheriff", "weapon", "ammo", "fire_station", "station");

        private static bool IsHardwareDistrict(string u) =>
            ContainsAny(u, "hardware", "workshop", "garage", "industrial", "warehouse", "mechanic", "tool", "lumber", "auto");

        public static IReadOnlyList<CorpseOutfitSlot> BuildCorpseOutfit(bool isMilitary) => isMilitary
            ? new[]
            {
                new CorpseOutfitSlot("Chest", "Jacket_Tactical_M", "Jacket_Tactical"),
                new CorpseOutfitSlot("Legs", "Pants_Cargo_M", "Pants_Cargo"),
                new CorpseOutfitSlot("Feet", "Boots_Combat_M", "Boots_Combat")
            }
            : new[]
            {
                new CorpseOutfitSlot("Chest", "Jacket_Civilian_M", "Jacket_Civilian"),
                new CorpseOutfitSlot("Legs", "Pants_Cargo_M", "Pants_Cargo")
            };

        private static LootEntry E(
            string id, int weight, int minQty, int maxQty, float chance,
            ItemQuality minQ = ItemQuality.Common, ItemQuality maxQ = ItemQuality.Good) =>
            new(id, "", weight, minQty, maxQty, chance, minQ, maxQ);

        private static void Ensure(
            ItemCatalog cat, string id, string name, ItemCategory c, float wt, bool stack, int maxSt, int val,
            string wardrobeSlot, string recipeBase, EquipSlotHint hint, params string[] tags)
        {
            if (!cat.TryGet(id, out _))
                cat.Add(new ItemDef(id, name, c, tags, wt, wt, stack, maxSt, 0, 1, val, wardrobeSlot, recipeBase, 0f, hint));
        }

        private static bool ContainsAny(string haystack, params string[] needles)
        {
            for (var i = 0; i < needles.Length; i++)
                if (haystack.Contains(needles[i], StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
