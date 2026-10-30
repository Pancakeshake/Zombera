// Pure managed 2D vector in the XZ plane. No UnityEngine dependency.
using System;
using System.Globalization;

namespace Zombera.Building
{
    /// <summary>Two-component value type used for XZ positions, axes and half extents.</summary>
    public readonly struct Vec2 : IEquatable<Vec2>
    {
        public readonly float X;
        public readonly float Y;

        public Vec2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public static readonly Vec2 Zero = new Vec2(0f, 0f);
        public static readonly Vec2 One = new Vec2(1f, 1f);
        public static readonly Vec2 UnitX = new Vec2(1f, 0f);
        public static readonly Vec2 UnitY = new Vec2(0f, 1f);

        public float LengthSquared => X * X + Y * Y;

        public float Length => MathF.Sqrt(LengthSquared);

        /// <summary>Unit length copy, or <see cref="Zero"/> for a degenerate vector.</summary>
        public Vec2 Normalized
        {
            get
            {
                var length = Length;
                return length > 1e-6f ? new Vec2(X / length, Y / length) : Zero;
            }
        }

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);

        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);

        public static Vec2 operator -(Vec2 value) => new Vec2(-value.X, -value.Y);

        public static Vec2 operator *(Vec2 value, float scale) => new Vec2(value.X * scale, value.Y * scale);

        public static Vec2 operator *(float scale, Vec2 value) => value * scale;

        public static Vec2 operator /(Vec2 value, float scale) => new Vec2(value.X / scale, value.Y / scale);

        public static float Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;

        public float Dot(Vec2 other) => Dot(this, other);

        /// <summary>2D cross product (z component); positive when <paramref name="b"/> is left of <paramref name="a"/>.</summary>
        public static float Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;

        public static float Distance(Vec2 a, Vec2 b) => (a - b).Length;

        public float DistanceTo(Vec2 other) => Distance(this, other);

        public bool Equals(Vec2 other) => X.Equals(other.X) && Y.Equals(other.Y);

        public override bool Equals(object obj) => obj is Vec2 other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (X.GetHashCode() * 397) ^ Y.GetHashCode();
            }
        }

        public static bool operator ==(Vec2 a, Vec2 b) => a.Equals(b);

        public static bool operator !=(Vec2 a, Vec2 b) => !a.Equals(b);

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###})", X, Y);
    }
}
