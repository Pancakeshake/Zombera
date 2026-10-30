using UnityEngine;
using Zombera.Characters;
using Zombera.Interaction;

namespace Zombera.Inventory
{
    /// <summary>
    ///     The single shared-resolver provider for containers: kind <c>"container"</c>, priority 200.
    ///     Registered once per world session (idempotent) and torn down with the world driver.
    /// </summary>
    /// <remarks>
    ///     It walks <see cref="ContainerBehaviour.Active" /> — a cached list — and allocates nothing per
    ///     query. Candidates carry the behaviour's active index and an FNV-1a id hash so
    ///     <see cref="InteractionPending" /> can re-resolve across frames instead of holding the object.
    /// </remarks>
    public sealed class ContainerInteractionProvider : IInteractionTargetProvider
    {
        public const int ContainerPriority = 200;
        public const string ContainerKindName = "container";

        private const float OpenMeters = 2f;
        private const float ApproachOffsetMeters = 0.9f;

        private static readonly ContainerInteractionProvider _instance = new();
        private static bool _registered;

        public static ContainerInteractionProvider Instance { get { return _instance; } }

        public int Priority { get { return ContainerPriority; } }
        public string Kind { get { return ContainerKindName; } }

        /// <summary>Idempotent: the registry already de-duplicates, this also skips the call.</summary>
        public static void EnsureRegistered()
        {
            if (_registered)
            {
                return;
            }

            InteractionTargetRegistry.Register(_instance);
            ContainerSearchCompletion.EnsureHooked();
            _registered = true;
        }

        public static void Unregister()
        {
            if (!_registered)
            {
                return;
            }

            InteractionTargetRegistry.Unregister(_instance);
            _registered = false;
        }

        public bool TryClaimHit(
            in RaycastHit hit,
            in InteractionQuery query,
            out InteractionCandidate candidate)
        {
            candidate = default;
            var behaviour = hit.collider != null
                ? hit.collider.GetComponentInParent<ContainerBehaviour>()
                : null;
            if (behaviour == null || !behaviour.IsRegistered)
            {
                return false;
            }

            return TryBuild(behaviour, in query, out candidate);
        }

        public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            var near = query.ActorPosition;
            var forward = query.ActorForward;
            var reachSqr = query.Reach * query.Reach;
            var active = ContainerBehaviour.Active;
            var found = false;

            for (var i = 0; i < active.Count; i++)
            {
                var behaviour = active[i];
                if (behaviour == null || !behaviour.IsRegistered)
                {
                    continue;
                }

                var offset = behaviour.transform.position - near;
                offset.y = 0f;
                if (offset.sqrMagnitude > reachSqr)
                {
                    continue;
                }

                if (!TryBuildFrom(behaviour, near, forward, out var nearby))
                {
                    continue;
                }

                if (found && !InteractionRanking.IsBetterProximity(in nearby, in candidate))
                {
                    continue;
                }

                candidate = nearby;
                found = true;
            }

            return found;
        }

        public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
        {
            var behaviour = candidate.Target as ContainerBehaviour;
            if (behaviour == null || !behaviour.IsRegistered)
            {
                return false;
            }

            var actor = query.Actor;
            if (actor == null)
            {
                return false;
            }

            if (!query.DirectMode && candidate.OutOfReach && actor.Controller != null &&
                InteractionPending.Begin(in candidate, in query))
            {
                return true;
            }

            return InventoryWorld.TryBeginSearch(actor, behaviour.ContainerId);
        }

        private bool TryBuild(
            ContainerBehaviour behaviour,
            in InteractionQuery query,
            out InteractionCandidate candidate)
        {
            return TryBuildFrom(behaviour, query.ActorPosition, query.ActorForward, out candidate);
        }

        private bool TryBuildFrom(
            ContainerBehaviour behaviour,
            Vector3 actorPosition,
            Vector3 actorForward,
            out InteractionCandidate candidate)
        {
            candidate = default;
            if (behaviour == null)
            {
                return false;
            }

            var position = behaviour.transform.position;
            var offset = position - actorPosition;
            offset.y = 0f;
            var distance = offset.magnitude;
            var towardActor = distance > 0.0001f ? -offset / distance : Vector3.zero;

            candidate = new InteractionCandidate
            {
                Provider = this,
                Target = behaviour,
                TargetIndex = behaviour.GetInstanceID(),
                StableKey = StableKeyFor(behaviour.ContainerId),
                Position = position,
                ApproachPoint = position + towardActor * ApproachOffsetMeters,
                Distance = distance,
                FacingAngle = distance > 0.0001f ? Vector3.Angle(actorForward, offset) : 0f,
                OutOfReach = distance > OpenMeters
            };
            return true;
        }

        private static long StableKeyFor(string containerId)
        {
            var hash = 1469598103934665603UL;
            if (containerId != null)
            {
                for (var i = 0; i < containerId.Length; i++)
                {
                    hash ^= containerId[i];
                    hash *= 1099511628211UL;
                }
            }

            return unchecked((long)hash);
        }
    }
}
