using System;

namespace Zombera.Inventory
{
    public sealed class LootRuleModifier
    {
        public LootRuleModifier(
            OutbreakStage stage,
            ItemCategory? category,
            string tag,
            float quantityMultiplier,
            float chanceMultiplier,
            int qualityShift)
        {
            Stage = stage;
            Category = category;
            Tag = tag ?? string.Empty;
            QuantityMultiplier = quantityMultiplier < 0f ? 0f : quantityMultiplier;
            ChanceMultiplier = chanceMultiplier < 0f ? 0f : chanceMultiplier;
            QualityShift = qualityShift;
        }

        public OutbreakStage Stage { get; }
        public ItemCategory? Category { get; }
        public string Tag { get; }
        public float QuantityMultiplier { get; }
        public float ChanceMultiplier { get; }
        public int QualityShift { get; }

        public bool Matches(OutbreakStage stage, ItemDef def)
        {
            if (stage != Stage || def == null)
            {
                return false;
            }

            if (Category.HasValue && Category.Value != def.Category)
            {
                return false;
            }

            return Tag.Length == 0 || def.HasTag(Tag);
        }

        public static LootRuleModifier ForStage(
            OutbreakStage stage,
            float quantityMultiplier,
            float chanceMultiplier)
        {
            return new LootRuleModifier(stage, null, string.Empty, quantityMultiplier, chanceMultiplier, 0);
        }
    }
}
