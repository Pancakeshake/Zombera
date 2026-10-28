// CollapsePicker.cs
// Pure weighted draw over the eligible collapse candidates. Allocation-free: indexed loops only, no
// LINQ, no enumerator boxes and no temporary list.

#region

using System.Collections.Generic;

#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Seeded weighted draw used by the collapse director. Eligibility is decided here so a caller
    ///     cannot accidentally collapse the player, the squad, a story NPC or a body that already fell.
    /// </summary>
    public static class CollapsePicker
    {
        /// <summary>
        ///     Returns the drawn candidate's <see cref="CollapseCandidateData.Index" />, or <c>-1</c> when
        ///     nobody is eligible.
        /// </summary>
        /// <remarks>
        ///     A candidate is eligible when it is not the player, is not a squad member unless
        ///     <paramref name="allowSquad" /> is set, is not exempt, has reached its earliest phase, has not
        ///     collapsed yet, has a positive finite weight, and is at least
        ///     <paramref name="minPlayerDistance" /> away. <paramref name="roll01" /> is clamped to [0, 1);
        ///     the value 1 falls through to the last eligible candidate rather than returning -1.
        /// </remarks>
        public static int Pick(
            IReadOnlyList<CollapseCandidateData> candidates,
            int currentPhase,
            bool allowSquad,
            float minPlayerDistance,
            double roll01)
        {
            if (candidates == null || candidates.Count == 0) return -1;

            var minSqr = minPlayerDistance > 0f ? (double)minPlayerDistance * minPlayerDistance : 0.0;
            var total = TotalEligibleWeight(candidates, currentPhase, allowSquad, minSqr);

            if (!(total > 0.0)) return -1;

            var roll = roll01;
            if (double.IsNaN(roll) || roll < 0.0) roll = 0.0;

            var target = roll >= 1.0 ? total : roll * total;
            return DrawIndex(candidates, currentPhase, allowSquad, minSqr, target);
        }

        private static double TotalEligibleWeight(
            IReadOnlyList<CollapseCandidateData> candidates,
            int currentPhase,
            bool allowSquad,
            double minSqr)
        {
            var total = 0.0;

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (IsEligible(in candidate, currentPhase, allowSquad, minSqr)) total += candidate.Weight;
            }

            return total;
        }

        private static int DrawIndex(
            IReadOnlyList<CollapseCandidateData> candidates,
            int currentPhase,
            bool allowSquad,
            double minSqr,
            double target)
        {
            var cumulative = 0.0;
            var lastEligible = -1;

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!IsEligible(in candidate, currentPhase, allowSquad, minSqr)) continue;

                // Return the caller's opaque Index, not the list position: this is the slot the director
                // assigned when it snapshotted the candidate, and it survives a reshaped list.
                lastEligible = candidate.Index;
                cumulative += candidate.Weight;
                if (target < cumulative) return candidate.Index;
            }

            return lastEligible;
        }

        private static bool IsEligible(
            in CollapseCandidateData candidate,
            int currentPhase,
            bool allowSquad,
            double minSqr)
        {
            if (candidate.IsPlayer) return false;
            if (candidate.IsSquad && !allowSquad) return false;
            if (candidate.Exempt) return false;
            if (candidate.AlreadyCollapsed) return false;
            if (candidate.EarliestPhase > currentPhase) return false;
            if (!(candidate.Weight > 0f) || float.IsNaN(candidate.Weight) || float.IsInfinity(candidate.Weight))
                return false;

            return candidate.SqrDistanceToPlayer >= minSqr;
        }
    }
}
