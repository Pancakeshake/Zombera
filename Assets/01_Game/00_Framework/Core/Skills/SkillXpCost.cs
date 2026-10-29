// Shared front-loaded skill XP cost (Melee + Shooting), generic: no weapon or melee names.
using System;

namespace Zombera.Characters
{
    /// <summary>
    /// User-approved decision 1: <c>xpToNext(level) = round(6 + 100 * SkillProgressionCurve.Eased(level))</c>
    /// for levels 1..99, and 0 at level 100. Weapon Handling links this file for Shooting, so it must
    /// stay skill-agnostic.
    /// </summary>
    public static class SkillXpCost
    {
        public const int MinLevel = 1;
        public const int MaxLevel = 100;
        public const float XpCostBase = 6f;
        public const float XpCostScale = 100f;

        /// <summary>XP needed to go from <paramref name="level"/> to the next; 0 at level 100 or above.</summary>
        public static int XpToNext(int level)
        {
            if (level >= MaxLevel)
            {
                return 0;
            }

            var clamped = level < MinLevel ? MinLevel : level;
            var eased = SkillProgressionCurve.Eased(clamped);
            return (int)Math.Round(XpCostBase + (XpCostScale * eased), MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Total XP to climb from level 1 to <paramref name="level"/>, i.e. the sum of the costs of
        /// levels 1..level-1. Level 1 is 0; level 100 is the full curve.
        /// </summary>
        public static int CumulativeXp(int level)
        {
            var target = level < MinLevel ? MinLevel : level;
            if (target > MaxLevel)
            {
                target = MaxLevel;
            }

            var total = 0;
            for (var current = MinLevel; current < target; current++)
            {
                total += XpToNext(current);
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

            return (int)Math.Round(CumulativeXp(level) / xpPerHit, MidpointRounding.AwayFromZero);
        }
    }
}
