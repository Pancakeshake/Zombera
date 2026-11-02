// Pure selection of the closed ground-floor door that a partial NavMesh path stopped at. No Unity AI types, so the
// offline host can exercise it over plain Vector3[] corners; the caller supplies candidates from the registry.

using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>One door the pathing code may auto-open. Storey 0 only (upper storeys have no NavMesh).</summary>
    public struct HouseDoorCandidate
    {
        public int HouseId;
        public int DoorIndex;
        public int Storey;
        public Vector3 Center;
        public Vector3 Outward;
        public bool Open;
        public bool Locked;

        /// <summary>True when the plan edge has occupied cells on one side only (see HouseDoorExteriorRule).</summary>
        public bool Exterior;
    }

    /// <summary>
    ///     Per-order door state: the point the player actually clicked, the doors already auto-opened for that order
    ///     and the per-order cap. A door re-issue is NOT a new order, so it must read this state without resetting it.
    /// </summary>
    public sealed class DoorAutoOpenOrder
    {
        private const int MaxTrackedDoors = 8;

        private readonly int[] _openedHouseIds = new int[MaxTrackedDoors];
        private readonly int[] _openedDoorIndices = new int[MaxTrackedDoors];
        private int _trackedCount;

        public Vector3 OriginalTarget { get; private set; }
        public bool HasOrder { get; private set; }
        public int OpenedCount { get; private set; }

        /// <summary>Starts a new external move order; only this resets the count and the opened-door set.</summary>
        public void Begin(Vector3 requestedTarget)
        {
            OriginalTarget = requestedTarget;
            HasOrder = true;
            OpenedCount = 0;
            _trackedCount = 0;
        }

        public void End()
        {
            HasOrder = false;
        }

        public void NoteDoorOpened(int houseId, int doorIndex)
        {
            OpenedCount++;
            if (WasDoorOpened(houseId, doorIndex) || _trackedCount >= MaxTrackedDoors) return;

            _openedHouseIds[_trackedCount] = houseId;
            _openedDoorIndices[_trackedCount] = doorIndex;
            _trackedCount++;
        }

        public bool WasDoorOpened(int houseId, int doorIndex)
        {
            for (var i = 0; i < _trackedCount; i++)
                if (_openedHouseIds[i] == houseId && _openedDoorIndices[i] == doorIndex) return true;

            return false;
        }

        public bool CanOpenAnother(int maxDoors) => HasOrder && maxDoors > 0 && OpenedCount < maxDoors;

        /// <summary>The clicked point for this order, never the clamped end of a partial path.</summary>
        public Vector3 ResolveReissueTarget(Vector3 pathEnd) => HasOrder ? OriginalTarget : pathEnd;
    }

    public static class HouseDoorPathFinder
    {
        private const float MinDirectionMagnitude = 0.0001f;
        private const float DoorPlaneEpsilon = 0.01f;
        private const float DoorApproachTolerance = 0.5f;

        /// <summary>
        ///     True when a partial-path auto-open pass may run: the path query has settled, the order is still in
        ///     flight, and the per-order door cap has room. <paramref name="hasMoveTarget"/> alone is not enough —
        ///     the movement-state contract clears it on the first low-velocity frame, which can happen while the
        ///     path is still pending, so an active agent path must also count as an order still in flight.
        /// </summary>
        public static bool ShouldAttemptAutoOpen(
            bool pathPending, bool hasPath, bool hasMoveTarget, int openedCount, int maxDoors)
        {
            if (pathPending) return false;
            if (maxDoors <= 0 || openedCount >= maxDoors) return false;
            return hasMoveTarget || hasPath;
        }

        /// <summary>
        /// Finds the nearest closed, unlocked ground-floor door within <paramref name="radius"/> of the path's last
        /// corner. Returns false when the corner count is zero or no candidate qualifies.
        /// </summary>
        public static bool TryFindClosedDoorNearCorner(
            Vector3[] corners,
            int cornerCount,
            HouseDoorCandidate[] doors,
            int doorCount,
            float radius,
            out int candidateIndex)
        {
            candidateIndex = -1;
            if (corners == null || doors == null || cornerCount <= 0 || doorCount <= 0) return false;

            var lastCorner = corners[cornerCount - 1];
            var bestDistance = radius * radius;

            for (var i = 0; i < doorCount; i++)
            {
                if (!IsEligible(in doors[i])) continue;

                var distance = HorizontalSqrDistance(doors[i].Center, lastCorner);
                if (distance > bestDistance) continue;

                bestDistance = distance;
                candidateIndex = i;
            }

            return candidateIndex >= 0;
        }

        /// <summary>
        ///     Selects a door that actually lies on the way from the unit to the ORIGINAL order target. A door is on
        ///     the way when the door plane puts the unit and the target on opposite sides, or when it sits within
        ///     <paramref name="cornerRadius"/> of the partial path's last corner toward that target. Doors behind the
        ///     unit, past the target, or already opened for this order are never selected.
        /// </summary>
        public static bool TryFindClosedDoorOnPath(
            Vector3[] corners,
            int cornerCount,
            HouseDoorCandidate[] doors,
            int doorCount,
            Vector3 unitPosition,
            Vector3 originalTarget,
            float cornerRadius,
            DoorAutoOpenOrder order,
            out int candidateIndex)
        {
            candidateIndex = -1;
            if (corners == null || doors == null || cornerCount <= 0 || doorCount <= 0) return false;

            var lastCorner = corners[cornerCount - 1];
            var cornerRadiusSqr = cornerRadius * cornerRadius;
            var bestDistance = float.MaxValue;

            for (var i = 0; i < doorCount; i++)
            {
                var distance = DistanceIfDoorOnPath(
                    in doors[i], unitPosition, originalTarget, lastCorner, cornerRadiusSqr, order);
                if (distance < 0f || distance >= bestDistance) continue;

                bestDistance = distance;
                candidateIndex = i;
            }

            return candidateIndex >= 0;
        }

        /// <summary>Distance to the last corner when the door qualifies for this order, otherwise a negative value.</summary>
        private static float DistanceIfDoorOnPath(
            in HouseDoorCandidate door,
            Vector3 unitPosition,
            Vector3 originalTarget,
            Vector3 lastCorner,
            float cornerRadiusSqr,
            DoorAutoOpenOrder order)
        {
            if (!IsEligible(in door)) return -1f;
            if (order != null && order.WasDoorOpened(door.HouseId, door.DoorIndex)) return -1f;
            if (!IsDoorAheadOfUnit(unitPosition, originalTarget, door.Center)) return -1f;

            var nearCorner = HorizontalSqrDistance(door.Center, lastCorner) <= cornerRadiusSqr;
            if (!nearCorner
                && !IsDoorBetweenUnitAndTarget(unitPosition, originalTarget, door.Center, door.Outward))
                return -1f;

            return HorizontalSqrDistance(door.Center, lastCorner);
        }

        /// <summary>
        ///     True when the door plane separates the unit from the target and the door is ahead of the unit but not
        ///     past the target. Handles the common case of a unit standing inside the doorway itself.
        /// </summary>
        public static bool IsDoorBetweenUnitAndTarget(
            Vector3 unitPosition, Vector3 targetPosition, Vector3 doorCenter, Vector3 doorOutward)
        {
            if (!IsDoorAheadOfUnit(unitPosition, targetPosition, doorCenter)) return false;

            var outward = doorOutward;
            outward.y = 0f;
            if (outward.sqrMagnitude <= MinDirectionMagnitude) return false;
            outward.Normalize();

            var unitSide = Vector3.Dot(unitPosition - doorCenter, outward);
            var targetSide = Vector3.Dot(targetPosition - doorCenter, outward);
            if (Mathf.Abs(targetSide) <= DoorPlaneEpsilon) return false;
            if (Mathf.Abs(unitSide) <= DoorPlaneEpsilon) return true;

            return unitSide * targetSide < 0f;
        }

        /// <summary>True when the door projects in front of the unit and no farther than the target.</summary>
        public static bool IsDoorAheadOfUnit(Vector3 unitPosition, Vector3 targetPosition, Vector3 doorCenter)
        {
            var toTarget = targetPosition - unitPosition;
            toTarget.y = 0f;
            var targetDistance = toTarget.magnitude;
            if (targetDistance <= MinDirectionMagnitude) return false;

            var toDoor = doorCenter - unitPosition;
            toDoor.y = 0f;
            var along = Vector3.Dot(toDoor, toTarget / targetDistance);
            return along > 0f && along <= targetDistance + DoorApproachTolerance;
        }

        private static bool IsEligible(in HouseDoorCandidate door) =>
            door.Storey == 0 && !door.Open && !door.Locked;

        private static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
