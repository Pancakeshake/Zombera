// Scope: pure hover/proximity ranking - no Physics, no Unity objects touched, so it is unit-testable offline.
namespace Zombera.Interaction
{
    /// <summary>One raycast hit as the ranking needs it. <see cref="SourceIndex" /> is the raw hit-buffer slot.</summary>
    public readonly struct InteractionHitInfo
    {
        public readonly int SourceIndex;
        public readonly int ColliderId;
        public readonly float Distance;
        public readonly bool IsTrigger;
        public readonly bool IsCutAway;

        public InteractionHitInfo(int sourceIndex, int colliderId, float distance, bool isTrigger, bool isCutAway)
        {
            SourceIndex = sourceIndex;
            ColliderId = colliderId;
            Distance = distance;
            IsTrigger = isTrigger;
            IsCutAway = isCutAway;
        }
    }

    /// <summary>One provider claim, addressed by index into the sorted hit list.</summary>
    public readonly struct InteractionClaimInfo
    {
        public readonly int HitIndex;
        public readonly int Priority;

        public InteractionClaimInfo(int hitIndex, int priority)
        {
            HitIndex = hitIndex;
            Priority = priority;
        }
    }

    public static class InteractionRanking
    {
        /// <summary>Insertion sort: the hit buffer is 32 entries at most, and allocation is not allowed.</summary>
        public static void SortHitsByDistance(InteractionHitInfo[] hits, int count)
        {
            if (hits == null) return;

            var limit = count < hits.Length ? count : hits.Length;
            for (var i = 1; i < limit; i++)
            {
                var item = hits[i];
                var j = i - 1;
                while (j >= 0 && hits[j].Distance > item.Distance)
                {
                    hits[j + 1] = hits[j];
                    j--;
                }

                hits[j + 1] = item;
            }
        }

        /// <summary>
        ///     Index of the first non-trigger hit that the cut-away shell does not hide; it blocks everything
        ///     behind it. Returns <paramref name="count" /> when no hit blocks.
        /// </summary>
        public static int FindOccluderIndex(InteractionHitInfo[] hits, int count)
        {
            if (hits == null) return 0;

            var limit = count < hits.Length ? count : hits.Length;
            for (var i = 0; i < limit; i++)
            {
                if (hits[i].IsTrigger || hits[i].IsCutAway) continue;
                return i;
            }

            return limit;
        }

        /// <summary>
        ///     Nearest claimed hit wins, asking higher priority first on the same collider. Cut-away hits are
        ///     skipped entirely and a non-trigger hit blocks every claim behind it. Returns a claim index, or -1.
        /// </summary>
        public static int PickHoverClaim(InteractionHitInfo[] hits, int hitCount, InteractionClaimInfo[] claims, int claimCount)
        {
            if (hits == null || claims == null) return -1;

            var occluder = FindOccluderIndex(hits, hitCount);
            var limit = occluder < hitCount ? occluder : hitCount - 1;
            for (var hitIndex = 0; hitIndex <= limit; hitIndex++)
            {
                if (hits[hitIndex].IsCutAway) continue;

                var bestClaim = -1;
                var bestPriority = int.MinValue;
                for (var c = 0; c < claimCount; c++)
                {
                    if (claims[c].HitIndex != hitIndex || claims[c].Priority <= bestPriority) continue;

                    bestPriority = claims[c].Priority;
                    bestClaim = c;
                }

                if (bestClaim >= 0) return bestClaim;
            }

            return -1;
        }

        /// <summary>Proximity order: ForceWin, then facing angle, then distance, then provider priority.</summary>
        public static bool IsBetterProximity(in InteractionCandidate candidate, in InteractionCandidate best)
        {
            if (candidate.ForceWin != best.ForceWin) return candidate.ForceWin;
            if (candidate.FacingAngle < best.FacingAngle) return true;
            if (candidate.FacingAngle > best.FacingAngle) return false;
            if (candidate.Distance < best.Distance) return true;
            if (candidate.Distance > best.Distance) return false;

            return InteractionTargetRegistry.PriorityOf(candidate.Provider) >
                   InteractionTargetRegistry.PriorityOf(best.Provider);
        }
    }
}
