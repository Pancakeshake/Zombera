using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>The locomotion mode a civilian animator should play.</summary>
    public enum CivilianGait
    {
        Idle = 0,
        Walk = 1,
        Run = 2
    }

    /// <summary>
    ///     Shared gait math used by both the pure simulation and the Unity animator binding, so the
    ///     offline simulator and the NUnit tests evaluate exactly the values the runtime writes.
    /// </summary>
    public static class CivilianLocomotion
    {
        /// <summary>Clip speed used before the editor builder has measured the real walk clip.</summary>
        public const float FallbackWalkClipSpeedMetersPerSecond = 1.4f;

        /// <summary>Clip speed used before the editor builder has measured the real run clip.</summary>
        public const float FallbackRunClipSpeedMetersPerSecond = 3.4f;

        /// <summary>Lowest cadence multiplier the animator's speed parameter may receive.</summary>
        public const float MinimumAnimSpeed = 0.75f;

        /// <summary>Highest cadence multiplier the animator's speed parameter may receive.</summary>
        public const float MaximumAnimSpeed = 1.3f;

        /// <summary>
        ///     Speed the chosen clip covers at its natural playback rate. A missing or non-positive
        ///     measurement falls back to the documented walk/run default, so a bad probe never divides
        ///     by zero in the animator binding.
        /// </summary>
        public static float ClipSpeedMetersPerSecond(CivilianGait gait, float walkClipSpeedMetersPerSecond,
            float runClipSpeedMetersPerSecond)
        {
            var measured = gait == CivilianGait.Run
                ? runClipSpeedMetersPerSecond
                : walkClipSpeedMetersPerSecond;
            if (measured > 0.05f) return measured;

            return gait == CivilianGait.Run
                ? FallbackRunClipSpeedMetersPerSecond
                : FallbackWalkClipSpeedMetersPerSecond;
        }

        /// <summary>
        ///     Cadence multiplier for the controller's <c>AnimSpeed</c> parameter: 1 plays the clip at its
        ///     natural rate; the clamp keeps a mismatched clip from looking slowed to a crawl or
        ///     hyperactive. Idle always returns 1, so the idle state is never time-scaled.
        /// </summary>
        public static float AnimSpeed(CivilianGait gait, float speedMetersPerSecond,
            float walkClipSpeedMetersPerSecond, float runClipSpeedMetersPerSecond)
        {
            if (gait == CivilianGait.Idle) return 1f;

            var clipSpeed = ClipSpeedMetersPerSecond(gait, walkClipSpeedMetersPerSecond,
                runClipSpeedMetersPerSecond);
            return Mathf.Clamp(speedMetersPerSecond / clipSpeed, MinimumAnimSpeed, MaximumAnimSpeed);
        }
    }
}
