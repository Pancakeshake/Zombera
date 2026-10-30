// Repair bill and repair work from the missing-HP fraction (PLAN §4.5 / §6.1).
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>
    /// Repair cost = missingHpFraction x 50% of the current tier's cost, same materials.
    /// ROUNDING RULE: each material count is rounded UP (ceiling). A repair always spends at
    /// least one unit of every material in the row while HP is missing, so a 1 HP scratch cannot
    /// be repaired for free; no line is dropped while the fraction is positive.
    /// Repair time = missingHpFraction x 50% x build minutes at the current tier.
    /// </summary>
    public static class RepairCost
    {
        public const float CostFraction = 0.5f;
        public const float MinutesFraction = 0.5f;

        /// <summary>Repair bill for a current HP value; empty when the piece is at full HP.</summary>
        public static ItemCost[] FromHp(BuildPieceDef def, int tier, float currentHp)
        {
            var maxHp = RequireMaxHp(def, tier);
            var safeHp = currentHp < 0f ? 0f : currentHp;
            return FromMissingFraction(def, tier, 1f - (safeHp / maxHp));
        }

        /// <summary>Repair bill for a missing-HP fraction (clamped to 0..1), rounded up per material.</summary>
        public static ItemCost[] FromMissingFraction(BuildPieceDef def, int tier, float missingHpFraction)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            var cost = def.CostAt(tier);
            var fraction = Clamp01(missingHpFraction);
            if (fraction <= 0f)
            {
                return Array.Empty<ItemCost>();
            }

            var result = new List<ItemCost>(cost.Length);
            for (var i = 0; i < cost.Length; i++)
            {
                var count = (int)MathF.Ceiling(fraction * CostFraction * cost[i].Count);
                if (count > 0)
                {
                    result.Add(new ItemCost(cost[i].ItemId, count));
                }
            }

            return result.ToArray();
        }

        /// <summary>Repair work in game-minutes: missing fraction x 50% x current-tier build minutes.</summary>
        public static float Minutes(BuildPieceDef def, int tier, float missingHpFraction)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return Clamp01(missingHpFraction) * MinutesFraction * def.BuildMinutesAt(tier);
        }

        /// <summary>Repair work from a current HP value.</summary>
        public static float MinutesFromHp(BuildPieceDef def, int tier, float currentHp)
        {
            var maxHp = RequireMaxHp(def, tier);
            var safeHp = currentHp < 0f ? 0f : currentHp;
            return Minutes(def, tier, 1f - (safeHp / maxHp));
        }

        private static float RequireMaxHp(BuildPieceDef def, int tier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            var maxHp = def.MaxHpAt(tier);
            if (maxHp <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(tier), "Tier has no max HP.");
            }

            return maxHp;
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f)
            {
                return 0f;
            }

            return value >= 1f ? 1f : value;
        }
    }
}
