// Ground-plane vector (XZ, metres) plus the Unity yaw convention: 0 deg = +Z, 90 deg = +X.
using System;

namespace Zombera.Perception
{
    public readonly struct PVec2
    {
        public readonly float X;
        public readonly float Z;

        public PVec2(float x, float z)
        {
            X = x;
            Z = z;
        }

        public static PVec2 operator +(PVec2 a, PVec2 b) => new PVec2(a.X + b.X, a.Z + b.Z);

        public static PVec2 operator -(PVec2 a, PVec2 b) => new PVec2(a.X - b.X, a.Z - b.Z);

        public static PVec2 operator *(PVec2 value, float scale) => new PVec2(value.X * scale, value.Z * scale);

        public static PVec2 operator *(float scale, PVec2 value) => new PVec2(value.X * scale, value.Z * scale);

        public float Length() => MathF.Sqrt(X * X + Z * Z);

        public float LengthSq() => X * X + Z * Z;

        public PVec2 Normalized()
        {
            float length = Length();
            if (length <= 0f) return new PVec2(0f, 0f);
            return new PVec2(X / length, Z / length);
        }

        public static float Dot(PVec2 a, PVec2 b) => a.X * b.X + a.Z * b.Z;

        public static float Distance(PVec2 a, PVec2 b) => (a - b).Length();

        /// <summary>Unit direction for a yaw in degrees (0 = +Z, 90 = +X, clockwise seen from above).</summary>
        public static PVec2 FromYawDegrees(float yaw)
        {
            float radians = yaw * (MathF.PI / 180f);
            return new PVec2(MathF.Sin(radians), MathF.Cos(radians));
        }

        /// <summary>
        /// Clockwise angle from <paramref name="forward"/> to <paramref name="to"/> in (-180, 180].
        /// Returns 0 when either vector is zero.
        /// </summary>
        public static float SignedAngleDegrees(PVec2 forward, PVec2 to)
        {
            float denominator = MathF.Sqrt(forward.LengthSq() * to.LengthSq());
            if (denominator <= 0f) return 0f;
            float dot = Dot(forward, to) / denominator;
            float cross = (forward.Z * to.X - forward.X * to.Z) / denominator;
            float degrees = MathF.Atan2(cross, dot) * (180f / MathF.PI);
            if (degrees <= -180f) degrees = 180f;
            return degrees;
        }
    }
}
