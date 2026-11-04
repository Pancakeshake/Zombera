// Scope: proximity E-target provider that offers the nearer of the parked/owned car and a stopped traffic car.
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Vehicles;
using Zombera.Driving;
using Zombera.Interaction;

namespace Zombera.World.Vehicles
{
    /// <summary>
    ///     Kind "vehicle", priority 250 (below NPC 300, above loot 250 order). Hover is deliberately absent: cars
    ///     have no colliders, so a candidate only comes from the proximity query while direct control is active.
    ///     A traffic candidate keeps the actor where it stands: walking to a door would leave the blocking corridor
    ///     and let the car drive off before the carjack lands.
    /// </summary>
    public sealed class VehicleInteractionProvider : IInteractionTargetProvider
    {
        private const int PriorityVehicle = 250;
        private const float ReachMeters = 2.5f;

        private readonly VehicleDrivingService _service;

        public VehicleInteractionProvider(VehicleDrivingService service)
        {
            _service = service;
        }

        public int Priority => PriorityVehicle;
        public string Kind => "vehicle";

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
            var hasParked = TryBuildParkedCandidate(position, out var parked);
            var hasTraffic = _service.TryPickTrafficCar(
                position.x,
                position.z,
                ReachMeters,
                out var carId,
                out var trafficCar,
                out var trafficDistance);

            if (hasTraffic && (!hasParked || trafficDistance < parked.Distance))
            {
                candidate = BuildTrafficCandidate(actor, carId, trafficCar, trafficDistance);
                return true;
            }

            if (!hasParked) return false;

            candidate = parked;
            return true;
        }

        public bool Execute(in InteractionCandidate candidate, in InteractionQuery query)
        {
            if (_service == null || query.Actor == null) return false;

            var index = candidate.TargetIndex;
            if (VehicleCandidateIndex.IsTraffic(index))
                return _service.BeginCarjack(query.Actor, VehicleCandidateIndex.DecodeTraffic(index));

            return _service.IsWreck(index)
                ? _service.BeginRepair(query.Actor, index)
                : _service.BeginEntry(query.Actor, index);
        }

        private bool CanOffer(in InteractionQuery query)
        {
            if (!query.DirectMode) return false;

            var actor = query.Actor;
            if (actor == null) return false;
            if (!ReferenceEquals(actor, DirectControlRegistry.Current)) return false;
            if (VehicleOccupancy.IsSeated(actor)) return false;

            return _service != null && !_service.IsHotwireRunning && !_service.IsRepairRunning &&
                   !_service.IsArmourFitRunning;
        }

        private bool TryBuildParkedCandidate(Vector3 position, out InteractionCandidate candidate)
        {
            candidate = default;
            if (!_service.TryPickNearest(position.x, position.z, ReachMeters, out var index, out var distance))
                return false;
            if (!_service.TryGetIndexTransform(index, out var car) || car == null) return false;
            if (!_service.TryGetIndexDriverDoor(index, out var approach)) return false;

            candidate = new InteractionCandidate
            {
                Provider = this,
                Target = car,
                TargetIndex = index,
                StableKey = car.gameObject.GetInstanceID(),
                Position = car.position,
                ApproachPoint = approach,
                Distance = distance,
                FacingAngle = 0f,
                OutOfReach = false
            };
            return true;
        }

        private InteractionCandidate BuildTrafficCandidate(Unit actor, int carId, Transform car, float distance)
        {
            return new InteractionCandidate
            {
                Provider = this,
                Target = car,
                TargetIndex = VehicleCandidateIndex.EncodeTraffic(carId),
                StableKey = car.gameObject.GetInstanceID(),
                Position = car.position,
                ApproachPoint = actor.transform.position,
                Distance = distance,
                FacingAngle = 0f,
                OutOfReach = false
            };
        }
    }
}
