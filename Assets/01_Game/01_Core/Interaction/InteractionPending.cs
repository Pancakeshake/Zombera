// Scope: generic walk-to-then-execute for an out-of-reach candidate. Re-resolves by (provider, TargetIndex,
// StableKey) each tick; a new move order or the next E cancels it. Never walks in direct mode.
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Interaction
{
    public static class InteractionPending
    {
        private const float OrderChangeMeters = 0.5f;

        private static IInteractionTargetProvider _provider;
        private static Unit _actor;
        private static UnitController _controller;
        private static int _targetIndex;
        private static long _stableKey;
        private static float _reach;
        private static bool _directMode;
        private static Vector3 _destination;
        private static bool _active;

        public static bool IsActive => _active;

        /// <summary>Starts walking to <see cref="InteractionCandidate.ApproachPoint" /> and returns false if it cannot.</summary>
        public static bool Begin(in InteractionCandidate candidate, in InteractionQuery query)
        {
            var actor = query.Actor;
            if (actor == null) return false;

            var controller = actor.Controller;
            if (controller == null || candidate.Provider == null) return false;

            _provider = candidate.Provider;
            _actor = actor;
            _controller = controller;
            _targetIndex = candidate.TargetIndex;
            _stableKey = candidate.StableKey;
            _reach = query.Reach;
            _directMode = query.DirectMode;
            _active = true;
            MoveTo(candidate.ApproachPoint);
            return true;
        }

        public static void Cancel()
        {
            _active = false;
            _provider = null;
            _actor = null;
            _controller = null;
            _targetIndex = 0;
            _stableKey = 0L;
        }

        public static void Tick()
        {
            if (!_active) return;

            var controller = _controller;
            var actor = _actor;
            var provider = _provider;
            if (controller == null || actor == null || provider == null)
            {
                Cancel();
                return;
            }

            var query = BuildQuery(actor);
            if (!provider.TryGetNearest(in query, out var candidate) ||
                candidate.TargetIndex != _targetIndex || candidate.StableKey != _stableKey)
            {
                Cancel();
                return;
            }

            if (!candidate.OutOfReach)
            {
                Cancel();
                provider.Execute(in candidate, in query);
                return;
            }

            // A new move order (or a stop) supersedes the walk-to talk.
            if (!controller.HasMoveTarget ||
                (controller.MoveTarget - _destination).sqrMagnitude > OrderChangeMeters * OrderChangeMeters)
            {
                Cancel();
                return;
            }

            if ((candidate.ApproachPoint - _destination).sqrMagnitude > OrderChangeMeters * OrderChangeMeters)
                MoveTo(candidate.ApproachPoint);
        }

        private static InteractionQuery BuildQuery(Unit actor)
        {
            var transform = actor.transform;
            return new InteractionQuery
            {
                Actor = actor,
                ActorPosition = transform.position,
                ActorForward = transform.forward,
                DirectMode = _directMode,
                Reach = _reach,
                PointerValid = false
            };
        }

        private static void MoveTo(Vector3 point)
        {
            _controller.MoveTo(point);
            _destination = _controller.MoveTarget;
        }
    }
}
