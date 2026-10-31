// One resolved item row: value in vu, category and the starter-consumable metadata.
using Zombera.Inventory;

namespace Zombera.Economy
{
    public readonly struct ItemValue
    {
        public readonly string DefId;
        public readonly ItemCategory Category;
        public readonly double Value;
        public readonly bool IsNew;
        public readonly string Display;
        public readonly double Weight;
        public readonly int MaxStack;
        public readonly string Source;

        public ItemValue(
            string defId,
            ItemCategory category,
            double value,
            bool isNew,
            string display,
            double weight,
            int maxStack,
            string source)
        {
            DefId = defId ?? string.Empty;
            Category = category;
            Value = value;
            IsNew = isNew;
            Display = display ?? string.Empty;
            Weight = weight;
            MaxStack = maxStack;
            Source = string.IsNullOrEmpty(source) ? "base" : source;
        }
    }
}
