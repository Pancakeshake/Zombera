// SimMath.cs — Deterministic managed math for Zombera.Sim.
// Uses pure arithmetic and polynomial approximations for trig so Mono, IL2CPP, and .NET produce identical results
// across Gate G4 parity tests without C-runtime libm transcendental drift.

using System;

namespace Zombera.Sim
{
    public static class SimMath
    {
        public const float Pi = 3.14159265358979323846f;
        public const float TwoPi = 6.28318530717958647692f;
        public const float HalfPi = 1.57079632679489661923f;
        public const float Deg2Rad = Pi / 180f;
        public const float Rad2Deg = 180f / Pi;

        public static float Abs(float v) => v < 0f ? -v : v;
        public static int Abs(int v) => v < 0 ? -v : v;
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;

        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            return value > max ? max : value;
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            return value > max ? max : value;
        }

        public static float Clamp01(float value) => Clamp(value, 0f, 1f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        public static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        public static int FloorToInt(float value)
        {
            var i = (int)value;
            return value < i ? i - 1 : i;
        }

        public static int CeilToInt(float value)
        {
            var i = (int)value;
            return value > i ? i + 1 : i;
        }

        public static int RoundToInt(float value) => (int)Math.Round(value, MidpointRounding.ToEven);

        public static float Repeat(float t, float length)
        {
            if (length <= 0f) return 0f;
            var r = t - FloorToInt(t / length) * length;
            return Clamp(r, 0f, length);
        }

        public static float Sqrt(float value)
        {
            if (!(value > 0f)) return 0f;
            // Managed IEEE-754 bit-exact double sqrt cast to float; IEEE 754 requires exact half-ULP rounding across runtimes.
            return (float)Math.Sqrt(value);
        }

        /// <summary>Deterministic polynomial sine accurate to ~1e-6 across all runtimes (no libm Sin).</summary>
        public static float Sin(float radians)
        {
            if (!IsFinite(radians)) return 0f;
            var x = WrapAngleRad(radians);
            if (x > HalfPi) x = Pi - x;
            else if (x < -HalfPi) x = -Pi - x;
            var x2 = x * x;
            // Minimax odd polynomial on [-pi/2, pi/2]
            return x * (1f + x2 * (-0.166666567f + x2 * (0.008332968f + x2 * (-0.000198074f + x2 * 0.000002601f))));
        }

        /// <summary>Deterministic polynomial cosine derived from <see cref="Sin"/>.</summary>
        public static float Cos(float radians) => Sin(radians + HalfPi);

        /// <summary>Deterministic Atan2 without C-runtime libm calls; error &lt; 2e-5 rad.</summary>
        public static float Atan2(float y, float x)
        {
            if (x == 0f && y == 0f) return 0f;
            var ax = Abs(x);
            var ay = Abs(y);
            var swap = ay > ax;
            var z = swap ? (ax / ay) : (ay / ax);
            var z2 = z * z;
            var a = z * (0.9998660f + z2 * (-0.3302995f + z2 * (0.1801410f + z2 * (-0.0851330f + z2 * 0.0208351f))));
            if (swap) a = HalfPi - a;
            if (x < 0f) a = Pi - a;
            return y < 0f ? -a : a;
        }

        /// <summary>Wraps radians into (-pi, pi].</summary>
        public static float WrapAngleRad(float radians)
        {
            var k = FloorToInt((radians + Pi) / TwoPi);
            return radians - k * TwoPi;
        }

        /// <summary>Shortest signed angle delta in degrees within (-180, 180].</summary>
        public static float DeltaAngleDeg(float current, float target)
        {
            var d = Repeat(target - current, 360f);
            if (d > 180f) d -= 360f;
            return d;
        }

        public static float YawDegFromXZ(float dx, float dz)
        {
            if (dx * dx + dz * dz < 1e-10f) return 0f;
            return Atan2(dx, dz) * Rad2Deg;
        }

        public static SimVec2 ForwardXZFromYawDeg(float yawDeg)
        {
            var rad = yawDeg * Deg2Rad;
            return new SimVec2(Sin(rad), Cos(rad));
        }

        public static uint Fnv1aStep(uint hash, int value)
        {
            unchecked
            {
                hash ^= (uint)value;
                return hash * 16777619u;
            }
        }

        public static uint Fnv1aString(uint hash, string text)
        {
            if (string.IsNullOrEmpty(text)) return Fnv1aStep(hash, 0);
            for (var i = 0; i < text.Length; i++) hash = Fnv1aStep(hash, text[i]);
            return hash;
        }
    }
}
