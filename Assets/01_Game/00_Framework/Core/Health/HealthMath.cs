// Shared pure math helpers for the health rules.
using System;

namespace Zombera.Health
{
    public static class HealthMath
    {
        public static float Clamp01(float t)
        {
            if (t < 0f) return 0f;
            if (t > 1f) return 1f;
            return t;
        }

        public static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * Clamp01(t);
        }

        public static float Exp2(float x)
        {
            return (float)Math.Pow(2.0, x);
        }
    }
}
