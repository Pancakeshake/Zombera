// Scope: roaming groups design §5 far resolution: a seeded square-law fight between two groups in data. Pure C#, no Unity objects.
using System;

namespace Zombera.Factions
{
    /// <summary>One far fight's result. Losses are counts; the caller picks which ids die, seeded.</summary>
    public readonly struct RoamingFightOutcome
    {
        public readonly bool AWins;
        public readonly int LossesA;
        public readonly int LossesB;

        public RoamingFightOutcome(bool aWins, int lossesA, int lossesB)
        {
            AWins = aWins;
            LossesA = lossesA;
            LossesB = lossesB;
        }
    }

    /// <summary>
    /// Shared far-resolution rules (roaming groups design §4-§5). Population calls it from its data tick when
    /// two groups meet; the horde layer supplies zombie strength through <see cref="HordeStrength"/>.
    /// </summary>
    public static class RoamingEncounterRules
    {
        /// <summary>Strength of one zombie before aggression. Provisional until calibrated (UMA Zombies).</summary>
        public const float ZombieWeight = 0.05f;

        /// <summary>Foot detection range in data, metres (§4).</summary>
        public const float DetectionMetres = 120f;

        /// <summary>A side under this share of the other's strength re-routes away instead of fighting (§4).</summary>
        public const float AvoidRatio = 0.5f;

        public static float HordeStrength(int members, float aggression) => members * ZombieWeight * aggression;

        /// <summary>True when two groups in range fight: their factions are Hostile and neither side is weak enough to avoid.</summary>
        public static bool Engages(FactionRelation relation, float strengthA, float strengthB)
        {
            if (relation != FactionRelation.Hostile || strengthA <= 0f || strengthB <= 0f) return false;
            return Math.Min(strengthA, strengthB) >= AvoidRatio * Math.Max(strengthA, strengthB);
        }

        /// <summary>
        /// Side A wins with probability A² / (A² + B²). The loser loses 60-100% of its members; the winner loses
        /// floor(30% × loser strength / winner strength) of its members and always keeps at least one.
        /// </summary>
        public static RoamingFightOutcome Resolve(float strengthA, float strengthB, int membersA, int membersB, ulong seed)
        {
            var state = seed;
            double a2 = (double)strengthA * strengthA;
            double b2 = (double)strengthB * strengthB;
            bool aWins = Unit(ref state) < a2 / (a2 + b2);
            int loserMembers = aWins ? membersB : membersA;
            int winnerMembers = aWins ? membersA : membersB;
            int loserLoss = Clamp((int)Math.Round(loserMembers * (0.6 + 0.4 * Unit(ref state)), MidpointRounding.AwayFromZero), 0, loserMembers);
            double ratio = aWins ? (double)strengthB / strengthA : (double)strengthA / strengthB;
            int winnerLoss = Clamp((int)Math.Floor(winnerMembers * 0.3 * ratio), 0, Math.Max(0, winnerMembers - 1));
            return aWins
                ? new RoamingFightOutcome(true, winnerLoss, loserLoss)
                : new RoamingFightOutcome(false, loserLoss, winnerLoss);
        }

        /// <summary>splitmix64 step, the same stream shape as the population rolls.</summary>
        public static ulong Next(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static double Unit(ref ulong state) => (Next(ref state) >> 11) * (1.0 / (1UL << 53));

        private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    }
}
