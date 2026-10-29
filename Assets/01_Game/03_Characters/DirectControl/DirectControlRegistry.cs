// Scope: process-wide owner of the single unit currently under direct (WASD) player control.

#region

using System;
using UnityEngine;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Holds the one unit the player is directly driving. Other systems ask this registry whether a
    ///     unit is directly controlled and must therefore stand aside.
    /// </summary>
    public static class DirectControlRegistry
    {
        private static DirectControlSuspension _suspension = CreateSuspension();

        public static Unit Current { get; private set; }

        public static bool HasActive => Current != null;

        /// <summary>Frame in which Esc exited direct mode, so the HUD does not also act on the same key press.</summary>
        public static int EscConsumedFrame { get; set; } = -1;

        /// <summary>Raised with the new current unit, or null when control is released.</summary>
        public static event Action<Unit> Changed;

        /// <summary>Raised only when direct control starts or stops being suspended.</summary>
        public static event Action<bool> SuspendedChanged;

        /// <summary>True while any owner holds direct control suspended.</summary>
        public static bool IsSuspended => _suspension.IsSuspended;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Current = null;
            EscConsumedFrame = -1;
            _suspension = CreateSuspension();
            Changed = null;
            SuspendedChanged = null;
        }

        /// <summary>
        ///     Suspends direct control on behalf of <paramref name="owner" />. Idempotent per owner; calling again
        ///     updates that owner's face point and keeps its place in the order. A null owner is ignored.
        /// </summary>
        public static void Suspend(object owner, Vector3? facePoint = null)
        {
            _suspension.Suspend(owner, facePoint);
        }

        /// <summary>Removes only <paramref name="owner" />'s suspension; an unknown owner is a no-op.</summary>
        public static void Resume(object owner)
        {
            _suspension.Resume(owner);
        }

        /// <summary>Updates the face point of an already-suspended owner; a no-op for any other owner.</summary>
        public static void UpdateSuspendFacePoint(object owner, Vector3 facePoint)
        {
            _suspension.UpdateFacePoint(owner, facePoint);
        }

        /// <summary>The face point held by the newest suspended owner that has one.</summary>
        public static bool TryGetSuspendFacePoint(out Vector3 facePoint)
        {
            return _suspension.TryGetFacePoint(out facePoint);
        }

        private static DirectControlSuspension CreateSuspension()
        {
            var suspension = new DirectControlSuspension();
            suspension.Changed += OnSuspensionChanged;

            return suspension;
        }

        private static void OnSuspensionChanged(bool suspended)
        {
            SuspendedChanged?.Invoke(suspended);
        }

        public static bool IsDirectlyControlled(Unit unit)
        {
            // Unity's overloaded == treats a destroyed object as null, which is exactly the requested
            // null/destroyed behaviour. ReferenceEquals then keeps two live-but-different units apart.
            if (unit == null) return false;

            var current = Current;
            if (current == null) return false;

            return ReferenceEquals(current, unit);
        }

        /// <summary>Takes direct control of <paramref name="unit" />, replacing any previous owner.</summary>
        /// <returns>False when the unit is null or destroyed.</returns>
        public static bool Acquire(Unit unit)
        {
            if (unit == null) return false;

            Current = unit;
            Changed?.Invoke(unit);
            return true;
        }

        /// <summary>Releases direct control only when <paramref name="unit" /> is the current owner.</summary>
        public static void Release(Unit unit)
        {
            if (unit == null) return;
            if (!ReferenceEquals(Current, unit)) return;

            Current = null;
            Changed?.Invoke(null);
        }
    }
}
