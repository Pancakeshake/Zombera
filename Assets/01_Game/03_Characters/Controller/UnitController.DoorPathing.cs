// Click-path door auto-open: when a move order's NavMesh path comes back PathPartial, find the closed, unlocked
// GROUND-FLOOR house door on the way to the ORIGINAL clicked point, open it through the registry and re-issue the
// destination. Player-controlled units only (Player / SquadMember); zombies and NPCs keep their current behaviour.
//
// The pass is driven by the AGENT, not by HasMoveTarget: the movement-state contract keeps HasMoveTarget while
// the agent has a live route (pathPending or hasPath) and is not stopped, and clears it only when there is no
// route, when the agent is stopped, or through Stop() from the stall/arrival/PathInvalid handlers - never on low
// velocity. A re-issue keeps the same order (same target, same opened-door set, same cap) so the NEXT closed door
// on the way can open too, up to a hard per-order cap.
//
// The path query and the "door near the last corner" test run against the ORIGINAL order target, never against
// MoveTarget: MoveTo resolves/samples the requested point before storing MoveTarget, and using that clamped point
// made the re-issue and the door selection wander to whichever door was nearest the clamped end.

using UnityEngine;
using UnityEngine.AI;
using Zombera.Interiors;

namespace Zombera.Characters
{
    public sealed partial class UnitController
    {
        private const float DoorPathCornerRadius = 1.5f;
        private const float DoorPathHouseRadius = 4f;
        private const float DoorPathRecheckSeconds = 0.25f;
        private const float DoorPathReissueSeconds = 0.2f;
        private const int MaxDoorCandidates = 64;
        private const int MaxDoorsPerOrder = 4;

        private static readonly HouseDoorCandidate[] DoorCandidates = new HouseDoorCandidate[MaxDoorCandidates];
        private static readonly HouseHandle[] DoorHouses = new HouseHandle[16];

        // NavMeshPath's constructor calls InitializeNavMeshPath (native), which Unity forbids in a MonoBehaviour
        // constructor or instance field initializer - the throw aborts UnitController's constructor. Create it at
        // first use instead; after that the field is reused, so the per-frame path is allocation-free.
        private NavMeshPath _doorPath;

        private NavMeshPath DoorPath => _doorPath ??= new NavMeshPath();

        // Plain managed state (no engine constructor), created at first use like _doorPath.
        private DoorAutoOpenOrder _doorOrder;
        private DoorAutoOpenOrder DoorOrder => _doorOrder ??= new DoorAutoOpenOrder();

        private bool _doorAutoOpenChecked;
        private bool _doorReissuePending;
        private float _doorReissueAt;
        private float _doorNextCheckAt;
        private float _doorSettleUntil;
        private Vector3 _doorReissueTarget;

        // The one door a pending E walk is approaching; its auto-open must stay suppressed for that walk only.
        private int _doorAutoOpenSuppressedHouseId;
        private int _doorAutoOpenSuppressedDoorIndex = -1;

        private bool IsPlayerControlledRole() =>
            role is UnitRole.Player or UnitRole.SquadMember;

        /// <summary>Starts a genuinely new external order; a door re-issue never calls this.</summary>
        private void BeginDoorAutoOpenOrder(Vector3 requestedTarget)
        {
            // A new external order owns the unit again, so a pending walk's per-door suppression must not outlive
            // it. The pending's own MoveTo runs this before it re-arms the suppression.
            ClearDoorAutoOpenSuppression();
            DoorOrder.Begin(requestedTarget);
        }

        /// <summary>
        ///     Suppresses the partial-path auto-open for ONE door while a pending E walk approaches it. That walk
        ///     targets the player's own side, so its path should be complete; if it is still partial, opening the
        ///     door the player pressed E on would invert their intent. Other doors on the route still auto-open.
        /// </summary>
        public void SuppressDoorAutoOpen(int houseId, int doorIndex)
        {
            _doorAutoOpenSuppressedHouseId = houseId;
            _doorAutoOpenSuppressedDoorIndex = doorIndex;
        }

