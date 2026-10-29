// OutbreakSeedingPolicy.cs
// Scope: the collapse-budget rules the outbreak step used from uma-zombies' turning layer behind one seam.
//
// WHY THIS EXISTS: the pure model calls CollapseBudget.FractionForPhase/CollapseBudget.Owed and
// CollapsePicker.Pick, but those types live on feat/uma-zombies (Zombera.AI.Turning) and are not part of
// this worktree's Zombera.World assembly. Rather than link a foreign branch into game code, the model owns
// this small interface; the default implementation copies the linked rules exactly, including consuming one
// NextDouble() per pick, so popsim2d produces identical numbers with the turning files unlinked. When the
// turning layer lands, an adapter over the real CollapseBudget/CollapsePicker can replace the default.
//
// Unity-free on purpose: no UnityEngine usings, so the offline simulator keeps compiling these files.

using System;
using Zombera.Systems;

namespace Zombera.World.Population
{
    /// <summary>
    ///     How many people collapse today and which exposed person in a cell is drawn next. Small on purpose:
    ///     the model only needs the record-list subset of the turning layer's collapse rules.
    /// </summary>
    public interface IOutbreakSeedingPolicy
    {
        /// <summary>Fraction of the living population that collapses per day in a phase.</summary>
        float FractionForPhase(OutbreakPhase phase, float incipient, float escalating, float saturated);

        /// <summary>Collapses still owed today, as a non-negative count.</summary>
        int Owed(int liveCandidates, float fractionPerDay, float spawnRateMultiplier,
            float elapsedDayFraction, int doneToday);

        /// <summary>
        ///     Picks a position in a cell's exposed-person list. <paramref name="roll01" /> is the caller's
        ///     single uniform draw; a result below 0 means "no eligible candidate".
        /// </summary>
        int PickCellCandidate(int candidateCount, int currentPhase, double roll01);
    }

    /// <summary>
    ///     Exact copy of the rules popsim2d linked from CollapseBudget/CollapsePicker for this call shape:
    ///     every candidate in a cell is eligible, weight 1 and in list order, and the caller has already drawn
    ///     one <c>NextDouble()</c>. Kept allocation-free.
    /// </summary>
    public sealed class DefaultOutbreakSeedingPolicy : IOutbreakSeedingPolicy
    {
        public static readonly DefaultOutbreakSeedingPolicy Instance = new();

        private DefaultOutbreakSeedingPolicy()
        {
        }

        public float FractionForPhase(OutbreakPhase phase, float incipient, float escalating, float saturated)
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

        public int Owed(int liveCandidates, float fractionPerDay, float spawnRateMultiplier,
            float elapsedDayFraction, int doneToday)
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

        public int PickCellCandidate(int candidateCount, int currentPhase, double roll01)
        {
            if (candidateCount <= 0) return -1;

            // CollapsePicker.Pick over an all-eligible weight-1 list returns the first index whose cumulative
            // weight exceeds roll x total. With unit weights that is floor(roll x count); roll >= 1 falls
            // through to the last eligible candidate rather than returning -1.
            var roll = roll01;
            if (double.IsNaN(roll) || roll < 0.0) roll = 0.0;
            var target = roll >= 1.0 ? (double)candidateCount : roll * candidateCount;
            var index = (int)target;
            return index >= candidateCount ? candidateCount - 1 : index;
        }

        private static float ClampFraction(float value)
        {
            if (!(value > 0f)) return 0f;
            return value > 1f ? 1f : value;
        }
    }
}
