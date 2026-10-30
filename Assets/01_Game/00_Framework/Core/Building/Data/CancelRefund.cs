// Cancel refund: 100% below 10% progress, else 50% rounded down per material (PLAN §4.5).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Refund when a build/upgrade job is cancelled. Reserved materials come back in full while
    /// progress is below 10% (nothing meaningful was built); from 10% upwards only half the
    /// materials return, rounded down per material. progress == 0.10 is the "after" side.
    /// </summary>
    public static class CancelRefund
    {
        /// <summary>Progress strictly below this value refunds 100%.</summary>
        public const float FullRefundProgressThreshold = 0.10f;

        public const float LateRefundFraction = 0.5f;

        /// <summary>Refund for the reserved materials at the given progress (0..1).</summary>
        public static ItemCost[] Compute(ItemCost[] reservedMaterials, float progress01)
        {
            if (reservedMaterials == null || reservedMaterials.Length == 0)
            {
                return Array.Empty<ItemCost>();
            }

            if (progress01 < FullRefundProgressThreshold)
            {
                return (ItemCost[])reservedMaterials.Clone();
            }

            return DeconstructRefund.FromCost(reservedMaterials, LateRefundFraction);
        }
    }
}