        /// <summary>Clears the pending-door auto-open suppression; safe to call unconditionally.</summary>
        public void ClearDoorAutoOpenSuppression()
        {
            _doorAutoOpenSuppressedHouseId = 0;
            _doorAutoOpenSuppressedDoorIndex = -1;
        }

        private void EndDoorAutoOpenOrder()
        {
            if (_doorOrder != null) _doorOrder.End();
        }

        /// <summary>One evaluation per destination attempt; re-evaluates after each re-issue up to the door cap.</summary>
        private void TryOpenClosedDoorOnPartialPath()
        {
            if (!IsPlayerControlledRole()) return;

            // A crossing owns the agent until it completes; re-issuing here would replace the path
            // mid-link (and an outstanding re-issue must wait for the crossing to end).
            if (_agent == null || _agent.isOnOffMeshLink) return;

            if (TryResolvePendingDoorReissue()) return;

            if (_agent.pathPending || _doorAutoOpenChecked) return;
            if (Time.unscaledTime < _doorNextCheckAt) return;
            if (!HouseDoorPathFinder.ShouldAttemptAutoOpen(
                    _agent.pathPending, _agent.hasPath, HasMoveTarget, DoorOrder.OpenedCount, MaxDoorsPerOrder))
                return;

            // The clicked point, not the NavMesh-sampled MoveTarget: the whole point of the pass is to reach the
            // destination the player asked for, even when it is behind a closed door.
            var originalTarget = DoorOrder.HasOrder ? DoorOrder.OriginalTarget : MoveTarget;
            var path = DoorPath;
            if (!_agent.CalculatePath(originalTarget, path) || path.status != NavMeshPathStatus.PathPartial)
            {
                _doorAutoOpenChecked = true;
                return;
            }

            var corners = path.corners;
            if (corners.Length == 0) return;

            var lastCorner = corners[corners.Length - 1];
            var count = RemoveSuppressedDoorCandidate(CollectDoorCandidates(lastCorner));
            TryResolveUnitHouse(originalTarget, out var unitHouseId, out var unitInside, out var targetInside);
            if (!HouseDoorExteriorRule.TryFindDoor(
                    corners, corners.Length, DoorCandidates, count, transform.position, originalTarget,
                    DoorPathCornerRadius, DoorOrder, unitInside, targetInside, unitHouseId, out var slot))
            {
                // Give the previous door's carve time to apply, then re-evaluate while this path is still partial.
                _doorNextCheckAt = Time.unscaledTime + DoorPathRecheckSeconds;
                return;
            }

            var candidate = DoorCandidates[slot];
            if (!HouseRegistry.TryOpenDoor(candidate.HouseId, candidate.DoorIndex))
            {
                _doorAutoOpenChecked = true;
                return;
            }

            DoorOrder.NoteDoorOpened(candidate.HouseId, candidate.DoorIndex);
            _doorReissueTarget = DoorOrder.ResolveReissueTarget(MoveTarget);
            _doorReissuePending = true;
            _doorReissueAt = Time.unscaledTime + DoorPathReissueSeconds;
            _doorSettleUntil = Time.unscaledTime + 1f;
            LogAutoOpen(candidate);
        }

        /// <summary>Returns true while a re-issue is outstanding, so nothing else evaluates the same path.</summary>
        private bool TryResolvePendingDoorReissue()
        {
            if (!_doorReissuePending) return false;
            if (Time.unscaledTime < _doorReissueAt) return true;

            _doorReissuePending = false;
            _doorAutoOpenChecked = false;
            _doorNextCheckAt = 0f;

            if (_agent == null) return true;

            // The stall handler can have stopped the ordered path while the door carve was settling; re-issue is
            // the same order for the same (original) destination and must un-stop the agent. It must NOT reset the
            // per-order count or opened-door set.
            HasMoveTarget = true;
            IsMoving = true;
            if (!_agent.enabled || !_agent.isOnNavMesh) return true;

            _agent.isStopped = false;
            _agent.SetDestination(_doorReissueTarget);
            _doorSettleUntil = Time.unscaledTime + 1f;
            return true;
        }

