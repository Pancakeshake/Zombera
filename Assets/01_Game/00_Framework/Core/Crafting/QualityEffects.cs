// The one tier -> multiplier lookup (PLAN.md §5). Consumers read the tier; Crafting never edits stats.
namespace Zombera.Crafting
{
    public static class QualityEffects
    {
        private static readonly float[] DamageValues = { 0.8f, 1.0f, 1.1f, 1.2f, 1.35f };
        private static readonly float[] MaxConditionValues = { 0.8f, 1.0f, 1.1f, 1.2f, 1.35f };
        private static readonly float[] HealValues = { 0.8f, 1.0f, 1.15f, 1.3f, 1.5f };
        private static readonly float[] MealValues = { 0.8f, 1.0f, 1.1f, 1.2f, 1.3f };
        private static readonly float[] PriceValues = { 0.6f, 1.0f, 1.3f, 1.7f, 2.5f };
        private static readonly float[] ToolSpeedValues = { 0.9f, 1.0f, 1.05f, 1.1f, 1.15f };
        private static readonly string[] TierNames = { "Poor", "Common", "Good", "Excellent", "Masterwork" };

        public static float Damage(int tier)
        {
            return DamageValues[ClampTier(tier)];
        }

        public static float MaxCondition(int tier)
        {
            return MaxConditionValues[ClampTier(tier)];
        }

        public static float Heal(int tier)
        {
            return HealValues[ClampTier(tier)];
        }

        public static float Meal(int tier)
        {
            return MealValues[ClampTier(tier)];
        }

        public static float Price(int tier)
        {
            return PriceValues[ClampTier(tier)];
        }

        public static float ToolSpeed(int tier)
        {
            return ToolSpeedValues[ClampTier(tier)];
        }

        public static string TierName(int tier)
        {
            return TierNames[ClampTier(tier)];
        }

        public static int ClampTier(int tier)
        {
            if (tier < 0)
            {
                return 0;
            }

            return tier > 4 ? 4 : tier;
        }
    }
}
