// Tier rules: HP multipliers, per-tier minutes, upgrade cost/minutes and deconstruct time
// (PLAN §4.3, §4.5, §6.1).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Tier table shared by the catalogue, repair and refunds.
    /// HP multipliers are the PLAN §4.5 values (T1..T4 = 1.0 / 2.2 / 3.4 / 4.5).
    /// </summary>
    public static class BuildTierTable
    {
        public const int MinTier = 1;
        public const int MaxTier = 4;

        /// <summary>Tier 0 is unused; index by absolute tier 1..4.</summary>
        private static readonly float[] HpMultipliers = { 0f, 1.0f, 2.2f, 3.4f, 4.5f };

        /// <summary>HP multiplier for a tier. Throws outside 1..4.</summary>
        public static float HpMultiplier(int tier)
        {
            RequireTier(tier);
            return HpMultipliers[tier];
        }

        /// <summary>
        /// Material class follows the tier directly (D3): T1 Wood, T2 ScrapMetal,
        /// T3 SheetMetal, T4 ConcreteBrick.
        /// </summary>
        public static MaterialClass MaterialClassForTier(int tier)
        {
            RequireTier(tier);
            return (MaterialClass)(tier - 1);
        }

        /// <summary>Max HP of a piece at a supported tier.</summary>
        public static float MaxHp(BuildPieceDef def, int tier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return def.MaxHpAt(tier);
        }

        /// <summary>
        /// Per-tier build minutes. The plan gives one buildMin per piece (at its lowest tier) and
        /// requires upgrade deltas, so tier minutes scale with that piece's own max-HP curve:
        /// minutes(tier) = buildMin * MaxHp(tier) / MaxHp(MinTier). No extra tuning constants.
        /// </summary>
        public static float BuildMinutesForTier(float baseBuildMinutes, float baseMaxHp, float tierMaxHp)
        {
            if (baseBuildMinutes <= 0f || baseMaxHp <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(baseBuildMinutes), "Base minutes and base HP must be positive.");
            }

            return baseBuildMinutes * (tierMaxHp / baseMaxHp);
        }

        /// <summary>Upgrade work = target-tier minutes minus current-tier minutes (PLAN §4.3).</summary>
        public static float UpgradeMinutes(BuildPieceDef def, int fromTier, int toTier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return def.UpgradeMinutes(fromTier, toTier);
        }

        /// <summary>Upgrade cost is the full target-tier cost (PLAN §4.3).</summary>
        public static ItemCost[] UpgradeCost(BuildPieceDef def, int toTier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return def.CostAt(toTier);
        }

        /// <summary>Deconstruct work = 0.5 x build minutes at the current tier (PLAN §6.1).</summary>
        public static float DeconstructMinutes(BuildPieceDef def, int tier)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return 0.5f * def.BuildMinutesAt(tier);
        }

        private static void RequireTier(int tier)
        {
            if (tier < MinTier || tier > MaxTier)
            {
                throw new ArgumentOutOfRangeException(nameof(tier), tier, "Tier must be 1..4.");
            }
        }
    }
}
