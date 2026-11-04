// Repair maths (PLAN.md §10). Restores then lowers the condition ceiling; 0.3 floor on the 0-1 scale.
using System.Collections.Generic;
using Zombera.Characters;

namespace Zombera.Crafting
{
    public struct RepairResult
    {
        public float Condition;
        public float MaxCondition;
    }

    public static class RepairRules
    {
        public const float MaxConditionFloor = 0.3f;

        public static RepairResult Apply(float condition, float maxCondition, float level)
        {            var ceiling = CraftRules.Clamp(maxCondition, 0f, 1f);
            var current = CraftRules.Clamp(condition, 0f, ceiling);

            var eased = SkillProgressionCurve.Eased(level);
            var restore = (0.25f + (0.5f * eased)) * ceiling;
            current = current + restore;
            if (current > ceiling)
            {
                current = ceiling;
            }

            var loweredCeiling = ceiling * (1f - (0.08f * (1f - eased)));
            if (loweredCeiling < MaxConditionFloor)
            {
                loweredCeiling = MaxConditionFloor;
            }

            if (loweredCeiling > 1f)
            {
                loweredCeiling = 1f;
            }

            if (current > loweredCeiling)
            {
                current = loweredCeiling;
            }

            return new RepairResult { Condition = current, MaxCondition = loweredCeiling };
        }

        /// <summary>Repair grants 50% of the equivalent craft XP (PLAN.md §5).</summary>
        public static float RepairXp(RecipeDef recipe, float level, float repeatMultiplier)
        {
            return 0.5f * CraftRules.XpForCraft(recipe, level, repeatMultiplier);
        }

        /// <summary>
        ///     The repair target's own tag line identifies the item; it is never consumed. Every other
        ///     input line (scrap, cloth, gun parts) still is.
        /// </summary>
        public static void CollectConsumableInputs(RecipeDef recipe, List<IngredientLine> into)
        {
            if (into == null)
            {
                return;
            }

            into.Clear();
            if (recipe == null || recipe.Inputs == null)
            {
                return;
            }

            for (var i = 0; i < recipe.Inputs.Count; i++)
            {
                var line = recipe.Inputs[i];
                if (IsRepairTargetLine(recipe, line))
                {
                    continue;
                }

                into.Add(line);
            }
        }

        public static bool IsRepairTargetLine(RecipeDef recipe, IngredientLine line)
        {
            if (recipe == null || !recipe.IsRepair || !line.UsesTag)
            {
                return false;
            }

            for (var i = 0; i < recipe.RepairOf.Count; i++)
            {
                if (string.Equals(recipe.RepairOf[i], line.Tag, System.StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
