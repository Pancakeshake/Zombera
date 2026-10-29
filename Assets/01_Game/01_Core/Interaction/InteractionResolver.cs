// Scope: the one owner of E. Hover first (one NonAlloc raycast, cut-away skipped, the first solid hit blocks
// everything behind it), then proximity (ForceWin, angle, distance, priority). No MonoBehaviour, no per-press alloc.
using System;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.Interaction
{
    public static class InteractionResolver
    {
        private const int HitCapacity = 32;
        private const int ClaimCapacity = 256;
        private const float MaxHoverDistance = 500f;

        private static readonly RaycastHit[] HitBuffer = new RaycastHit[HitCapacity];
        private static readonly InteractionHitInfo[] HitInfos = new InteractionHitInfo[HitCapacity];
        private static readonly InteractionClaimInfo[] ClaimInfos = new InteractionClaimInfo[ClaimCapacity];
        private static readonly InteractionCandidate[] ClaimCandidates = new InteractionCandidate[ClaimCapacity];
        private static readonly IInteractionTargetProvider[] ProviderBuffer =
            new IInteractionTargetProvider[32];

        private static bool _loggedFullBuffer;

        /// <summary>Raised at the start of every E press, before any resolution (e.g. to cancel a pending walk).</summary>
        public static event Action<InteractionQuery> InteractPressed;

        public static bool HasPending => InteractionPending.IsActive;

        public static bool TryHandlePress(in InteractionQuery query)
        {
            InteractionPending.Cancel();

            var pressed = InteractPressed;
            if (pressed != null) pressed(query);

            InteractionCandidate candidate;
            if (!TryResolveHover(in query, out candidate) && !TryResolveProximity(in query, out candidate)) return false;

            var provider = candidate.Provider;
            return provider != null && provider.Execute(in candidate, in query);
        }

        public static void CancelPending()
        {
            InteractionPending.Cancel();
        }

        public static void TickPending()
        {
            InteractionPending.Tick();
        }

        private static bool TryResolveHover(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            if (!query.PointerValid) return false;

            var hitCount = Physics.RaycastNonAlloc(query.PointerRay, HitBuffer, MaxHoverDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            if (hitCount <= 0) return false;

            if (hitCount >= HitCapacity) LogFullBufferOnce();

            var count = hitCount < HitCapacity ? hitCount : HitCapacity;
            for (var i = 0; i < count; i++)
            {
                var hit = HitBuffer[i];
                var collider = hit.collider;
                var instanceId = collider == null ? 0 : collider.GetInstanceID();
                HitInfos[i] = new InteractionHitInfo(i, instanceId, hit.distance, collider != null && collider.isTrigger,
                    HouseCutawayRaycastFilter.Contains(instanceId));
            }

            InteractionRanking.SortHitsByDistance(HitInfos, count);

            var providerCount = InteractionTargetRegistry.CopyByPriority(ProviderBuffer);
            var occluder = InteractionRanking.FindOccluderIndex(HitInfos, count);
            var limit = occluder < count ? occluder : count - 1;
            var claimCount = 0;
            for (var hitIndex = 0; hitIndex <= limit; hitIndex++)
            {
                if (HitInfos[hitIndex].IsCutAway) continue;

                var source = HitInfos[hitIndex].SourceIndex;
                for (var p = 0; p < providerCount && claimCount < ClaimCapacity; p++)
                {
                    var provider = ProviderBuffer[p];
                    if (provider == null) continue;
                    if (!provider.TryClaimHit(in HitBuffer[source], in query, out var claimed)) continue;

                    if (claimed.Provider == null) claimed.Provider = provider;
                    ClaimInfos[claimCount] = new InteractionClaimInfo(hitIndex, provider.Priority);
                    ClaimCandidates[claimCount] = claimed;
                    claimCount++;
                }
            }

            var chosen = InteractionRanking.PickHoverClaim(HitInfos, count, ClaimInfos, claimCount);
            if (chosen < 0) return false;

            candidate = ClaimCandidates[chosen];
            return true;
        }

        private static bool TryResolveProximity(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            var providerCount = InteractionTargetRegistry.CopyByPriority(ProviderBuffer);
            var found = false;
            for (var p = 0; p < providerCount; p++)
            {
                var provider = ProviderBuffer[p];
                if (provider == null) continue;
                if (!provider.TryGetNearest(in query, out var nearest)) continue;

                if (nearest.Provider == null) nearest.Provider = provider;
                if (found && !InteractionRanking.IsBetterProximity(in nearest, in candidate)) continue;

                candidate = nearest;
                found = true;
            }

            return found;
        }

        private static void LogFullBufferOnce()
        {
            if (_loggedFullBuffer) return;

            _loggedFullBuffer = true;
            Debug.LogWarning("[Interaction] Hover hit buffer is full (" + HitCapacity + "); targets behind the last hit are ignored.");
        }
    }
}
