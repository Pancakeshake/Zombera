// Per-unit repeat-craft XP falloff (PLAN.md §5). Schedule is 100/60/30/10%, then FLOORS at 10%:
// it never reaches 0, so a long Count bill keeps training slowly. There is NO idle timer — only a
// different completed recipe resets the ring.
using System;

namespace Zombera.Crafting
{
    public sealed class RepeatCraftFalloff
    {
        private static readonly float[] AwardMultipliers = { 1f, 0.6f, 0.3f, 0.1f };

        private string _currentRecipeId;
        private int _count;

        public string CurrentRecipeId
        {
            get { return _currentRecipeId; }
        }

        public int CurrentCount
        {
            get { return _count; }
        }

        /// <summary>Multiplier for the next completion of <paramref name="recipeId"/>; no allocation.</summary>
        public float NextMultiplier(string recipeId)
        {
            if (!string.Equals(_currentRecipeId, recipeId, StringComparison.Ordinal))
            {
                _currentRecipeId = recipeId;
                _count = 0;
            }

            _count++;
            var index = _count - 1;
            return index < AwardMultipliers.Length
                ? AwardMultipliers[index]
                : AwardMultipliers[AwardMultipliers.Length - 1];
        }

        public void Reset()
        {
            _currentRecipeId = null;
            _count = 0;
        }

        /// <summary>Schedule value for a one-based repeat number (1 -> 1.0, 4+ -> 0.1 floor).</summary>
        public static float MultiplierForRepeat(int repeatNumber)
        {
            if (repeatNumber <= 1)
            {
                return AwardMultipliers[0];
            }

            var index = repeatNumber - 1;
            return index < AwardMultipliers.Length
                ? AwardMultipliers[index]
                : AwardMultipliers[AwardMultipliers.Length - 1];
        }
    }
}
