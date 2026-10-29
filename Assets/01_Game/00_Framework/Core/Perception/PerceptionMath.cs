// Shared scalar helpers for the Unity-free perception core.
using System;

namespace Zombera.Perception
{
    internal static class PerceptionMath
    {
        public static float Clamp01(float value)
        {
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }

        public static float Lerp(float from, float to, float t)
        {
            return from + (to - from) * Clamp01(t);
        }
    }
}
