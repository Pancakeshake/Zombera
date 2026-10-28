// InteriorFillMath.cs
// Unity-free easing and scale maths for the cut-away house interior ambient fill.
// Kept free of UnityEngine so the values can be exercised by the offline console.

namespace Zombera.World.Enviro
{
    public static class InteriorFillMath
    {
        // Float accumulation over 50 frame steps lands a hair short of the target at exactly
        // easeSeconds; snap that last epsilon so a 0.5 s ease really reaches 1 / 0 at 0.5 s.
        private const float SnapEpsilon = 1e-6f;

        /// <summary>
        /// Linear move of <paramref name="current"/> toward 1 (inside) or 0 (outside) at
        /// <c>1 / easeSeconds</c> per second, clamped to [0,1]. A non-positive ease snaps.
        /// </summary>
        public static float Ease(float current, bool inside, float dtSeconds, float easeSeconds)
        {
            var clamped = Clamp01(current);
            var target = inside ? 1f : 0f;
            if (easeSeconds <= 0f)
                return target;
            if (!(dtSeconds > 0f) || clamped == target)
                return clamped;

            var step = dtSeconds / easeSeconds;
            if (clamped < target)
            {
                var next = clamped + step;
                return next >= target - SnapEpsilon ? target : next;
            }

            var previous = clamped - step;
            return previous <= target + SnapEpsilon ? target : previous;
        }

        /// <summary>Ambient multiplier for a fill in [0,1]: <c>1 + k * clamp01(fill)</c>.</summary>
        public static float AmbientScale(float fill, float k)
        {
            return 1f + k * Clamp01(fill);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
                return 0f;
            if (value > 1f)
                return 1f;
            return value;
        }
    }
}
