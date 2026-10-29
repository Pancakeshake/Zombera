// Pure state machine for "E on an out-of-reach door": the input controller arms it with the STABLE (house, door)
// ids when it orders the walk, then ticks it once per frame. The arrival decision is made from the registry, not
// from the hover target the raycast produced: that target belongs to a pooled HouseDoorObstacle which the door
// runtime service rebinds/recycles (a house re-register, a streaming instance swap), so a pending that trusted it
// died mid-walk and the door never toggled.
//
// It also carries the INTENT captured at press time (open or close). Arrival applies that intent idempotently, so a
// walk the unit's auto-open logic opened on the way can never be toggled CLOSED by the pending E.
//
// No allocation: the controller passes the planar distance it measured and the tick returns an enum. The intent and
// approach helpers are pure math, so the whole lifecycle is exercisable by the offline house tests.

using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>Outcome of one <see cref="PendingDoorInteraction.Tick" /> call.</summary>
    public enum PendingDoorInteractionResult
    {
        /// <summary>Nothing was armed (or it was already consumed).</summary>
        None = 0,

        /// <summary>Armed, but not in reach yet (or the target is transiently unavailable).</summary>
        Waiting = 1,

        /// <summary>Armed and in reach: the caller must apply the captured intent once. The state is now disarmed.</summary>
        Fired = 2,

        /// <summary>Armed but timed out, or the target stayed unavailable for longer than the grace. Now disarmed.</summary>
        Cancelled = 3,
    }

    /// <summary>
    ///     One pending "walk to the door, then apply the press-time intent" interaction. A new arm replaces the
    ///     previous target, so another E or another door can never leave two pending walks alive.
    /// </summary>
    public struct PendingDoorInteraction
    {
        /// <summary>How long a walk-to-door order may stay armed before it is abandoned.</summary>
        public const float DefaultTimeoutSeconds = 10f;

        /// <summary>
        ///     A single frame with no resolvable house/door is normal during a proxy/interactive re-register; only a
        ///     sustained loss means the door really unloaded.
        /// </summary>
        public const float DefaultTargetMissingGraceSeconds = 1f;

        private bool _armed;
        private bool _wantOpen;
        private int _houseId;
        private int _doorIndex;
        private float _armedAt;
        private float _timeoutSeconds;
        private float _targetMissingSince;

        public bool IsArmed => _armed;
        public bool WantOpen => _wantOpen;
        public int HouseId => _houseId;
        public int DoorIndex => _doorIndex;
        public float ArmedAt => _armedAt;
        public float TimeoutSeconds => _timeoutSeconds;

        /// <summary>
        ///     Arms (or re-arms) the interaction with the state the player asked for at press time. Returns false and
        ///     stays disarmed for a degenerate target, so the caller never issues a walk it cannot finish.
        /// </summary>
        public bool Arm(int houseId, int doorIndex, bool wantOpen, float nowSeconds,
            float timeoutSeconds = DefaultTimeoutSeconds)
        {
            if (houseId <= 0 || doorIndex < 0 || timeoutSeconds <= 0f || float.IsNaN(nowSeconds))
            {
                Cancel();
                return false;
            }

            _armed = true;
            _wantOpen = wantOpen;
            _houseId = houseId;
            _doorIndex = doorIndex;
            _armedAt = nowSeconds;
            _timeoutSeconds = timeoutSeconds;
            _targetMissingSince = -1f;
            return true;
        }

        /// <summary>Cancels a pending interaction (new player move order, another E, unit swap, reload).</summary>
        public void Cancel()
        {
            _armed = false;
            _wantOpen = false;
            _houseId = 0;
            _doorIndex = 0;
            _armedAt = 0f;
            _timeoutSeconds = 0f;
            _targetMissingSince = -1f;
        }

        /// <summary>
        ///     One per-frame evaluation. Deliberately ignores hover, <c>isMoving</c> and <c>hasTarget</c>: being in
        ///     reach is the only arrival condition, so a unit that stopped short of the door still fires while a
        ///     still-moving unit fires the frame it enters reach.
        /// </summary>
        /// <param name="nowSeconds">Same clock used for <see cref="Arm" />.</param>
        /// <param name="targetResolved">False when the house or its door cannot be resolved this frame.</param>
        /// <param name="planarDistanceMeters">Flattened distance from the unit to the door centre.</param>
        /// <param name="reachMeters">Interaction reach; the boundary itself is in reach.</param>
        public PendingDoorInteractionResult Tick(float nowSeconds, bool targetResolved,
            float planarDistanceMeters, float reachMeters)
        {
            if (!_armed) return PendingDoorInteractionResult.None;

            if (nowSeconds - _armedAt >= _timeoutSeconds)
            {
                Cancel();
                return PendingDoorInteractionResult.Cancelled;
            }

            if (!targetResolved)
            {
                if (_targetMissingSince < 0f) _targetMissingSince = nowSeconds;
                else if (nowSeconds - _targetMissingSince >= DefaultTargetMissingGraceSeconds)
                {
                    Cancel();
                    return PendingDoorInteractionResult.Cancelled;
                }

                return PendingDoorInteractionResult.Waiting;
            }

            _targetMissingSince = -1f;

            if (planarDistanceMeters > reachMeters) return PendingDoorInteractionResult.Waiting;

            // Fired: disarmed, but the captured intent stays readable for the one apply/log call the caller makes
            // next. Cancel() is what resets it.
            _armed = false;
            return PendingDoorInteractionResult.Fired;
        }
    }

    /// <summary>
    ///     E's result is the door's state at PRESS time, not a toggle on arrival: a walk that auto-opens the door on
    ///     the way to its approach point must not be closed again when the pending fires. Pure math, so the offline
    ///     house tests exercise both the idempotent-intent contract and the near-side approach choice.
    /// </summary>
    public static class DoorInteractionIntent
    {
        /// <summary>
        ///     Distance from the door centre to the walk target. The closed door's carve is a doorway-deep box, so
        ///     1.1 m keeps the target off it while staying well inside the 2.5 m interaction reach.
        /// </summary>
        public const float ApproachOffsetMeters = DoorApproachMath.OffsetMeters;

        /// <summary>E's result: the opposite of the door's state at press time.</summary>
        public static bool DesiredOpen(bool isOpenNow) => !isOpenNow;

        /// <summary>True when applying the intent is a no-op because the door is already in the desired state.</summary>
        public static bool AlreadyInState(bool wantOpen, bool isOpenNow) => wantOpen == isOpenNow;

        /// <summary>+1 on the outward side of the door, -1 on the room side, 0 on the door plane itself.</summary>
        public static int SideOfDoor(Vector3 center, Vector3 outward, Vector3 point) =>
            DoorApproachMath.SideOfDoor(center, outward, point);

        /// <summary>
        ///     The approach point on the SAME side of the door as <paramref name="from" />. The closed door's carve
        ///     splits the NavMesh at the opening, so a far-side target makes the walk's path partial — which is what
        ///     made the unit's auto-open logic open the very door the player was walking to.
        /// </summary>
        public static Vector3 ResolveApproach(Vector3 center, Vector3 outward, Vector3 from,
            float offsetMeters = ApproachOffsetMeters) =>
            DoorApproachMath.ResolveApproach(center, outward, from, offsetMeters);

        /// <summary>True when a NavMesh sample stayed on the actor's side instead of crossing the closed doorway.</summary>
        public static bool IsOnActorSide(Vector3 center, Vector3 outward, Vector3 from, Vector3 point) =>
            DoorApproachMath.IsOnActorSide(center, outward, from, point);

        /// <summary>The log spelling of a desired state.</summary>
        public static string StateName(bool open) => open ? "open" : "closed";
    }
}
