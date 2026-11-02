// Hover + E for house doors. One NonAlloc raycast per frame against the hover layer only (layer 2 triggers), a
// MaterialPropertyBlock tint on the hovered leaf (no material instancing), and E either applies its intent in reach
// or walks the controlled unit to the door's near-side NavMesh approach point and applies it on arrival.
//
// E's result is the door's state at PRESS time (open -> closed, closed -> open), never a toggle on arrival: the
// walk's path used to be partial at a closed door, the unit's auto-open logic opened it on the way, and the pending
// then toggled it closed again. The pending stores the desired state and applies it idempotently.
//
// The pending walk is keyed by stable (house, door) ids, never by the hover target: that target is a pooled
// HouseDoorObstacle component which the door runtime service clears and recycles whenever a house re-registers or a
// streaming instance swaps, which silently killed the pending mid-walk. The pending is ticked unconditionally before
// every hover/camera/pointer branch and is cancelled by a new move order, another E, a unit swap or a real unload.

using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.World.Interiors;

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        private const float DoorReachMeters = 2.5f;
        private const float DoorApproachSampleRadius = 2f;

        // A new order to a spot this close to the one the pending walk issued is still the same order.
        private const float PendingDoorMoveTargetTolerance = 0.35f;

        // Layer 2 "Ignore Raycast" is the hover-only layer: a trigger, never a NavMesh bake input and never a
        // movement-ground hit (that raycast is QueryTriggerInteraction.Ignore).
        private const int DoorHoverLayer = 2;

        [SerializeField] private Color _doorHoverTint = new(1f, 0.82f, 0.3f, 1f);

        private readonly RaycastHit[] _doorHoverHits = new RaycastHit[8];
        private MaterialPropertyBlock _doorHighlight;
        private HouseDoorHoverTarget _hoveredDoor;
        private Renderer _hoveredDoorRenderer;

        // Plain managed state only (no engine constructor, no per-frame allocation): the pending is owned by this
        // player controller and identified by registry ids so a recycled hover handle cannot destroy it.
        private PendingDoorInteraction _pendingDoor;
        private UnitController _pendingDoorUnit;
        private Vector3 _pendingDoorMoveTarget;

        /// <summary>Called every frame; the raycast only runs while the cursor is over the world.</summary>
        private void UpdateDoorHover(bool pointerOverUi)
        {
            // Ticked before every hover/camera/pointer early return: the pending walk must fire whether or not the
            // cursor is still over the door, and whether or not the unit has already stopped.
            TickPendingDoorInteraction();
            if (pointerOverUi || worldCamera == null)
            {
                SetHoveredDoor(null);
                return;
            }

            if (!TryReadPointerScreenPosition(out var pointerPosition))
            {
                SetHoveredDoor(null);
                return;
            }

            var ray = worldCamera.ScreenPointToRay(pointerPosition);
            var count = Physics.RaycastNonAlloc(ray, _doorHoverHits, targetingRayDistance, 1 << DoorHoverLayer,
                QueryTriggerInteraction.Collide);
            HouseDoorHoverTarget nearest = null;
            var nearestDistance = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var collider = _doorHoverHits[i].collider;
                if (collider == null) continue;

                var target = collider.GetComponent<HouseDoorHoverTarget>();
                if (target == null || !target.IsBound || _doorHoverHits[i].distance >= nearestDistance) continue;

                nearestDistance = _doorHoverHits[i].distance;
                nearest = target;
            }

            SetHoveredDoor(nearest);
        }

        private void SetHoveredDoor(HouseDoorHoverTarget target)
        {
            if (target != null && _hoveredDoor == target) return;

            RestoreHoverRenderer();
            _hoveredDoor = target;
            if (target == null) return;

            _hoveredDoorRenderer = target.LeafRenderer;
            if (_hoveredDoorRenderer == null) return;

            // Created lazily: Unity forbids constructing engine objects in a MonoBehaviour field initializer.
            _doorHighlight ??= new MaterialPropertyBlock();
            _doorHighlight.Clear();
            _doorHighlight.SetColor("_BaseColor", _doorHoverTint);
            _doorHighlight.SetColor("_Color", _doorHoverTint);
            _hoveredDoorRenderer.SetPropertyBlock(_doorHighlight);
        }

        private void RestoreHoverRenderer()
        {
            if (_hoveredDoorRenderer != null) _hoveredDoorRenderer.SetPropertyBlock(null);
            _hoveredDoorRenderer = null;
        }

        /// <summary>E with a hovered door. True when the press is consumed (toggled or a walk-to was issued).</summary>
        private bool HandleHoveredDoorInteract()
        {
            // Every E press reaches this method (HandleInteractInput calls it before falling through to other
            // interactions), so this is where "another E" cancels the outstanding walk. It is cancelled before the
            // hover test so an E aimed at nothing still drops the pending.
            ClearPendingDoorInteraction();

            if (_hoveredDoor == null || !_hoveredDoor.IsBound) return false;

            var unit = ResolveDoorInteractUnit();
            if (unit == null) return false;

            var houseId = _hoveredDoor.HouseId;
            var doorIndex = _hoveredDoor.DoorIndex;
            if (HouseRegistry.IsDoorLocked(houseId, doorIndex)) return true;

            // The result the player asked for, captured now: a door the walk auto-opens later must not invert it.
            var wantOpen = DoorInteractionIntent.DesiredOpen(HouseRegistry.IsDoorOpen(houseId, doorIndex));

            if (IsUnitWithinDoorReach(unit, houseId, doorIndex))
            {
                ApplyDoorIntent(houseId, doorIndex, wantOpen);
                return true;
            }

            if (!TryResolveDoorApproach(houseId, doorIndex, unit.transform.position, out var approach)) return true;
            if (!_pendingDoor.Arm(houseId, doorIndex, wantOpen, Time.unscaledTime)) return true;

            _pendingDoorUnit = unit;
            unit.MoveTo(approach);

            // AFTER MoveTo: a genuinely new external order clears the suppression, and this pending walk is the
            // one order that must keep it. Suppresses this door's auto-open only; other doors on the route still
            // auto-open as before.
            unit.SuppressDoorAutoOpen(houseId, doorIndex);

            // Read AFTER MoveTo: it stores the NavMesh-resolved destination, which is exactly the value a later
            // player order replaces. Comparing against the raw approach point would drift on every sample.
            _pendingDoorMoveTarget = unit.MoveTarget;
            return true;
        }

        /// <summary>Fires the pending walk exactly once when the unit is in reach of the door it was armed for.</summary>
        private void TickPendingDoorInteraction()
        {
            if (!_pendingDoor.IsArmed) return;

            var unit = _pendingDoorUnit;
            if (unit == null || !IsPendingMoveOrderIntact(unit))
            {
                // The unit was swapped/destroyed, or a new player move order owns it now: do not steal its arrival.
                ClearPendingDoorInteraction();
                return;
            }

            var houseId = _pendingDoor.HouseId;
            var doorIndex = _pendingDoor.DoorIndex;
            var targetResolved = TryMeasureDoorReach(unit, houseId, doorIndex, out var distance);
            var result = _pendingDoor.Tick(Time.unscaledTime, targetResolved, distance, DoorReachMeters);
            if (result == PendingDoorInteractionResult.Waiting) return;

            var wantOpen = _pendingDoor.WantOpen;

            // The helper disarms on Fired/Cancelled; clear the controller's own references either way, so a fire can
            // never happen twice and a cancel never leaves a stale unit/target behind.
            ClearPendingDoorInteraction();
            if (result != PendingDoorInteractionResult.Fired) return;

            var already = DoorInteractionIntent.AlreadyInState(
                wantOpen, HouseRegistry.IsDoorOpen(houseId, doorIndex));
            Debug.Log(PendingDoorFiredLog(houseId, doorIndex, wantOpen, already));

            // Idempotent: the intent, not a toggle. If the walk (or anything else) already reached the desired
            // state, this is a no-op instead of undoing it.
            if (!already && !HouseRegistry.IsDoorLocked(houseId, doorIndex))
                ApplyDoorIntent(houseId, doorIndex, wantOpen);
        }

        // Kept out of the per-tick method: no string is built on the waiting frames, and one line is emitted per fire.
        private static string PendingDoorFiredLog(int houseId, int doorIndex, bool wantOpen, bool already) =>
            "[PlayerInputController] pending door interaction fired house=" + houseId + " door=" + doorIndex +
            " want=" + DoorInteractionIntent.StateName(wantOpen) + " already=" + already;

        private bool IsPendingMoveOrderIntact(UnitController unit)
        {
            // The movement contract keeps HasMoveTarget while the agent has a live route (pathPending or hasPath)
            // and is not stopped, and clears it only when there is no route, when the agent is stopped, or through
            // Stop(); the reach/timeout checks own an ended order. A live target that differs from ours is a new order.
            if (!unit.HasMoveTarget) return true;

            var delta = unit.MoveTarget - _pendingDoorMoveTarget;
            delta.y = 0f;
            return delta.sqrMagnitude <= PendingDoorMoveTargetTolerance * PendingDoorMoveTargetTolerance;
        }

        private void ClearPendingDoorInteraction()
        {
            // A pending door's auto-open suppression belongs to the pending, so it ends with it. Unity's null
            // comparison covers a unit destroyed mid-walk.
            var unit = _pendingDoorUnit;
            if (unit != null) unit.ClearDoorAutoOpenSuppression();

            _pendingDoor.Cancel();
            _pendingDoorUnit = null;
            _pendingDoorMoveTarget = Vector3.zero;
        }

        private UnitController ResolveDoorInteractUnit()
        {
            if (squadManager != null && squadManager.SelectedMembers.Count > 0)
            {
                var member = squadManager.SelectedMembers[0];
                if (member != null && member.UnitController != null) return member.UnitController;
            }

            return unitController;
        }

        private static bool IsUnitWithinDoorReach(UnitController unit, int houseId, int doorIndex) =>
            TryMeasureDoorReach(unit, houseId, doorIndex, out var distance) && distance <= DoorReachMeters;

        /// <summary>
        ///     Resolves the door's current world centre from the registry and measures the flattened distance. The
        ///     house can be re-registered with a new instance mid-walk, so this is re-resolved every tick instead of
        ///     cached on the hover handle. Allocation-free.
        /// </summary>
        private static bool TryMeasureDoorReach(UnitController unit, int houseId, int doorIndex, out float distance)
        {
            distance = 0f;
            if (unit == null || !HouseRegistry.TryGetHouse(houseId, out var house)) return false;
            if (house.Instance == null || !house.Instance.TryGetDoorWorld(doorIndex, out var center, out _)) return false;

            var delta = unit.transform.position - center;
            delta.y = 0f;
            distance = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
            return true;
        }

        private static bool TryResolveDoorApproach(int houseId, int doorIndex, Vector3 from, out Vector3 approach)
        {
            approach = from;
            if (!HouseRegistry.TryGetHouse(houseId, out var house) || house.Instance == null) return false;
            if (!house.Instance.TryGetDoorApproach(doorIndex, from, out var candidate)) return false;
            if (!house.Instance.TryGetDoorWorld(doorIndex, out var center, out var outward)) return false;

            // The root API returns the near-side point. The closed door's carve splits the NavMesh at the opening, so
            // a sample that snapped across the doorway is rejected rather than accepted as the walk target.
            if (NavMesh.SamplePosition(candidate, out var hit, DoorApproachSampleRadius, NavMesh.AllAreas)
                && DoorInteractionIntent.IsOnActorSide(center, outward, from, hit.position))
                candidate = hit.position;

            approach = candidate;
            return true;
        }

        /// <summary>Applies the press-time intent through the registry's idempotent open/close; no toggle.</summary>
        private static bool ApplyDoorIntent(int houseId, int doorIndex, bool wantOpen)
        {
            if (DoorInteractionIntent.AlreadyInState(wantOpen, HouseRegistry.IsDoorOpen(houseId, doorIndex)))
                return false;

            return wantOpen
                ? HouseRegistry.TryOpenDoor(houseId, doorIndex)
                : HouseRegistry.TryCloseDoor(houseId, doorIndex);
        }
    }
}