        /// <summary>
        ///     True for a short window after an auto-open: the doorway's carve needs a NavMesh update before the
        ///     re-issued path can pass it, and the 0.35 s stall handler must not stop the order in that window.
        /// </summary>
        private bool IsDoorAutoOpenSettling() =>
            _doorOrder != null && _doorOrder.OpenedCount > 0
                                && Time.unscaledTime < _doorSettleUntil && _agent != null && _agent.hasPath;

        /// <summary>
        ///     The house the unit currently stands in, and whether the clicked point is outside that same house.
        ///     The exterior-door rule only runs for the in-to-out case; every other order keeps the old choice.
        /// </summary>
        private void TryResolveUnitHouse(Vector3 target, out int unitHouseId, out bool unitInside,
            out bool targetInside)
        {
            unitHouseId = HouseDoorExteriorRule.NoHouse;
            unitInside = false;
            targetInside = false;
            if (!HouseRegistry.TryGetHouseAt(transform.position, out var house) || house.Instance == null) return;

            unitHouseId = house.Id;
            unitInside = house.Instance.ContainsWorld(transform.position, 0f, out _);
            targetInside = house.Instance.ContainsWorld(target, 0f, out _);
        }

        private static int CollectDoorCandidates(Vector3 lastCorner)
        {
            var houseCount = HouseRegistry.FindHousesNear(lastCorner, DoorPathHouseRadius, DoorHouses);
            var count = 0;

            for (var h = 0; h < houseCount && count < MaxDoorCandidates; h++)
                count = AddHouseCandidates(DoorHouses[h], count);

            return count;
        }

        /// <summary>
        ///     Removes the pending E walk's own door from this pass, in place. If the walk is still partial, the door
        ///     the player pressed E on must not be opened behind their intent; every other door stays eligible.
        /// </summary>
        private int RemoveSuppressedDoorCandidate(int count)
        {
            if (_doorAutoOpenSuppressedDoorIndex < 0) return count;

            var kept = 0;
            for (var i = 0; i < count; i++)
            {
                if (DoorCandidates[i].HouseId == _doorAutoOpenSuppressedHouseId
                    && DoorCandidates[i].DoorIndex == _doorAutoOpenSuppressedDoorIndex) continue;

                DoorCandidates[kept++] = DoorCandidates[i];
            }

            return kept;
        }

        private static int AddHouseCandidates(HouseHandle house, int count)
        {
            var instance = house.Instance;
            if (instance == null || instance.Plan == null) return count;

            var doors = instance.Plan.doors;
            for (var i = 0; i < doors.Length && count < MaxDoorCandidates; i++)
            {
                if (!TryBuildCandidate(house.Id, instance, i, out var candidate)) continue;
                DoorCandidates[count++] = candidate;
            }

            return count;
        }

        private static bool TryBuildCandidate(int houseId, HouseInstance instance, int doorIndex,
            out HouseDoorCandidate candidate)
        {
            candidate = default;
            var door = instance.Plan.doors[doorIndex];
            if (door == null || door.storey != 0) return false;
            if (!instance.TryGetDoorWorld(doorIndex, out var center, out var outward)) return false;

            candidate = new HouseDoorCandidate
            {
                HouseId = houseId,
                DoorIndex = doorIndex,
                Storey = door.storey,
                Center = center,
                Outward = outward,
                Open = HouseRegistry.IsDoorOpen(houseId, doorIndex),
                Locked = HouseRegistry.IsDoorLocked(houseId, doorIndex),
                Exterior = HouseDoorExteriorRule.IsExteriorDoor(instance.Plan, door),
            };
            return true;
        }

        private void LogAutoOpen(in HouseDoorCandidate candidate)
        {
            Debug.Log("[UnitController] auto-opened door house=" + candidate.HouseId + " door=" + candidate.DoorIndex +
                      " on a partial path (" + DoorOrder.OpenedCount + "/" + MaxDoorsPerOrder + ").", this);
        }
    }
}
