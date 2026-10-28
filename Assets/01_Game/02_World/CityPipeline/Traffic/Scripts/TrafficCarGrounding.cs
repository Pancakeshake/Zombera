using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Turns the four wheel-contact heights under a car (front/rear axle × left/right) into the body
    ///     height and the contact-plane pitch/roll, then smooths that pose so a 0.25 s height sample never
    ///     shows as a jump.
    /// </summary>
    /// <remarks>
    ///     Unity math only and allocation-free, so the same code runs in the Unity binding, in the offline
    ///     simulator and in the EditMode tests. The body sits on the fitted contact plane: its origin height
    ///     is the mean of the four contacts, and pitch/roll lean the body onto that plane, so every wheel
    ///     reaches the road instead of the whole car taking one centre height. Sign convention:
    ///     <see cref="Target.PitchDegrees" /> positive is nose up (the +Z end of the car higher),
    ///     <see cref="Target.RollDegrees" /> positive is the +X (right) side higher. Both are clamped, so a
    ///     kerb or a bad sample can never flip the car.
    /// </remarks>
    public static class TrafficCarGrounding
    {
        /// <summary>Nose-up limit for a car leaning on its contact plane.</summary>
        public const float MaxPitchDegrees = 8f;

        /// <summary>Right-side-up limit for a car leaning on its contact plane.</summary>
        public const float MaxRollDegrees = 6f;

        /// <summary>Time constant that makes a 0.25 s height step read as a lean instead of a jump.</summary>
        public const float DefaultSmoothingSeconds = 0.15f;

        /// <summary>Shortest axle separation accepted; a degenerate layout falls back to this.</summary>
        public const float MinimumWheelbaseMeters = 0.1f;

        /// <summary>Narrowest track accepted; a degenerate layout falls back to this.</summary>
        public const float MinimumTrackMeters = 0.1f;

        /// <summary>One sampled pose: the body height plus the contact-plane pitch and roll.</summary>
        public readonly struct Target
        {
            public Target(float y, float pitchDegrees, float rollDegrees)
            {
                Y = y;
                PitchDegrees = pitchDegrees;
                RollDegrees = rollDegrees;
                IsValid = true;
            }

            /// <summary>Body-origin height: the fitted contact plane's height under the car's centre.</summary>
            public float Y { get; }

            /// <summary>Positive = the +Z end of the car is higher.</summary>
            public float PitchDegrees { get; }

            /// <summary>Positive = the +X (right) side is higher.</summary>
            public float RollDegrees { get; }

            /// <summary>False for <c>default</c> and for a sample containing a non-finite height.</summary>
            public bool IsValid { get; }
        }

        /// <summary>Smoothed pose carried by one car between ticks.</summary>
        public struct State
        {
            public float Y;
            public float PitchDegrees;
            public float RollDegrees;

            /// <summary>False until the first valid target has been applied.</summary>
            public bool Initialized;
        }

        /// <summary>
        ///     Body height on the fitted contact plane (the four contacts' mean), pitch from the front/rear
        ///     axle averages and roll from the left/right averages. A non-finite contact makes the target
        ///     invalid so the caller keeps the previous pose instead of teleporting to zero.
        /// </summary>
        public static Target FromContacts(
            float frontLeft,
            float frontRight,
            float rearLeft,
            float rearRight,
            float wheelbaseMeters,
            float trackMeters)
        {
            if (!IsFinite(frontLeft) || !IsFinite(frontRight) || !IsFinite(rearLeft) || !IsFinite(rearRight))
                return default;

            var wheelbase = Mathf.Max(MinimumWheelbaseMeters, wheelbaseMeters);
            var track = Mathf.Max(MinimumTrackMeters, trackMeters);
            var front = 0.5f * (frontLeft + frontRight);
            var rear = 0.5f * (rearLeft + rearRight);
            var left = 0.5f * (frontLeft + rearLeft);
            var right = 0.5f * (frontRight + rearRight);

            var pitch = Mathf.Asin(Mathf.Clamp((front - rear) / wheelbase, -1f, 1f)) * Mathf.Rad2Deg;
            var roll = Mathf.Asin(Mathf.Clamp((right - left) / track, -1f, 1f)) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, -MaxPitchDegrees, MaxPitchDegrees);
            roll = Mathf.Clamp(roll, -MaxRollDegrees, MaxRollDegrees);

            // The body origin is the fitted contact plane's height under the car: the mean of the four
            // contacts. The tilt then reproduces every contact as closely as a rigid plane can; on a plane
            // (flat, sloped, or a crown that does not cross the footprint) all four wheels sit ON the
            // surface, and the only residual is the surface's departure from that plane.
            var y = 0.25f * (frontLeft + frontRight + rearLeft + rearRight);
            return new Target(y, pitch, roll);
        }

        /// <summary>Jumps straight to <paramref name="target" />; used once, when a car is first bound.</summary>
        public static void Snap(ref State state, in Target target)
        {
            if (!target.IsValid) return;
            state.Y = target.Y;
            state.PitchDegrees = target.PitchDegrees;
            state.RollDegrees = target.RollDegrees;
            state.Initialized = true;
        }

        /// <summary>
        ///     Exponential approach to <paramref name="target" /> with <paramref name="timeConstantSeconds" />.
        ///     Frame-rate independent: <c>alpha = 1 - exp(-dt / tau)</c>, so the same pose is reached at 30 Hz
        ///     and at 144 Hz.
        /// </summary>
        public static void Smooth(ref State state, in Target target, float deltaTimeSeconds,
            float timeConstantSeconds)
        {
            if (!target.IsValid) return;
            if (!state.Initialized)
            {
                Snap(ref state, target);
                return;
            }

            if (deltaTimeSeconds <= 0f) return;

            var alpha = timeConstantSeconds <= 0f
                ? 1f
                : 1f - Mathf.Exp(-deltaTimeSeconds / timeConstantSeconds);
            alpha = Mathf.Clamp01(alpha);
            state.Y += (target.Y - state.Y) * alpha;
            state.PitchDegrees += (target.PitchDegrees - state.PitchDegrees) * alpha;
            state.RollDegrees += (target.RollDegrees - state.RollDegrees) * alpha;
        }

        /// <summary>
        ///     Travel yaw plus the contact-plane lean; the yaw itself is never changed. Built from half-angle
        ///     sin/cos and the managed quaternion product, so this is pure math (Unity's Euler/LookRotation
        ///     are native calls the offline harness cannot invoke).
        /// </summary>
        public static Quaternion Compose(Quaternion yaw, in State state)
        {
            var halfPitch = -state.PitchDegrees * Mathf.Deg2Rad * 0.5f;
            var halfRoll = state.RollDegrees * Mathf.Deg2Rad * 0.5f;
            var pitch = new Quaternion(Mathf.Sin(halfPitch), 0f, 0f, Mathf.Cos(halfPitch));
            var roll = new Quaternion(0f, 0f, Mathf.Sin(halfRoll), Mathf.Cos(halfRoll));
            return yaw * (pitch * roll);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
