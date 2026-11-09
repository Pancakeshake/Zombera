using System;

namespace Zombera.Inventory
{
    /// <summary>
    ///     The one place a menu name for an <see cref="ItemDefinition" /> is chosen. Garment pairs
    ///     show their single canonical name ("Camo Hat"); everything else keeps the existing
    ///     displayName -> itemId -> asset name fallback chain.
    /// </summary>
    public static class ItemDisplayNames
    {
        public static string For(ItemDefinition item)
        {
            if (item == null) return null;

            if (IsGarment(item.itemId))
            {
                var source = !string.IsNullOrWhiteSpace(item.displayName)
                    ? item.displayName
                    : !string.IsNullOrWhiteSpace(item.itemId)
                        ? item.itemId
                        : item.name;
                return GarmentPairRules.CleanDisplayName(source);
            }

            if (!string.IsNullOrWhiteSpace(item.displayName)) return item.displayName.Trim();

            if (!string.IsNullOrWhiteSpace(item.itemId)) return item.itemId.Trim();

            return item.name;
        }

        private static bool IsGarment(string itemId)
        {
            return !string.IsNullOrEmpty(itemId) &&
                   itemId.StartsWith("clothes_", StringComparison.OrdinalIgnoreCase);
        }
    }
}
