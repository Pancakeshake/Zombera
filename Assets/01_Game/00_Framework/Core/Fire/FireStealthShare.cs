// Scope: F0 fire core - the 16-slot stealth light share selector.
using System;

namespace Zombera.Fire
{
    /// <summary>One logical fire light offered to the stealth light table.</summary>
    public readonly struct FireLightCandidate
    {
        public readonly int Id;

        public readonly bool IsBase;

        public readonly float DistanceSq;

        public FireLightCandidate(int id, bool isBase, float distanceSq)
        {
            Id = id;
            IsBase = isBase;
            DistanceSq = distanceSq;
        }
    }

    /// <summary>
    /// Chooses which fires get a stealth light entry. Base fires always come first in their input
    /// order; the remaining slots go to the nearest fires, ties broken by lower id.
    /// </summary>
    public static class FireStealthShare
    {
        public const int DefaultCapacity = 16;

        private const int MaxCandidates = 128;

        /// <summary>Writes selected ids into <paramref name="selectedIds"/> and returns the count.</summary>
        public static int Select(ReadOnlySpan<FireLightCandidate> candidates, int capacity, Span<int> selectedIds)
        {
            var limit = capacity;
            if (limit > selectedIds.Length) limit = selectedIds.Length;
            if (limit > candidates.Length) limit = candidates.Length;
            if (limit <= 0) return 0;

            var count = 0;
            for (var i = 0; i < candidates.Length && count < limit; i++)
            {
                if (!candidates[i].IsBase) continue;

                selectedIds[count] = candidates[i].Id;
                count++;
            }

            var slots = limit - count;
            if (slots <= 0) return count;
            if (slots > MaxCandidates) slots = MaxCandidates;

            Span<int> chosenIds = stackalloc int[MaxCandidates];
            Span<float> chosenDistances = stackalloc float[MaxCandidates];
            var chosen = 0;

            for (var i = 0; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                if (candidate.IsBase) continue;

                if (chosen < slots)
                {
                    Insert(chosenIds, chosenDistances, ref chosen, in candidate);
                    continue;
                }

                if (!IsBetter(in candidate, chosenIds[chosen - 1], chosenDistances[chosen - 1])) continue;

                chosen--;
                Insert(chosenIds, chosenDistances, ref chosen, in candidate);
            }

            for (var i = 0; i < chosen; i++)
            {
                selectedIds[count + i] = chosenIds[i];
            }

            return count + chosen;
        }

        private static void Insert(
            Span<int> ids,
            Span<float> distances,
            ref int count,
            in FireLightCandidate candidate)
        {
            var position = count;
            while (position > 0 && IsBetter(in candidate, ids[position - 1], distances[position - 1]))
            {
                ids[position] = ids[position - 1];
                distances[position] = distances[position - 1];
                position--;
            }

            ids[position] = candidate.Id;
            distances[position] = candidate.DistanceSq;
            count++;
        }

        private static bool IsBetter(in FireLightCandidate candidate, int otherId, float otherDistanceSq)
        {
            if (candidate.DistanceSq < otherDistanceSq) return true;
            if (candidate.DistanceSq > otherDistanceSq) return false;
            return candidate.Id < otherId;
        }
    }
}
