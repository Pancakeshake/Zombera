using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Inventory
{
    /// <summary>
    /// Builds the ONE runtime <see cref="ItemCatalog" /> from the authored <see cref="ItemDefinition" />
    /// assets. Duplicate ids are a boot error (two assets claiming one save id silently lose data);
    /// ids are compared ordinally and case-insensitively so a content typo cannot hide.
    /// </summary>
    public static class ItemCatalogProvider
    {
        public static ItemCatalog Build(
            IEnumerable<ItemDefinition> assets,
            out Dictionary<string, ItemDefinition> definitions)
        {
            definitions = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            var defs = new List<ItemDef>();
            if (assets == null)
            {
                return new ItemCatalog(defs);
            }

            var assetList = CollectAssets(assets);
            var knownAssets = CollectAssetsById(assetList);
            var seen = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
            var seenCaseInsensitive = new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < assetList.Count; i++)
            {
                var asset = assetList[i];
                ValidateUniqueId(asset, seen, seenCaseInsensitive);
                seen.Add(asset.itemId, asset);
                seenCaseInsensitive.Add(asset.itemId, asset);

                var canonicalId = GarmentPairRules.CanonicalId(asset.itemId, knownAssets.ContainsKey);
                if (!string.Equals(canonicalId, asset.itemId, StringComparison.OrdinalIgnoreCase))
                {
                    aliases[asset.itemId] = knownAssets.TryGetValue(canonicalId, out var canonicalAsset)
                        ? canonicalAsset.itemId
                        : canonicalId;
                    continue;
                }

                definitions.Add(asset.itemId, asset);
                defs.Add(ToDef(asset));
            }

            var catalog = new ItemCatalog(defs);
            AddAliases(definitions, aliases, catalog);
            var problems = catalog.Validate();
            if (problems.Count > 0)
            {
                for (var i = 0; i < problems.Count; i++)
                {
                    Debug.LogWarning("[ItemCatalogProvider] " + problems[i]);
                }
            }

            return catalog;
        }

        private static List<ItemDefinition> CollectAssets(IEnumerable<ItemDefinition> assets)
        {
            var assetList = new List<ItemDefinition>();
            foreach (var asset in assets)
            {
                if (asset == null) continue;

                if (string.IsNullOrWhiteSpace(asset.itemId))
                {
                    Debug.LogWarning("[ItemCatalogProvider] Skipping item asset '" + asset.name +
                                     "' because it has no itemId.", asset);
                    continue;
                }

                assetList.Add(asset);
            }

            return assetList;
        }

        private static Dictionary<string, ItemDefinition> CollectAssetsById(List<ItemDefinition> assets)
        {
            var byId = new Dictionary<string, ItemDefinition>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < assets.Count; i++) byId[assets[i].itemId] = assets[i];
            return byId;
        }

        private static void ValidateUniqueId(
            ItemDefinition asset,
            Dictionary<string, ItemDefinition> definitions,
            Dictionary<string, ItemDefinition> caseInsensitive)
        {
            if (definitions.TryGetValue(asset.itemId, out var existing))
            {
                throw new InvalidOperationException(
                    "[ItemCatalogProvider] Duplicate itemId '" + asset.itemId + "' on '" +
                    asset.name + "' and '" + existing.name + "'. Item ids are save keys; fix the content.");
            }

            if (caseInsensitive.TryGetValue(asset.itemId, out var caseExisting))
            {
                throw new InvalidOperationException(
                    "[ItemCatalogProvider] ItemId '" + asset.itemId + "' collides case-insensitively with '" +
                    caseExisting.itemId + "' ('" + asset.name + "' vs '" + caseExisting.name + "').");
            }
        }

        private static void AddAliases(
            Dictionary<string, ItemDefinition> definitions,
            Dictionary<string, string> aliases,
            ItemCatalog catalog)
        {
            foreach (var alias in aliases)
            {
                if (!definitions.TryGetValue(alias.Value, out var canonical)) continue;

                definitions[alias.Key] = canonical;
                catalog.AddAlias(alias.Key, canonical.itemId);
            }
        }

        public static ItemDef ToDef(ItemDefinition asset)
        {
            if (asset == null)
            {
                throw new ArgumentNullException(nameof(asset));
            }

            var wardrobeSlot = ResolveWardrobeSlot(asset);
            var isGarment = !string.IsNullOrEmpty(wardrobeSlot);
            var isWeapon = asset.itemType == ItemType.Weapon || asset.equippedWeaponData != null;
            var hint = ResolveHint(asset, isGarment, isWeapon);
            return new ItemDef(
                asset.itemId,
                ItemDisplayNames.For(asset),
                ResolveCategory(asset),
                asset.tags ?? Array.Empty<string>(),
                asset.weight,
                asset.volumeL,
                asset.stackable,
                asset.maxStack < 1 ? 1 : asset.maxStack,
                asset.maxDurability,
                asset.toolTier,
                asset.economyValue,
                wardrobeSlot,
                ResolveRecipeBase(asset),
                asset.carryBonusKg,
                hint);
        }

        public static string ResolveWardrobeSlot(ItemDefinition asset)
        {
            if (!string.IsNullOrEmpty(asset.appearanceWardrobeSlotOverride))
            {
                return asset.appearanceWardrobeSlotOverride;
            }

            switch ((int)asset.forcedEquipSlot)
            {
                case 2:
                    return "Helmet";
                case 3:
                    return "Chest";
                case 6:
                    return "Shoulders";
                case 7:
                    return "Legs";
                case 8:
                    return "Feet";
                default:
                    return string.Empty;
            }
        }

        public static string ResolveRecipeBase(ItemDefinition asset)
        {
            if (!string.IsNullOrEmpty(asset.recipeBaseName))
            {
                return asset.recipeBaseName;
            }

            return CorpseLootPlanner.StripRecipeSuffix(asset.appearanceWardrobeRecipeName);
        }

        private static EquipSlotHint ResolveHint(ItemDefinition asset, bool isGarment, bool isWeapon)
        {
            if (asset.equipSlotHint != EquipSlotHint.None)
            {
                return asset.equipSlotHint;
            }

            if (isGarment)
            {
                return EquipSlotHint.Garment;
            }

            if (isWeapon)
            {
                // An unforced legacy weapon may be used in either hand: None means "any weapon slot"
                // to UnitEquipment. A forced weapon keeps the slot its asset already encoded.
                if (!asset.enforceSpecificEquipSlot)
                {
                    return EquipSlotHint.None;
                }

                return EquipSlotMapping.HintFor((int)asset.forcedEquipSlot, false, EquipSlotHint.None);
            }

            if (asset.toolTier > 0)
            {
                return EquipSlotHint.Tool;
            }

            return EquipSlotHint.None;
        }

        private static ItemCategory ResolveCategory(ItemDefinition asset)
        {
            if (HasCurrencyTag(asset))
            {
                return ItemCategory.Currency;
            }

            switch (asset.itemType)
            {
                case ItemType.Food:
                    return ItemCategory.Food;
                case ItemType.Vitamin:
                    return ItemCategory.Vitamin;
                case ItemType.Medical:
                    return ItemCategory.Medical;
                case ItemType.Weapon:
                    return ItemCategory.Weapon;
                case ItemType.Ammo:
                    return ItemCategory.Ammo;
                case ItemType.Material:
                    return ItemCategory.Material;
                default:
                    return ItemCategory.Generic;
            }
        }

        private static bool HasCurrencyTag(ItemDefinition asset)
        {
            if (string.Equals(asset.itemId, "currency_cash", StringComparison.Ordinal))
            {
                return true;
            }

            var tags = asset.tags;
            if (tags == null)
            {
                return false;
            }

            for (var i = 0; i < tags.Length; i++)
            {
                if (string.Equals(tags[i], "currency", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
