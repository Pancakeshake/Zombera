// Shared front-loaded skill XP cost, generic: no weapon or melee names.
using System;

namespace Zombera.Characters
{
    /// <summary>
    /// PLAN.md §10, 2026-11-03: every trainable stat uses <c>round(scale × 1.072^(L−1))</c> for levels
    /// 1..99, and 0 at level 100. The per-key scale lives in <see cref="SkillXpScales" />. Weapon
    /// Handling links this file for Shooting, so it must stay skill-agnostic.
    /// </summary>
    public static class SkillXpCost
    {
        public const int MinLevel = 1;
        public const int MaxLevel = 100;
        public const double XpCostScale = 339.0;
        public const double XpCostGrowth = 1.072;

        /// <summary>XP needed to go from <paramref name="level"/> to the next; 0 at level 100 or above.</summary>
        public static int XpToNext(int level)
        {
            return XpToNext(level, XpCostScale);
        }

        /// <summary>XP needed at <paramref name="scale"/> to go from <paramref name="level"/> to the next.</summary>
        public static int XpToNext(int level, double scale)
        {
            if (level >= MaxLevel)
            {
                return 0;
            }

            var clamped = level < MinLevel ? MinLevel : level;
            return (int)Math.Round(
                scale * Math.Pow(XpCostGrowth, clamped - 1), MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Total XP to climb from level 1 to <paramref name="level"/>, i.e. the sum of the costs of
        /// levels 1..level-1. Level 1 is 0; level 100 is the full curve.
        /// </summary>
        public static int CumulativeXp(int level)
        {
            return CumulativeXp(level, XpCostScale);
        }

        /// <summary>
        /// Total XP at <paramref name="scale"/> to climb from level 1 to <paramref name="level"/>, i.e.
        /// the sum of the costs of levels 1..level-1.
        /// </summary>
        public static int CumulativeXp(int level, double scale)
        {
            var target = level < MinLevel ? MinLevel : level;
            if (target > MaxLevel)
            {
                target = MaxLevel;
            }

            var total = 0;
            for (var current = MinLevel; current < target; current++)
            {
                total += XpToNext(current, scale);
            }

            return total;
        }

        /// <summary>Confirmed hits of <paramref name="xpPerHit"/> XP needed to reach <paramref name="level"/>.</summary>
        public static int HitsToReach(int level, float xpPerHit)
        {
            if (xpPerHit <= 0f)
            {
                return 0;
            }

            var cumulative = CumulativeXp(level);
            return (int)Math.Round(cumulative / xpPerHit, MidpointRounding.AwayFromZero);
        }
    }
}
