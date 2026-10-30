// Pure managed 3D vector (Y up). No UnityEngine dependency.
using System;
using System.Globalization;

namespace Zombera.Building
{
    /// <summary>Three-component value type used for positions, extents and directions.</summary>
    public readonly struct Vec3 : IEquatable<Vec3>
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly Vec3 Zero = new Vec3(0f, 0f, 0f);
        public static readonly Vec3 One = new Vec3(1f, 1f, 1f);
        public static readonly Vec3 Up = new Vec3(0f, 1f, 0f);
        public static readonly Vec3 Right = new Vec3(1f, 0f, 0f);
        public static readonly Vec3 Forward = new Vec3(0f, 0f, 1f);

        public float LengthSquared => X * X + Y * Y + Z * Z;

        public float Length => MathF.Sqrt(LengthSquared);

        /// <summary>Horizontal (XZ) length; yaw-only maths never needs the Y term.</summary>
        public float LengthXZ => MathF.Sqrt(X * X + Z * Z);

        /// <summary>The XZ projection, for footprint and placement work.</summary>
        public Vec2 XZ => new Vec2(X, Z);

        /// <summary>Unit length copy, or <see cref="Zero"/> for a degenerate vector.</summary>
        public Vec3 Normalized
        {
            get
            {
                var length = Length;
                return length > 1e-6f ? new Vec3(X / length, Y / length, Z / length) : Zero;
            }
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static Vec3 operator -(Vec3 value) => new Vec3(-value.X, -value.Y, -value.Z);

        public static Vec3 operator *(Vec3 value, float scale) =>
            new Vec3(value.X * scale, value.Y * scale, value.Z * scale);

        public static Vec3 operator *(float scale, Vec3 value) => value * scale;

        public static Vec3 operator /(Vec3 value, float scale) =>
            new Vec3(value.X / scale, value.Y / scale, value.Z / scale);

        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public float Dot(Vec3 other) => Dot(this, other);

        public static Vec3 Cross(Vec3 a, Vec3 b) =>
            new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public static float Distance(Vec3 a, Vec3 b) => (a - b).Length;

        public float DistanceTo(Vec3 other) => Distance(this, other);

        public bool Equals(Vec3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        public override bool Equals(object obj) => obj is Vec3 other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = X.GetHashCode();
                hash = (hash * 397) ^ Y.GetHashCode();
                hash = (hash * 397) ^ Z.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(Vec3 a, Vec3 b) => a.Equals(b);

        public static bool operator !=(Vec3 a, Vec3 b) => !a.Equals(b);

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", X, Y, Z);
    }
}
