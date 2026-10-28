#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     Pure selection rules for UMA zombie bodies: which bodies this session loads, which body an ambient
    ///     spawn gets, and which body a dead unit's appearance resolves to.
    /// </summary>
    /// <remarks>
    ///     PURE AND DETERMINISTIC. No Unity object is touched, no global RNG is consumed and no string hash is
    ///     used, so the same inputs always produce the same answer. Randomness is always the caller's:
    ///     <see cref="SelectSessionSubset" /> takes a session seed and <see cref="PickWeighted" /> takes a
    ///     roll in [0,1). <see cref="PickWeighted" /> and <see cref="ClosestMatch" /> allocate nothing, because
    ///     they run on the spawn path.
    ///
    ///     SUBSET ENTRIES ARE POSITIONS IN <c>all</c>. Every method that takes <c>List&lt;int&gt; subset</c>
    ///     treats its values as indices into the same <paramref name="all" /> list, so a caller can keep one
    ///     subset buffer and reuse it for the whole session.
    /// </remarks>
    public static class ZombieBodySelector
    {
        /// <summary>Default per-session body budget from the performance section of the design.</summary>
        public const int DefaultSessionCap = 32;

        /// <summary>
        ///     Deterministic shuffle-and-take of up to <paramref name="cap" /> bodies for one session.
        ///     Writes positions in <paramref name="all" /> to <paramref name="output" /> and returns the count.
        /// </summary>
        /// <remarks>
        ///     With no more bodies than the cap, every body is returned in catalogue order: loading all of them
        ///     costs nothing extra, and a stable order keeps logs and prefab prewarm plans comparable.
        /// </remarks>
        public static int SelectSessionSubset(
            IReadOnlyList<BodyCandidate> all,
            int cap,
            int sessionSeed,
            List<int> output)
        {
            if (output == null) return 0;

            output.Clear();
            if (all == null || all.Count == 0 || cap <= 0) return 0;

            if (all.Count <= cap)
            {
                for (var i = 0; i < all.Count; i++) output.Add(i);
                return output.Count;
            }

            for (var i = 0; i < all.Count; i++) output.Add(i);

            // Partial Fisher-Yates: only the first <cap> slots need a partner, so the take is the prefix.
            var random = new System.Random(sessionSeed);
            for (var i = 0; i < cap; i++)
            {
                var j = i + random.Next(all.Count - i);
                (output[i], output[j]) = (output[j], output[i]);
            }

            output.RemoveRange(cap, output.Count - cap);
            return output.Count;
        }

        /// <summary>
        ///     Weighted pick within the session subset. Returns a position in <paramref name="all" />, or -1 when
        ///     the subset is empty or every candidate weighs zero.
        /// </summary>
        /// <remarks>
        ///     <paramref name="raceOrNull" /> filters the pool; when no candidate of that race is in the subset the
        ///     filter is dropped rather than failing, because a zombie must never be refused for lack of a body.
        ///     <paramref name="roll01" /> is supplied by the caller so the pick is reproducible.
        /// </remarks>
        public static int PickWeighted(
            IReadOnlyList<BodyCandidate> all,
            List<int> subset,
            string raceOrNull,
            double roll01)
        {
            if (all == null || subset == null || subset.Count == 0) return -1;

            var filterRace = !string.IsNullOrEmpty(raceOrNull);
            var total = filterRace ? SumWeights(all, subset, raceOrNull) : 0d;

            if (total <= 0d)
            {
                filterRace = false;
                total = SumWeights(all, subset, null);
            }

            if (total <= 0d) return -1;

            return PickAt(all, subset, filterRace ? raceOrNull : null, roll01, total);
        }

        /// <summary>
        ///     Closest catalogue body to a described appearance. Returns a position in <paramref name="all" />,
        ///     or -1 when the subset is empty.
        /// </summary>
        /// <remarks>
        ///     Scores in order: race (required while any candidate of that race exists), then Euclidean RGB skin
        ///     distance, then the number of wardrobe GUIDs in common. Ties go to the lower
        ///     <see cref="BodyCandidate.Index" />.
        /// </remarks>
        public static int ClosestMatch(
            IReadOnlyList<BodyCandidate> all,
            List<int> subset,
            string race,
            Color skin,
            string[] wardrobeGuids)
        {
            if (all == null || subset == null || subset.Count == 0) return -1;

            var requireRace = !string.IsNullOrEmpty(race) && HasRaceMatch(all, subset, race);

            var bestPosition = -1;
            var bestSkinDistance = 0f;
            var bestWardrobeOverlap = 0;
            var bestIndex = 0;

            for (var i = 0; i < subset.Count; i++)
            {
                var position = subset[i];
                if (!TryGetCandidate(all, position, out var candidate)) continue;
                if (requireRace && !RaceMatches(candidate.Race, race)) continue;

                var skinDistance = SkinDistanceSquared(candidate.Skin, skin);
                var wardrobeOverlap = CountSharedWardrobe(candidate.WardrobeGuids, wardrobeGuids);

                if (bestPosition >= 0 &&
                    !IsBetter(skinDistance, wardrobeOverlap, candidate.Index,
                        bestSkinDistance, bestWardrobeOverlap, bestIndex))
                    continue;

                bestPosition = position;
                bestSkinDistance = skinDistance;
                bestWardrobeOverlap = wardrobeOverlap;
                bestIndex = candidate.Index;
            }

            return bestPosition;
        }

        /// <summary>Position in <paramref name="all" /> of the first candidate with this body id, or -1.</summary>
        public static int FindBodyId(IReadOnlyList<BodyCandidate> all, string bodyId)
        {
            if (all == null || string.IsNullOrEmpty(bodyId)) return -1;

            for (var i = 0; i < all.Count; i++)
            {
                if (!string.Equals(all[i].BodyId, bodyId, StringComparison.OrdinalIgnoreCase)) continue;
                return all[i].Index;
            }

            return -1;
        }

        private static double SumWeights(
            IReadOnlyList<BodyCandidate> all,
            List<int> subset,
            string raceOrNull)
        {
            var total = 0d;

            for (var i = 0; i < subset.Count; i++)
            {
                if (!TryGetCandidate(all, subset[i], out var candidate)) continue;
                if (candidate.Weight <= 0f) continue;
                if (raceOrNull != null && !RaceMatches(candidate.Race, raceOrNull)) continue;

                total += candidate.Weight;
            }

            return total;
        }

        private static int PickAt(
            IReadOnlyList<BodyCandidate> all,
            List<int> subset,
            string raceOrNull,
            double roll01,
            double total)
        {
            var target = roll01 * total;
            if (target < 0d) target = 0d;

            var cumulative = 0d;
            var last = -1;

            for (var i = 0; i < subset.Count; i++)
            {
                var position = subset[i];
                if (!TryGetCandidate(all, position, out var candidate)) continue;
                if (candidate.Weight <= 0f) continue;
                if (raceOrNull != null && !RaceMatches(candidate.Race, raceOrNull)) continue;

                last = position;
                cumulative += candidate.Weight;

                if (target < cumulative) return position;
            }

            // A roll of exactly 1, or floating-point drift, lands on the final weighted candidate.
            return last;
        }

        private static bool HasRaceMatch(IReadOnlyList<BodyCandidate> all, List<int> subset, string race)
        {
            for (var i = 0; i < subset.Count; i++)
            {
                if (!TryGetCandidate(all, subset[i], out var candidate)) continue;
                if (RaceMatches(candidate.Race, race)) return true;
            }

            return false;
        }

        private static bool RaceMatches(string candidateRace, string race)
        {
            return !string.IsNullOrEmpty(candidateRace) &&
                   string.Equals(candidateRace, race, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBetter(
            float skinDistance,
            int wardrobeOverlap,
            int index,
            float bestSkinDistance,
            int bestWardrobeOverlap,
            int bestIndex)
        {
            if (skinDistance < bestSkinDistance) return true;
            if (skinDistance > bestSkinDistance) return false;
            if (wardrobeOverlap > bestWardrobeOverlap) return true;
            if (wardrobeOverlap < bestWardrobeOverlap) return false;
            return index < bestIndex;
        }

        private static float SkinDistanceSquared(Color a, Color b)
        {
            var red = a.r - b.r;
            var green = a.g - b.g;
            var blue = a.b - b.b;
            return red * red + green * green + blue * blue;
        }

        private static int CountSharedWardrobe(string[] candidateGuids, string[] queryGuids)
        {
            if (candidateGuids == null || queryGuids == null) return 0;

            var shared = 0;

            for (var i = 0; i < candidateGuids.Length; i++)
            {
                var guid = candidateGuids[i];
                if (string.IsNullOrEmpty(guid)) continue;

                for (var j = 0; j < queryGuids.Length; j++)
                {
                    if (!string.Equals(guid, queryGuids[j], StringComparison.Ordinal)) continue;
                    shared++;
                    break;
                }
            }

            return shared;
        }

        private static bool TryGetCandidate(
            IReadOnlyList<BodyCandidate> all,
            int position,
            out BodyCandidate candidate)
        {
            if ((uint)position < (uint)all.Count)
            {
                candidate = all[position];
                return true;
            }

            candidate = default;
            return false;
        }
    }
}
