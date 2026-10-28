// Scope: pure, allocation-free movement/aim geometry for direct (camera-relative) control.

#region

using UnityEngine;

#endregion

namespace Zombera.Characters.DirectControl
{
    public enum DodgeDirection
    {
        Left,
        Right,
        Back,
        Forward
    }

    /// <summary>
    ///     Geometry helpers shared by direct movement, dodging and aim. Deliberately free of Quaternion
    ///     operators so the class can be unit-tested offline.
    /// </summary>
    public static class DirectMoveMath
    {
        private const float MinPlanarSqr = 0.0001f;

        /// <summary>
        ///     Maps a 2D stick/key input onto the camera's flattened basis. Degenerate cameras fall back to
        ///     world forward, never to a zero direction, and the result is clamped to unit length.
        /// </summary>
        public static Vector3 CameraRelativeMove(Vector2 input, Vector3 cameraForward)
        {
            var forward = Flatten(cameraForward);
            if (forward.sqrMagnitude < MinPlanarSqr) forward = Vector3.forward;
            else forward.Normalize();

            var right = new Vector3(forward.z, 0f, -forward.x);
            var move = forward * input.y + right * input.x;

            return Vector3.ClampMagnitude(move, 1f);
        }

        /// <summary>Moves <paramref name="current" /> toward <paramref name="target" /> at the given acceleration.</summary>
        public static Vector3 EaseVelocity(Vector3 current, Vector3 target, float acceleration, float dt)
        {
            if (dt <= 0f) return current;

            var maxDelta = Mathf.Max(0f, acceleration) * dt;
            return Vector3.MoveTowards(current, target, maxDelta);
        }

        /// <summary>Classifies a world-space dodge direction against the unit's facing by local angle.</summary>
        public static DodgeDirection ClassifyDodge(Vector3 worldDir, Vector3 unitForward)
        {
            var direction = Flatten(worldDir);
            if (direction.sqrMagnitude < MinPlanarSqr) return DodgeDirection.Back;
            direction.Normalize();

            var forward = Flatten(unitForward);
            if (forward.sqrMagnitude < MinPlanarSqr) forward = Vector3.forward;
            else forward.Normalize();

            var right = new Vector3(forward.z, 0f, -forward.x);
            var angle = Mathf.Atan2(Vector3.Dot(direction, right), Vector3.Dot(direction, forward))
                        * Mathf.Rad2Deg;
            var absAngle = Mathf.Abs(angle);

            if (absAngle <= 45f) return DodgeDirection.Forward;
            if (absAngle >= 135f) return DodgeDirection.Back;

            return angle > 0f ? DodgeDirection.Right : DodgeDirection.Left;
        }

        /// <summary>Uses the move input when present; otherwise dodges straight back from the aim direction.</summary>
        public static Vector3 ResolveDodgeDirection(Vector3 moveInputWorld, Vector3 aimForward)
        {
            var move = Flatten(moveInputWorld);
            if (move.sqrMagnitude >= MinPlanarSqr) return move.normalized;

            var back = -Flatten(aimForward);
            if (back.sqrMagnitude >= MinPlanarSqr) return back.normalized;

            return Vector3.back;
        }

        private static Vector3 Flatten(Vector3 value)
        {
            return new Vector3(value.x, 0f, value.z);
        }
    }
}
