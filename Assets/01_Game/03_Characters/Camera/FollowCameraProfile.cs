// Scope: immutable follow-camera tuning values used by owner-keyed profile overrides.

#region

using System;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Camera follow tuning for one profile. Values are clamped to safe minima on construction so a
    ///     zero distance or smooth time can never divide or stall the follow maths.
    /// </summary>
    public readonly struct FollowCameraProfile
    {
        /// <summary>Distance from the focus point, at least 0.01.</summary>
        public float Distance { get; }

        /// <summary>Follow lerp speed, at least 0.</summary>
        public float SmoothSpeed { get; }

        /// <summary>Focus smoothing time, at least 0.01.</summary>
        public float FocusSmoothTime { get; }

        public FollowCameraProfile(float distance, float smoothSpeed, float focusSmoothTime)
        {
            Distance = ClampMinimum(distance, 0.01f);
            SmoothSpeed = ClampMinimum(smoothSpeed, 0f);
            FocusSmoothTime = ClampMinimum(focusSmoothTime, 0.01f);
        }

        private static float ClampMinimum(float value, float minimum)
        {
            return float.IsNaN(value) ? minimum : Math.Max(value, minimum);
        }
    }
}
