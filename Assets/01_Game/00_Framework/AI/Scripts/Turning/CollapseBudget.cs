// CollapseBudget.cs
// Pure daily collapse budget: how many NPCs are owed a collapse today, and which fraction of the
// population collapses in each outbreak phase. No scene state and no Unity runtime APIs.

#region

using System;
using Zombera.Systems;

#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Stateless arithmetic behind the outbreak collapse budget. The caller supplies every input, so
    ///     the whole rule is testable without a scene and allocates nothing.
    /// </summary>
    public static class CollapseBudget
    {
        /// <summary>
        ///     Collapses still owed today, as
        ///     <c>max(0, ceil(live x fraction x multiplier x clamp01(elapsed)) - doneToday)</c>.
        /// </summary>
        /// <remarks>
        ///     <paramref name="elapsedDayFraction" /> is clamped to [0, 1]; NaN or a non-positive value owes
        ///     nothing, and a non-positive fraction or multiplier owes nothing. A result that would overflow
        ///     <see cref="int" /> saturates instead of wrapping.
        /// </remarks>
        public static int Owed(
            int liveCandidates,
            float fractionPerDay,
            float spawnRateMultiplier,
            float elapsedDayFraction,
            int doneToday)
        {
            if (liveCandidates <= 0) return 0;
            if (!(fractionPerDay > 0f) || float.IsNaN(fractionPerDay)) return 0;
            if (!(spawnRateMultiplier > 0f) || float.IsNaN(spawnRateMultiplier)) return 0;
            if (!(elapsedDayFraction > 0f) || float.IsNaN(elapsedDayFraction)) return 0;

            var elapsed = elapsedDayFraction > 1f ? 1f : elapsedDayFraction;

            // Float arithmetic, deliberately: the caller's inputs are floats, and 100 x 0.10f must be 10
            // (ceil 10), not 10.000000149 rounded up to 11.
            var raw = liveCandidates * fractionPerDay * spawnRateMultiplier * elapsed;
            if (float.IsNaN(raw) || raw <= 0f) return 0;

            var owed = raw >= int.MaxValue ? int.MaxValue : (int)Math.Ceiling(raw);
            var remaining = owed - doneToday;
            return remaining > 0 ? remaining : 0;
        }

        /// <summary>Fraction of the living candidate population that collapses per day in a phase.</summary>
        /// <remarks>
        ///     Dormant is always zero, whatever the configured fractions say. Configured values are clamped
        ///     to [0, 1], so a bad inspector value can never make the budget run backwards.
        /// </remarks>
        public static float FractionForPhase(
            OutbreakPhase phase,
            float incipient,
            float escalating,
            float saturated)
        {
            switch (phase)
            {
                case OutbreakPhase.Dormant:
                    return 0f;

                case OutbreakPhase.Incipient:
                    return ClampFraction(incipient);

                case OutbreakPhase.Escalating:
                    return ClampFraction(escalating);

                case OutbreakPhase.Saturated:
                    return ClampFraction(saturated);

                default:
                    return 0f;
            }
        }

        private static float ClampFraction(float value)
        {
            if (!(value > 0f)) return 0f;
            return value > 1f ? 1f : value;
        }
    }
}
