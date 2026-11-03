// Scope: daily rescue-raid chance for a faction whose people the player holds.
namespace Zombera.Prison
{
    /// <summary>Pure daily rescue chance, checked once per game day.</summary>
    public static class RescueRules
    {
        /// <summary>Chance of a rescue raid today, 0 to the tuning cap.</summary>
        public static float DailyChance(
            PrisonRank highestRankHeld,
            float daysHeld,
            float distanceMeters,
            bool escapeeReturned,
            PrisonTuning t)
        {
            var rankMultiplier = RankMultiplierOf(highestRankHeld, t);
            var daysFactor = 1f + (t.RescueDaysPerStep * daysHeld);
            if (daysFactor > t.RescueDaysFactorMax)
            {
                daysFactor = t.RescueDaysFactorMax;
            }

            var escapeeFactor = escapeeReturned ? t.RescueEscapeeMultiplier : 1f;
            var distanceFactor = 1f;
            if (distanceMeters > t.RescueFullDistance)
            {
                distanceFactor = t.RescueFullDistance / distanceMeters;
            }

            var chance = t.RescueBasePerDay * rankMultiplier * daysFactor * escapeeFactor * distanceFactor;
            return Clamp(chance, 0f, t.RescueMaxPerDay);
        }

        /// <summary>Rolls the daily rescue chance.</summary>
        public static bool RollDaily(
            PrisonRank highestRankHeld,
            float daysHeld,
            float distanceMeters,
            bool escapeeReturned,
            PrisonTuning t,
            Zombera.Core.IRandomSource rng)
        {
            return rng.NextFloat01() < DailyChance(highestRankHeld, daysHeld, distanceMeters, escapeeReturned, t);
        }

        private static float RankMultiplierOf(PrisonRank rank, PrisonTuning t)
        {
            var index = (int)rank;
            if (index < 0)
            {
                index = 0;
            }
            else if (index >= t.RescueRankMultiplier.Length)
            {
                index = t.RescueRankMultiplier.Length - 1;
            }

            return t.RescueRankMultiplier[index];
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
