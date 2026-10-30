using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class ItemDef
    {
        private readonly string[] _tags;

        public ItemDef(
            string id,
            string displayName,
            ItemCategory category,
            string[] tags,
            float weightKg,
            float volumeL,
            bool stackable,
            int maxStack,
            int maxDurability,
            int toolTier,
            int economyValue,
            string wardrobeSlot,
            string recipeBaseName,
            float carryBonusKg,
            EquipSlotHint equipSlotHint)
        {
            Id = id ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            Category = category;
            _tags = tags ?? Array.Empty<string>();
            WeightKg = weightKg;
            VolumeL = volumeL;
            Stackable = stackable;
            MaxStack = maxStack;
            MaxDurability = maxDurability;
            ToolTier = toolTier;
            EconomyValue = economyValue;
            WardrobeSlot = wardrobeSlot ?? string.Empty;
            RecipeBaseName = recipeBaseName ?? string.Empty;
            CarryBonusKg = carryBonusKg;
            EquipSlotHint = equipSlotHint;
        }

        public string Id { get; }
        public string DisplayName { get; }
        public ItemCategory Category { get; }
        public IReadOnlyList<string> Tags { get { return _tags; } }
        public float WeightKg { get; }
        public float VolumeL { get; }
        public bool Stackable { get; }
        public int MaxStack { get; }
        public int MaxDurability { get; }
        public int ToolTier { get; }
        public int EconomyValue { get; }
        public string WardrobeSlot { get; }
        public string RecipeBaseName { get; }
        public float CarryBonusKg { get; }
        public EquipSlotHint EquipSlotHint { get; }

        public bool HasTag(string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return false;
            }

            for (var i = 0; i < _tags.Length; i++)
            {
                if (string.Equals(_tags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
