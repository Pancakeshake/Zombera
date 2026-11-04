// Turning one item id into a food candidate, and the one seam for cooked-meal quality.
namespace Zombera.Needs
{
    public static class FoodCandidateRules
    {
        /// <summary>
        ///     One candidate for a known food id. False when the table has no row for it, which is how
        ///     a non-food stack (a tool, a material) is rejected without the caller knowing the table.
        /// </summary>
        public static bool TryCreate(FoodTable table, string itemId, bool inBag, out FoodCandidate candidate)
        {
            candidate = default;
            if (table == null || !table.TryGet(itemId, out var value))
            {
                return false;
            }

            candidate = new FoodCandidate
            {
                ItemId = value.Id,
                Kcal = value.Kcal,
                WaterL = value.WaterL,
                Dirty = value.Dirty,
                InBag = inBag
            };
            return true;
        }

        /// <summary>
        ///     Cooked-meal quality multiplier. Core/Crafting is not on this branch, so every quality
        ///     tier is worth 1.0 today; when <c>QualityEffects.Meal(tier)</c> lands, this is the only
        ///     method that has to change.
        /// </summary>
        public static float MealQualityMultiplier(int qualityTier)
        {
            return 1f;
        }
    }
}
