using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>One baked outfit slot, mirrored without referencing Zombera.AI.</summary>
    public readonly struct CorpseOutfitSlot
    {
        public CorpseOutfitSlot(string slot, string recipeName, string recipeBase)
        {
            Slot = slot ?? string.Empty;
            RecipeName = recipeName ?? string.Empty;
            RecipeBase = recipeBase ?? string.Empty;
        }

        public string Slot { get; }
        public string RecipeName { get; }
        public string RecipeBase { get; }
    }

    /// <summary>
    /// The corpse-garment seam to UMA Zombies' <c>BakedBodyOutfits</c>. It is deliberately a
    /// Unity-free interface with a null default: the Bakery type/table is not on main yet, so a
    /// hard reference here would stop the adapter compiling. UMA Zombies installs an implementation
    /// when its runtime table lands; until then no garments are added to a corpse.
    /// </summary>
    public interface ICorpseOutfitSource
    {
        bool TryGetOutfit(string bodyId, List<CorpseOutfitSlot> into, out string raceSuffix);
    }

    /// <summary>Process-wide seam holder. Null is a supported state, not an error.</summary>
    public static class CorpseOutfitSources
    {
        public static ICorpseOutfitSource Current { get; set; }
    }

    /// <summary>
    /// Pure selection of the item defs a baked body should drop into its corpse: a def matches an
    /// outfit slot by its <see cref="ItemDef.RecipeBaseName" /> (race-neutral) and, when known, the
    /// wardrobe slot. Items already carried are skipped so equipping a garment does not duplicate it.
    /// </summary>
    public static class CorpseLootPlanner
    {
        public static void CopyGarmentDefIds(
            ItemCatalog catalog,
            IReadOnlyList<CorpseOutfitSlot> outfit,
            IReadOnlyList<ItemInstance> alreadyOnCorpse,
            List<string> into)
        {
            if (catalog == null || outfit == null || into == null)
            {
                return;
            }

            for (var i = 0; i < outfit.Count; i++)
            {
                var slot = outfit[i];
                if (!string.IsNullOrEmpty(slot.Slot) && !EquipSlots.TryParse(slot.Slot, out _))
                {
                    continue;
                }

                var defId = FindDefId(catalog, slot);
                if (string.IsNullOrEmpty(defId))
                {
                    continue;
                }

                if (ContainsDef(alreadyOnCorpse, defId) || into.Contains(defId))
                {
                    continue;
                }

                into.Add(defId);
            }
        }

        public static string FindDefId(ItemCatalog catalog, in CorpseOutfitSlot outfit)
        {
            if (catalog == null)
            {
                return string.Empty;
            }

            var baseName = string.IsNullOrEmpty(outfit.RecipeBase)
                ? StripRecipeSuffix(outfit.RecipeName)
                : outfit.RecipeBase;
            var fallback = string.Empty;
            foreach (var def in catalog.All)
            {
                if (string.IsNullOrEmpty(baseName) ||
                    !string.Equals(def.RecipeBaseName, baseName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(outfit.Slot) ||
                    string.Equals(def.WardrobeSlot, outfit.Slot, StringComparison.OrdinalIgnoreCase))
                {
                    return def.Id;
                }

                if (fallback.Length == 0)
                {
                    fallback = def.Id;
                }
            }

            return fallback;
        }

        public static string StripRecipeSuffix(string recipeName)
        {
            if (string.IsNullOrEmpty(recipeName))
            {
                return string.Empty;
            }

            if (recipeName.EndsWith("_M_Recipe", StringComparison.Ordinal))
            {
                return recipeName.Substring(0, recipeName.Length - "_M_Recipe".Length);
            }

            if (recipeName.EndsWith("_F_Recipe", StringComparison.Ordinal))
            {
                return recipeName.Substring(0, recipeName.Length - "_F_Recipe".Length);
            }

            if (recipeName.EndsWith("_Recipe", StringComparison.Ordinal))
            {
                return recipeName.Substring(0, recipeName.Length - "_Recipe".Length);
            }

            return recipeName;
        }

        private static bool ContainsDef(IReadOnlyList<ItemInstance> items, string defId)
        {
            if (items == null)
            {
                return false;
            }

            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] != null && string.Equals(items[i].DefId, defId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
