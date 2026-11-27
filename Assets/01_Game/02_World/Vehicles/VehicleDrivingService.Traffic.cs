// Scope: carjacking a stopped traffic car — candidate picking over the live TrafficSystem and the instant detach/enter.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Driving;
using Zombera.World.Traffic;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private const float TrafficCoarseReachPaddingMeters = 3.5f;
        private const float TrafficDetachMaxSpeedMetersPerSecond = 0.5f;
        private const int TrafficFootprintCacheLimit = 128;

        // Keyed by Transform instance id, not model name: Object.name / Mesh.name are native string getters, so
        // a per-call model-name lookup can allocate. The cap keeps a long session from growing the cache forever.
        private readonly Dictionary<int, VehicleFootprint> _trafficFootprints = new(64);

        /// <summary>
        ///     Nearest stopped, non-bike traffic car whose oriented rectangle is within <paramref name="reach" />.
        ///     The snapshot supplies the id and transform; the footprint is measured exactly like the parked index.
        /// </summary>
        public bool TryPickTrafficCar(
            float actorX,
            float actorZ,
            float reach,
            out int carId,
            out Transform car,
            out float distance)
        {
            carId = -1;
            car = null;
            distance = float.PositiveInfinity;

            var traffic = TrafficSystem.Active;
            if (traffic == null) return false;

            var coarseReach = reach + TrafficCoarseReachPaddingMeters;
            var coarseSqr = coarseReach * coarseReach;
            var count = traffic.ActiveCarCount;
            for (var i = 0; i < count; i++)
            {
                if (!traffic.TryGetActiveCar(i, out var snapshot)) continue;
                if (!IsStoppedTrafficCar(in snapshot)) continue;

                var transform = snapshot.Transform;
                if (!PassesCoarseFilter(actorX, actorZ, transform.position, coarseSqr)) continue;

                var footprint = ResolveTrafficFootprint(transform);
                if (!TryMeasureTrafficDistance(actorX, actorZ, transform, in footprint, reach, out var measured))
                    continue;
                if (measured >= distance) continue;

                distance = measured;
                carId = snapshot.Id;
                car = transform;
            }

            return car != null;
        }

        /// <summary>
        ///     Takes a stopped traffic car out of the simulation and seats the actor instantly. Every
        ///     <see cref="Enter" /> precondition is checked before the detach, so a successful detach can never be
        ///     followed by a refused entry (which would strand the car outside the traffic pool).
        /// </summary>
        public bool BeginCarjack(Unit actor, int carId)
        {
            if (actor == null || _driver != null || _hotwireSession.IsRunning || _actionSession.IsRunning) return false;
            if (actor.Health != null && actor.Health.IsDead) return false;
            if (VehicleOccupancy.IsSeated(actor)) return false;

            var traffic = TrafficSystem.Active;
            if (traffic == null) return false;
            if (!traffic.TryGetCarById(carId, out var snapshot)) return false;
            if (!IsStoppedTrafficCar(in snapshot)) return false;

            var car = snapshot.Transform;
            if (IsBike(VehicleBounds.ResolveModelName(car), car.name)) return false;

            if (!traffic.TryDetachCar(carId, out var instance) || instance == null) return false;

            _trafficFootprints.Remove(instance.GetHashCode());
            // Carjack is instant: no hotwire hold, no alarm, and DrivingTuning has no carjack XP field to award.
            var entered = Enter(actor, instance.transform, VehicleEntryKind.Carjack);
            if (!entered)
            {
                Debug.LogError(
                    "[Vehicles] carjack detached car " + carId + " but Enter refused it after all preconditions " +
                    "passed; the instance is not in the traffic pool.", instance);
            }

            return entered;
        }

        private static bool IsStoppedTrafficCar(in TrafficCarSnapshot snapshot)
        {
            if (snapshot.IsBike || snapshot.HasRider || snapshot.IsUTurning) return false;
            if (snapshot.Transform == null) return false;

            return snapshot.SpeedMetersPerSecond <= TrafficDetachMaxSpeedMetersPerSecond;
        }

        private static bool PassesCoarseFilter(float actorX, float actorZ, Vector3 carPosition, float coarseSqr)
        {
            var deltaX = carPosition.x - actorX;
            var deltaZ = carPosition.z - actorZ;
            return (deltaX * deltaX) + (deltaZ * deltaZ) <= coarseSqr;
        }

        private static bool TryMeasureTrafficDistance(
            float actorX,
            float actorZ,
            Transform car,
            in VehicleFootprint footprint,
            float reach,
            out float distance)
        {
            Span<float> carX = stackalloc float[1];
            Span<float> carZ = stackalloc float[1];
            Span<float> carYaw = stackalloc float[1];
            Span<float> halfWidth = stackalloc float[1];
            Span<float> halfLength = stackalloc float[1];

            var position = car.position;
            carX[0] = position.x;
            carZ[0] = position.z;
            carYaw[0] = car.eulerAngles.y * Mathf.Deg2Rad;
            halfWidth[0] = footprint.HalfWidth;
            halfLength[0] = footprint.HalfLength;

            var picked = VehicleCandidatePicker.PickNearest(
                actorX,
                actorZ,
                carX,
                carZ,
                carYaw,
                halfWidth,
                halfLength,
                1,
                reach,
                out distance);
            return picked >= 0;
        }

        private VehicleFootprint ResolveTrafficFootprint(Transform car)
        {
            var instanceId = car.GetHashCode();
            if (_trafficFootprints.TryGetValue(instanceId, out var cached)) return cached;

            if (_trafficFootprints.Count >= TrafficFootprintCacheLimit) _trafficFootprints.Clear();

            var footprint = VehicleBounds.ComputeFootprint(car);
            _trafficFootprints[instanceId] = footprint;
            return footprint;
        }
    }
}
