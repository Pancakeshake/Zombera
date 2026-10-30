// Deconstruct refund: 50% of the current tier's cost, ROUNDED DOWN per material (PLAN §4.5).
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>
    /// Refund for a completed piece being deconstructed. Each material count is
    /// floor(0.5 x count); a material whose half is below one unit refunds nothing.
    /// </summary>
    public static class DeconstructRefund
    {
        public const float RefundFraction = 0.5f;

        /// <summary>50% refund of a piece's current-tier cost.</summary>
        public static ItemCost[] Compute(BuildPieceDef def, int tier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return FromCost(def.CostAt(tier), RefundFraction);
        }

        /// <summary>Fractional refund rounded down per material; zero lines are dropped.</summary>
        public static ItemCost[] FromCost(ItemCost[] cost, float fraction)
        {
            if (cost == null || cost.Length == 0)
            {
                return Array.Empty<ItemCost>();
            }

            var safeFraction = fraction < 0f ? 0f : fraction;
            var result = new List<ItemCost>(cost.Length);
            for (var i = 0; i < cost.Length; i++)
            {
                var count = (int)MathF.Floor(safeFraction * cost[i].Count);
                if (count > 0)
                {
                    result.Add(new ItemCost(cost[i].ItemId, count));
                }
            }

            return result.ToArray();
        }
    }
}
