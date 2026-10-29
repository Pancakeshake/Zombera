// Scope: pure facing-source selection and flattened-yaw math for direct control.

#region

using UnityEngine;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>Where a directly controlled unit should look this frame, highest priority first.</summary>
    public enum DirectFacingSource
    {
        None,
        CameraForward,
        CombatTarget,
        CursorAim
    }

    /// <summary>
    ///     Facing geometry for direct control: flattens a camera forward onto the ground, converts it to a yaw
    ///     and steps the yaw without overshoot. Deliberately free of Quaternion/Time so it can be tested offline.
    /// </summary>
    public static class DirectFacingMath
    {
        private const float MinPlanarSqr = 0.0001f;

        /// <summary>
        ///     Flattens <paramref name="forward" /> onto XZ and normalizes it. A camera looking straight down or up
        ///     has no usable XZ forward, so the XZ of <paramref name="up" /> is used instead. Returns false only
        ///     when both are vertical.
        /// </summary>
        public static bool TryFlattenCameraForward(Vector3 forward, Vector3 up, out Vector3 flat)
        {
            flat = new Vector3(forward.x, 0f, forward.z);
            if (flat.sqrMagnitude > MinPlanarSqr)
            {
                flat.Normalize();
                return true;
            }

            flat = new Vector3(up.x, 0f, up.z);
            if (flat.sqrMagnitude > MinPlanarSqr)
            {
                flat.Normalize();
                return true;
            }

            flat = Vector3.zero;
            return false;
        }

        /// <summary>Yaw in degrees around +Y for a ground-flat direction; 0 looks along +Z.</summary>
        public static float YawDegrees(Vector3 flatDirection)
        {
            return Mathf.Atan2(flatDirection.x, flatDirection.z) * Mathf.Rad2Deg;
        }

        /// <summary>
        ///     Steps <paramref name="currentYaw" /> toward <paramref name="targetYaw" /> by at most
        ///     <paramref name="degreesPerSecond" /> times <paramref name="deltaTime" />, taking the shortest way
        ///     around the circle and arriving exactly without overshoot.
        /// </summary>
        public static float StepYaw(float currentYaw, float targetYaw, float degreesPerSecond, float deltaTime)
        {
            var maxDelta = Mathf.Max(0f, degreesPerSecond) * Mathf.Max(0f, deltaTime);
            return Mathf.MoveTowardsAngle(currentYaw, targetYaw, maxDelta);
        }

        /// <summary>
        ///     Picks the facing source by priority: firearm aim, then block, then a held combat target, then the
        ///     camera, and finally the cursor. A combat facing is pointable at an attacker while the melee block
        ///     arc is up; the camera otherwise wins so orbiting it turns the unit.
        /// </summary>
        public static DirectFacingSource ChooseSource(
            bool firearmAiming,
            bool blockHeld,
            bool hasCombatTarget,
            bool hasCursorAim,
            bool hasCameraForward)
        {
            if (firearmAiming && hasCursorAim) return DirectFacingSource.CursorAim;
            if (blockHeld && hasCursorAim) return DirectFacingSource.CursorAim;
            if (hasCombatTarget) return DirectFacingSource.CombatTarget;
            if (hasCameraForward) return DirectFacingSource.CameraForward;
            if (hasCursorAim) return DirectFacingSource.CursorAim;

            return DirectFacingSource.None;
        }
    }
}
