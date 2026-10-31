// Scope: proximity E-target provider that offers the nearest free horse while direct control is active.
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Riding;
using Zombera.Interaction;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Kind "horse", priority 250 (the vehicle target's tier), 2.5 m reach, direct mode only. There is no hotwire
    ///     or traffic path: one candidate is the nearest free, live horse from the registry, and activating it
    ///     hands the actor to <see cref="RidingService.TryEnter" />.
    /// </summary>
    public sealed class HorseInteractionProvider : IInteractionTargetProvider
    {
        private const int PriorityHorse = 250;
        private const float ReachMeters = 2.5f;

        private readonly RidingService _service;

        public HorseInteractionProvider(RidingService service)
        {
            _service = service;
        }

        public int Priority => PriorityHorse;
        public string Kind => "horse";

        public bool TryClaimHit(in RaycastHit hit, in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            return false;
        }

        public bool TryGetNearest(in InteractionQuery query, out InteractionCandidate candidate)
        {
            candidate = default;
            if (!CanOffer(in query)) return false;

            var actor = query.Actor;
            var position = actor.transform.position;
            if (!RideableHorseRegistry.TryFindNearest(
                    position.x,
                    position.z,
                    ReachMeters,
                    out var horse,
                    out var distance))
                return false;

            candidate = new InteractionCandidate
            {
                Provider = this,
                Target = horse,
                TargetIndex = 0,
                StableKey = horse.gameObject.GetInstanceID(),
                Position = horse.transform.position,
                ApproachPoint = horse.transform.position,
                Distance = distance,
                FacingAngle = 0f,
                OutOfReach = false
            };
            return true;
        }

        public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
        {
            if (_service == null || query.Actor == null) return false;

            return candidate.Target is RideableHorse horse && _service.TryEnter(query.Actor, horse);
        }

        private bool CanOffer(in InteractionQuery query)
        {
            if (!query.DirectMode) return false;

            var actor = query.Actor;
            if (actor == null) return false;
            if (!ReferenceEquals(actor, DirectControlRegistry.Current)) return false;
            if (MountOccupancy.IsRiding(actor)) return false;

            return _service != null && !_service.IsMounted;
        }
    }
}
