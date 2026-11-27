// UnityAssetCatalogLoader.cs — Read-only Unity YAML (.asset + .meta GUID) + Core JSON catalog loader.
// Reads live Zombera ScriptableObjects and data tables directly from Assets/ without editing Assets/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Zombera.Building;
using Zombera.Characters;
using Zombera.Crafting;
using Zombera.Economy;
using Zombera.Farming;
using Zombera.Inventory;
using Zombera.Needs;
using Zombera.Wanted;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public static class UnityAssetCatalogLoader
    {
        private static readonly Regex GuidRx = new(@"guid:\s*([0-9a-f]{32})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly string[] AssetScanRoots =
        {
            @"Assets\01_Game\05_Combat\Weapons",
            @"Assets\01_Game\03_Characters\Clothing",
            @"Assets\02_Shared\ScriptableObjects\Items"
        };

        public static UnityLoadedCatalog Load(string repoRoot)
        {
            var root = string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot;
            var guidToPath = BuildGuidIndex(root);
            var rawItems = new List<(UnityItemAssetDto Item, string WeaponGuid, string ArmorGuid)>();
            var weaponsByPath = new Dictionary<string, (UnityWeaponAssetDto Weapon, string MeleeGuid)>(StringComparer.OrdinalIgnoreCase);
            var meleeByPath = new Dictionary<string, UnityMeleeWeaponAssetDto>(StringComparer.OrdinalIgnoreCase);
            var armorsByPath = new Dictionary<string, UnityArmorAssetDto>(StringComparer.OrdinalIgnoreCase);

            ScanYamlAssets(root, rawItems, weaponsByPath, meleeByPath, armorsByPath);
            var (itemsById, weaponsById, weaponsByItemId, armorsById, armorsByItemId) =
                LinkAssetGraphs(guidToPath, rawItems, weaponsByPath, meleeByPath, armorsByPath);

            var recipes = LoadRecipeCatalog(root);
            var crops = LoadCropCatalog(root);
            var foods = LoadFoodTable(root);
            var butchery = LoadButcheryTable(root);

            var itemCatalog = BuildCoreItemCatalog(itemsById, weaponsById, recipes, crops, foods, butchery);
            var valueTable = BuildValueTable(itemsById, itemCatalog);
            var snapshot = BuildSnapshot(root, itemsById, weaponsById, armorsById, recipes, crops, foods);

            return new UnityLoadedCatalog
            {
                RepoRoot = root,
                LoadedUtc = snapshot.Summary.LoadedUtc,
                ItemCatalog = itemCatalog,
                ValueTable = valueTable,
                Recipes = recipes,
                Crops = crops,
                Foods = foods,
                Butchery = butchery,
                ItemsById = itemsById,
                WeaponsById = weaponsById,
                WeaponsByItemId = weaponsByItemId,
                ArmorsById = armorsById,
                ArmorsByItemId = armorsByItemId,
                Snapshot = snapshot
            };
        }

        private static Dictionary<string, string> BuildGuidIndex(string root)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rel in AssetScanRoots)
            {
                var dir = Path.Combine(root, rel);
                if (!Directory.Exists(dir)) continue;
                foreach (var meta in Directory.EnumerateFiles(dir, "*.asset.meta", SearchOption.AllDirectories))
                {
                    var guid = ReadMetaGuid(meta);
                    if (guid.Length == 32) map[guid] = meta[..^5];
                }
            }
            return map;
        }

        private static string ReadMetaGuid(string metaPath)
        {
            try
            {
                using var sr = new StreamReader(metaPath);
                for (var i = 0; i < 6 && !sr.EndOfStream; i++)
                {
                    var line = sr.ReadLine();
                    if (line != null && line.StartsWith("guid:", StringComparison.Ordinal))
                        return line[5..].Trim();
                }
            }
            catch { }
            return "";
        }

        private static void ScanYamlAssets(
            string root,
            List<(UnityItemAssetDto, string, string)> rawItems,
            Dictionary<string, (UnityWeaponAssetDto, string)> weaponsByPath,
            Dictionary<string, UnityMeleeWeaponAssetDto> meleeByPath,
            Dictionary<string, UnityArmorAssetDto> armorsByPath)
        {
            foreach (var rel in AssetScanRoots)
            {
                var dir = Path.Combine(root, rel);
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, "*.asset", SearchOption.AllDirectories))
                {
                    var kv = ParseUnityYaml(file, out var classId, out var tags);
                    if (kv.Count == 0) continue;
                    var relPath = Path.GetRelativePath(root, file).Replace('\\', '/');
                    if (classId.EndsWith(".ItemDefinition", StringComparison.Ordinal))
                        rawItems.Add(ParseItem(kv, tags, relPath));
                    else if (classId.EndsWith(".WeaponData", StringComparison.Ordinal))
                        weaponsByPath[file] = ParseWeapon(kv, relPath);
                    else if (classId.EndsWith(".MeleeWeaponData", StringComparison.Ordinal))
                        meleeByPath[file] = ParseMelee(kv);
                    else if (classId.EndsWith(".ArmorData", StringComparison.Ordinal))
                        armorsByPath[file] = ParseArmor(kv, relPath);
                }
            }
        }

        private static (
            Dictionary<string, UnityItemAssetDto>,
            Dictionary<string, UnityWeaponAssetDto>,
            Dictionary<string, UnityWeaponAssetDto>,
            Dictionary<string, UnityArmorAssetDto>,
            Dictionary<string, UnityArmorAssetDto>)
        LinkAssetGraphs(
            Dictionary<string, string> guidToPath,
            List<(UnityItemAssetDto Item, string WeaponGuid, string ArmorGuid)> rawItems,
            Dictionary<string, (UnityWeaponAssetDto Weapon, string MeleeGuid)> weaponsByPath,
            Dictionary<string, UnityMeleeWeaponAssetDto> meleeByPath,
            Dictionary<string, UnityArmorAssetDto> armorsByPath)
        {
            var itemsById = new Dictionary<string, UnityItemAssetDto>(StringComparer.OrdinalIgnoreCase);
            var weaponsById = new Dictionary<string, UnityWeaponAssetDto>(StringComparer.OrdinalIgnoreCase);
            var weaponsByItem = new Dictionary<string, UnityWeaponAssetDto>(StringComparer.OrdinalIgnoreCase);
            var armorsById = new Dictionary<string, UnityArmorAssetDto>(StringComparer.OrdinalIgnoreCase);
            var armorsByItem = new Dictionary<string, UnityArmorAssetDto>(StringComparer.OrdinalIgnoreCase);

            foreach (var (_, (w, mGuid)) in weaponsByPath)
            {
                if (!string.IsNullOrEmpty(mGuid) && guidToPath.TryGetValue(mGuid, out var mPath) && meleeByPath.TryGetValue(mPath, out var m))
                {
                    w.Melee = m;
                    w.IsMelee = true;
                    w.CategoryName = "Melee";
                }
                if (!string.IsNullOrEmpty(w.WeaponId)) weaponsById[w.WeaponId] = w;
            }
            foreach (var (_, a) in armorsByPath)
                if (!string.IsNullOrEmpty(a.ArmorId)) armorsById[a.ArmorId] = a;

            foreach (var (it, wGuid, aGuid) in rawItems)
            {
                if (string.IsNullOrWhiteSpace(it.ItemId)) continue;
                if (!string.IsNullOrEmpty(wGuid) && guidToPath.TryGetValue(wGuid, out var wPath) && weaponsByPath.TryGetValue(wPath, out var wp))
                {
                    it.WeaponId = wp.Weapon.WeaponId;
                    wp.Weapon.ItemId = it.ItemId;
                    weaponsByItem[it.ItemId] = wp.Weapon;
                    it.Category = wp.Weapon.IsMelee ? "Melee" : "Weapon";
                }
                if (!string.IsNullOrEmpty(aGuid) && guidToPath.TryGetValue(aGuid, out var aPath) && armorsByPath.TryGetValue(aPath, out var ar))
                {
                    it.ArmorId = ar.ArmorId;
                    ar.ItemId = it.ItemId;
                    armorsByItem[it.ItemId] = ar;
                    if (it.Category == "Generic" || it.Category == "Misc") it.Category = "Armor";
                }
                itemsById[it.ItemId] = it;
            }
            return (itemsById, weaponsById, weaponsByItem, armorsById, armorsByItem);
        }

        private static Dictionary<string, string> ParseUnityYaml(string path, out string classId, out List<string> tags)
        {
            classId = "";
            tags = new List<string>();
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var inTags = false;
            try
            {
                foreach (var raw in File.ReadLines(path))
                {
                    if (raw.StartsWith("  ", StringComparison.Ordinal) && !raw.StartsWith("   ", StringComparison.Ordinal))
                    {
                        var trimmed = raw.Trim();
                        if (trimmed.StartsWith("- ", StringComparison.Ordinal))
                        {
                            if (inTags) tags.Add(trimmed[2..].Trim().Trim('\'', '"'));
                            continue;
                        }
                        var idx = trimmed.IndexOf(':');
                        if (idx <= 0) continue;
                        var key = trimmed[..idx].Trim();
                        var val = trimmed[(idx + 1)..].Trim().Trim('\'', '"');
                        inTags = key == "tags";
                        if (key == "m_EditorClassIdentifier") classId = val;
                        else dict[key] = val;
                    }
                    else if (inTags && raw.TrimStart().StartsWith("- ", StringComparison.Ordinal))
                    {
                        tags.Add(raw.TrimStart()[2..].Trim().Trim('\'', '"'));
                    }
                }
            }
            catch { }
            return dict;
        }

        private static (UnityItemAssetDto, string, string) ParseItem(Dictionary<string, string> kv, List<string> tags, string relPath)
        {
            var rawType = ParseInt(kv, "itemType", 0);
            var cat = Enum.IsDefined(typeof(ItemCategory), rawType) ? ((ItemCategory)rawType).ToString() : "Generic";
            var it = new UnityItemAssetDto
            {
                ItemId = GetStr(kv, "itemId", GetStr(kv, "m_Name", "")),
                DisplayName = GetStr(kv, "displayName", GetStr(kv, "m_Name", "")),
                Description = GetStr(kv, "description", ""),
                Category = cat,
                RawItemType = rawType,
                WeightKg = MathF.Max(0.02f, ParseFloat(kv, "weight", 0.5f)),
                VolumeL = MathF.Max(0.02f, ParseFloat(kv, "volumeL", 0.5f)),
                Stackable = ParseInt(kv, "stackable", 0) != 0,
                MaxStack = Math.Max(1, ParseInt(kv, "maxStack", 1)),
                EconomyValue = Math.Max(0, ParseInt(kv, "economyValue", 0)),
                WardrobeSlot = GetStr(kv, "appearanceWardrobeSlotOverride", ""),
                EquipSlot = ParseInt(kv, "forcedEquipSlot", 0) > 0 ? ((EquipSlotHint)Math.Clamp(ParseInt(kv, "forcedEquipSlot", 0), 0, 6)).ToString() : "",
                Tags = new List<string>(tags),
                AssetPath = relPath
            };
            return (it, ExtractGuid(GetStr(kv, "equippedWeaponData", "")), ExtractGuid(GetStr(kv, "equippedArmorData", "")));
        }

        private static (UnityWeaponAssetDto, string) ParseWeapon(Dictionary<string, string> kv, string relPath)
        {
            var cat = ParseInt(kv, "weaponCategory", 0);
            var isMelee = cat == 3;
            var isBow = cat == 5;
            var catName = cat switch { 0 => "Pistol/SMG", 1 => "Rifle/Heavy", 2 => "Shotgun", 3 => "Melee", 5 => "Bow", _ => "Weapon" };
            var id = GetStr(kv, "weaponId", GetStr(kv, "m_Name", ""));
            var w = new UnityWeaponAssetDto
            {
                WeaponId = id,
                DisplayName = GetStr(kv, "displayName", id),
                WeaponCategory = cat,
                CategoryName = catName,
                IsMelee = isMelee,
                IsBow = isBow,
                BaseDamage = ParseFloat(kv, "baseDamage", 15f),
                EffectiveRange = ParseFloat(kv, "effectiveRange", isMelee ? 2f : 25f),
                FireRate = ParseFloat(kv, "fireRate", 2f),
                MagazineSize = Math.Max(1, ParseInt(kv, "magazineSize", isMelee ? 1 : 15)),
                RecoilForce = ParseFloat(kv, "recoilForce", 0.4f),
                SpreadAngle = ParseFloat(kv, "spreadAngle", isMelee ? 0f : 1.8f),
                ReloadTimeSeconds = ParseFloat(kv, "reloadTimeSeconds", isMelee ? 0f : 1.8f),
                AnimationProfileId = GetStr(kv, "animationProfileId", ""),
                FirearmClass = ParseInt(kv, "firearmClass", InferFirearmClass(cat, id)),
                FireMode = ParseInt(kv, "fireMode", 0),
                RoundsPerMinute = ParseFloat(kv, "roundsPerMinute", ParseFloat(kv, "fireRate", 2f) * 60f),
                BurstCount = Math.Max(1, ParseInt(kv, "burstCount", 1)),
                PelletCount = Math.Max(1, ParseInt(kv, "pelletCount", cat == 2 ? 8 : 1)),
                BloomPerShotDegrees = ParseFloat(kv, "bloomPerShotDegrees", 0.8f),
                BloomMaxDegrees = ParseFloat(kv, "bloomMaxDegrees", 6f),
                BloomRecoveryDegreesPerSecond = ParseFloat(kv, "bloomRecoveryDegreesPerSecond", 8f),
                AmmoItemId = InferAmmoItemId(cat, id),
                AssetPath = relPath
            };
            return (w, ExtractGuid(GetStr(kv, "meleeWeaponData", "")));
        }

        private static UnityMeleeWeaponAssetDto ParseMelee(Dictionary<string, string> kv) => new()
        {
            MeleeClass = ParseInt(kv, "meleeClass", 0),
            TwoHanded = ParseInt(kv, "twoHanded", 0) != 0,
            RequiredStrength = ParseInt(kv, "requiredStrength", 5),
            WeightKg = ParseFloat(kv, "weightKg", 1.5f),
            ReachMeters = MathF.Max(1.1f, ParseFloat(kv, "reachMeters", 1.65f)),
            StaminaLight = ParseFloat(kv, "staminaLight", 8f),
            StaminaHeavy = ParseFloat(kv, "staminaHeavy", 16f),
            GrazeDamageFraction = ParseFloat(kv, "grazeDamageFraction", 0.35f),
            Takedown = ParseInt(kv, "takedown", 0) != 0
        };

        private static UnityArmorAssetDto ParseArmor(Dictionary<string, string> kv, string relPath) => new()
        {
            ArmorId = GetStr(kv, "armorId", GetStr(kv, "m_Name", "")),
            DisplayName = GetStr(kv, "displayName", GetStr(kv, "m_Name", "")),
            EquipSlot = ParseInt(kv, "equipSlot", 0), ArmorRating = ParseFloat(kv, "armorRating", 0f), AssetPath = relPath
        };

        private static RecipeCatalog LoadRecipeCatalog(string root)
        {
            var p = Path.Combine(root, "Assets", "Resources", "Zombera", "Crafting", "recipes.json");
            return File.Exists(p) ? RecipeCatalog.Parse(File.ReadAllText(p), out _) : new RecipeCatalog();
        }
        private static CropCatalog LoadCropCatalog(string root)
        {
            var p = Path.Combine(root, "Assets", "01_Game", "06_Inventory", "Data", "Resources", "Farming", "crops.json");
            return File.Exists(p) ? CropCatalog.Parse(File.ReadAllText(p), new List<string>()) : new CropCatalog();
        }
        private static FoodTable LoadFoodTable(string root)
        {
            var p = Path.Combine(root, "Assets", "01_Game", "06_Inventory", "Data", "Resources", "Farming", "foods.json");
            return File.Exists(p) ? FoodTable.Parse(File.ReadAllText(p), new List<string>()) : new FoodTable();
        }
        private static ButcheryTable LoadButcheryTable(string root)
        {
            var p = Path.Combine(root, "Assets", "01_Game", "06_Inventory", "Data", "Resources", "Farming", "butchery.json");
            return File.Exists(p) ? ButcheryTable.Parse(File.ReadAllText(p), new List<string>()) : new ButcheryTable();
        }

        private static ItemCatalog BuildCoreItemCatalog(
            Dictionary<string, UnityItemAssetDto> items,
            Dictionary<string, UnityWeaponAssetDto> weapons,
            RecipeCatalog recipes, CropCatalog crops, FoodTable foods, ButcheryTable butchery)
        {
            var cat = new ItemCatalog(Array.Empty<ItemDef>());
            foreach (var it in items.Values)
            {
                var enumCat = Enum.IsDefined(typeof(ItemCategory), it.RawItemType) ? (ItemCategory)it.RawItemType : ItemCategory.Generic;
                var hint = InferSlotHint(it);
                cat.Add(new ItemDef(it.ItemId, it.DisplayName, enumCat, it.Tags.ToArray(),
                    it.WeightKg, it.VolumeL, it.Stackable, it.MaxStack, 100, 1, it.EconomyValue,
                    it.WardrobeSlot, "", it.ItemId.Contains("backpack", StringComparison.OrdinalIgnoreCase) ? 18f : 0f, hint));
            }
            EnsureVirtualItems(cat, items, weapons, recipes, crops, foods, butchery);
            return cat;
        }

        private static void EnsureVirtualItems(
            ItemCatalog cat, Dictionary<string, UnityItemAssetDto> items, Dictionary<string, UnityWeaponAssetDto> weapons,
            RecipeCatalog recipes, CropCatalog crops, FoodTable foods, ButcheryTable butchery)
        {
            void Ensure(string id, string name, ItemCategory c, float wt, bool stack, int maxSt, int val, params string[] tags)
            {
                if (string.IsNullOrWhiteSpace(id) || cat.TryGet(id, out _)) return;
                cat.Add(new ItemDef(id, name, c, tags, wt, wt, stack, maxSt, 0, 1, val, "", "", 0f, EquipSlotHint.None));
                if (!items.ContainsKey(id))
                    items[id] = new UnityItemAssetDto { ItemId = id, DisplayName = name, Category = c.ToString(), RawItemType = (int)c, WeightKg = wt, VolumeL = wt, Stackable = stack, MaxStack = maxSt, EconomyValue = val, Tags = new List<string>(tags), AssetPath = "UnityCore:Catalog" };
            }

            foreach (var w in weapons.Values)
                if (!string.IsNullOrEmpty(w.AmmoItemId)) Ensure(w.AmmoItemId, PrettyId(w.AmmoItemId), ItemCategory.Ammo, 0.02f, true, 120, 2, "ammo");
            foreach (var f in foods.All)
                Ensure(f.Id, PrettyId(f.Id), ItemCategory.Food, 0.35f, true, 10, 18, "food", "consumable");
            foreach (var cr in crops.All)
            {
                Ensure(cr.SeedItemId, PrettyId(cr.SeedItemId), ItemCategory.Material, 0.05f, true, 50, 10, "seed", "farming");
                Ensure(cr.CropItemId, PrettyId(cr.CropItemId), ItemCategory.Food, 0.3f, true, 20, 15, "crop", "food");
            }
            foreach (var row in butchery.All)
            {
                Ensure(row.CarcassItemId, PrettyId(row.CarcassItemId), ItemCategory.Material, 8f, false, 1, 60, "carcass");
                foreach (var o in row.Outputs) Ensure(o.ItemId, PrettyId(o.ItemId), ItemCategory.Food, 0.5f, true, 20, 20, "butchery");
            }
            foreach (var r in recipes.All)
            {
                foreach (var ing in r.Inputs)
                {
                    if (!string.IsNullOrEmpty(ing.DefId)) Ensure(ing.DefId, PrettyId(ing.DefId), ItemCategory.Material, 0.3f, true, 50, 12, "material");
                    else if (ing.UsesTag && cat.ByTag(ing.Tag).Count == 0) Ensure("mat_" + ing.Tag, PrettyId(ing.Tag), ItemCategory.Material, 0.3f, true, 50, 10, ing.Tag, "material");
                }
                foreach (var o in r.Outputs) Ensure(o.DefId, PrettyId(o.DefId), ItemCategory.Generic, 0.4f, true, 20, 25, "crafted");
            }
            foreach (var b in BuildCatalog.All)
            {
                if (b.CostByTier == null) continue;
                for (var t = b.MinTier; t <= b.MaxTier && t < b.CostByTier.Length; t++)
                {
                    var tierCosts = b.CostByTier[t];
                    if (tierCosts == null) continue;
                    foreach (var m in tierCosts) Ensure(m.ItemId, PrettyId(m.ItemId), ItemCategory.Material, 0.8f, true, 50, 10, "building");
                }
            }
            Ensure(EconomyIds.CurrencyCash, "Cash", ItemCategory.Currency, 0.001f, true, 100000, 1, "currency");
            Ensure("med_bandage", "Bandage", ItemCategory.Medical, 0.1f, true, 10, 15, "medical", "bandage");
            Ensure("med_splint", "Splint", ItemCategory.Medical, 0.4f, true, 5, 25, "medical", "splint");
            Ensure("car_repair_kit", "Car Repair Kit", ItemCategory.Material, 2.5f, true, 5, 85, "mechanic", "tool");
            Ensure("car_armour_plate", "Vehicle Armour Plate", ItemCategory.Material, 6f, true, 4, 150, "mechanic", "armour");
        }

        private static ItemValueTable BuildValueTable(Dictionary<string, UnityItemAssetDto> items, ItemCatalog cat)
        {
            var vals = new List<ItemValue>();
            foreach (var it in items.Values)
            {
                var enumCat = Enum.IsDefined(typeof(ItemCategory), it.RawItemType) ? (ItemCategory)it.RawItemType : ItemCategory.Generic;
                var baseVal = it.EconomyValue > 0 ? it.EconomyValue : (it.Category == "Weapon" ? 250 : it.Category == "Melee" ? 90 : it.Category == "Armor" ? 120 : 15);
                vals.Add(new ItemValue(it.ItemId, enumCat, baseVal, false, it.DisplayName, it.WeightKg, it.MaxStack, "unity"));
            }
            return ItemValueTable.FromValues(vals);
        }

        private static UnityAssetCatalogSnapshot BuildSnapshot(
            string root,
            Dictionary<string, UnityItemAssetDto> items,
            Dictionary<string, UnityWeaponAssetDto> weapons,
            Dictionary<string, UnityArmorAssetDto> armors,
            RecipeCatalog recipes, CropCatalog crops, FoodTable foods)
        {
            var recipeDtos = new List<UnityRecipeAssetDto>();
            foreach (var r in recipes.All)
            {
                var dto = new UnityRecipeAssetDto
                {
                    RecipeId = r.Id,
                    DisplayName = r.DisplayName,
                    Category = r.Category.ToString(),
                    Station = r.Station.TypeId ?? "none",
                    CraftSeconds = r.WorkMinutes * 60f,
                    Skill = r.SkillKey ?? "",
                    SkillLevel = r.MinLevel
                };
                foreach (var i in r.Inputs) dto.Ingredients.Add(new UnityRecipeItemQty { ItemId = i.UsesTag ? ("#" + i.Tag) : i.DefId, Quantity = i.Qty });
                foreach (var o in r.Outputs) dto.Outputs.Add(new UnityRecipeItemQty { ItemId = o.DefId, Quantity = o.Qty });
                recipeDtos.Add(dto);
            }

            var wList = new List<UnityWeaponAssetDto>(weapons.Values);
            wList.Sort((a, b) => string.CompareOrdinal(a.DisplayName, b.DisplayName));
            var iList = new List<UnityItemAssetDto>(items.Values);
            iList.Sort((a, b) => string.CompareOrdinal(a.DisplayName, b.DisplayName));
            var aList = new List<UnityArmorAssetDto>(armors.Values);
            aList.Sort((a, b) => string.CompareOrdinal(a.DisplayName, b.DisplayName));

            return new UnityAssetCatalogSnapshot
            {
                Summary = new UnityCatalogSummaryDto
                {
                    LoadedUtc = DateTime.UtcNow.ToString("o"),
                    RepoRoot = root,
                    ItemCount = iList.Count,
                    WeaponCount = wList.Count,
                    MeleeWeaponCount = wList.FindAll(x => x.IsMelee).Count,
                    ArmorCount = aList.Count,
                    RecipeCount = recipeDtos.Count,
                    BuildPieceCount = BuildCatalog.Count,
                    CropCount = crops.Count,
                    CrimeCount = Enum.GetValues<CrimeKind>().Length,
                    FoodCount = foods.Count,
                    PowerSourceCount = 2,
                    PowerLoadCount = 3,
                    UnitStatCount = UnitStatCatalog.AttributeCount + UnitStatCatalog.SkillCount
                },
                Items = iList,
                Weapons = wList,
                Armors = aList,
                Recipes = recipeDtos
            };
        }

        private static EquipSlotHint InferSlotHint(UnityItemAssetDto it)
        {
            if (!string.IsNullOrEmpty(it.WeaponId)) return it.Category == "Melee" ? EquipSlotHint.Melee : EquipSlotHint.Primary;
            if (!string.IsNullOrEmpty(it.ArmorId) || !string.IsNullOrEmpty(it.WardrobeSlot)) return EquipSlotHint.Garment;
            return EquipSlotHint.None;
        }

        private static int InferFirearmClass(int cat, string id)
        {
            if (cat == 2) return 4; // Shotgun
            if (cat == 0) return id.Contains("uzi", StringComparison.OrdinalIgnoreCase) ? 1 : 0; // Smg : Pistol
            if (id.Contains("50_cal", StringComparison.OrdinalIgnoreCase)) return 3; // Sniper
            if (id.Contains("lmg", StringComparison.OrdinalIgnoreCase)) return 5; // Lmg
            return 2; // Rifle
        }

        private static string InferAmmoItemId(int cat, string id)
        {
            if (cat == 3) return "";
            if (cat == 5) return "ammo_bolt";
            if (cat == 2) return "ammo_12gauge";
            if (id.Contains("50_cal", StringComparison.OrdinalIgnoreCase)) return "ammo_50bmg";
            if (id.Contains("rocket", StringComparison.OrdinalIgnoreCase)) return "ammo_rocket";
            if (id.Contains("revolver", StringComparison.OrdinalIgnoreCase)) return "ammo_357";
            if (cat == 0) return "ammo_9mm";
            return "ammo_762";
        }

        private static string ExtractGuid(string val) { var m = GuidRx.Match(val ?? ""); return m.Success ? m.Groups[1].Value : ""; }
        private static string GetStr(Dictionary<string, string> kv, string k, string def) => kv.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v : def;
        private static int ParseInt(Dictionary<string, string> kv, string k, int def) => kv.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : def;
        private static float ParseFloat(Dictionary<string, string> kv, string k, float def) => kv.TryGetValue(k, out var v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : def;
        private static string PrettyId(string id) => string.IsNullOrWhiteSpace(id) ? "" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('_', ' '));
    }
}
