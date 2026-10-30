// Pure float vector math and ray-vs-vertical-capsule intersection for hitscan shot resolution.
using System;

namespace Zombera.Combat.Firearms
{
    public readonly struct Float3
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public Float3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static Float3 operator +(Float3 a, Float3 b)
        {
            return new Float3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        public static Float3 operator -(Float3 a, Float3 b)
        {
            return new Float3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static Float3 operator *(Float3 a, float scale)
        {
            return new Float3(a.X * scale, a.Y * scale, a.Z * scale);
        }

        public static float Dot(Float3 a, Float3 b)
        {
            return (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
        }

        public static Float3 Cross(Float3 a, Float3 b)
        {
            return new Float3(
                (a.Y * b.Z) - (a.Z * b.Y),
                (a.Z * b.X) - (a.X * b.Z),
                (a.X * b.Y) - (a.Y * b.X));
        }

        public float LengthSquared => (X * X) + (Y * Y) + (Z * Z);

        public float Length => (float)Math.Sqrt(LengthSquared);

        public Float3 Normalized()
        {
            var lengthSquared = LengthSquared;
            if (!(lengthSquared > 1e-12f))
            {
                return this;
            }

            var inverse = 1f / (float)Math.Sqrt(lengthSquared);
            return new Float3(X * inverse, Y * inverse, Z * inverse);
        }
    }

    public static class ShotGeometry
    {
        private const float Epsilon = 1e-12f;

        /// <summary>
        /// Rotates a local cone direction (whose +Z is the cone axis) onto an arbitrary world
        /// forward axis. Used to compose a pellet offset cone around an already-rotated shot centre.
        /// </summary>
        public static Float3 RotateOntoAxis(ConeDirection local, Float3 axis)
        {
            var lengthSquared = axis.LengthSquared;
            if (!(lengthSquared > Epsilon))
            {
                return new Float3(local.X, local.Y, local.Z);
            }

            var forward = axis * (1f / (float)Math.Sqrt(lengthSquared));
            var reference = Math.Abs(forward.Y) < 0.9f ? new Float3(0f, 1f, 0f) : new Float3(1f, 0f, 0f);
            var right = Float3.Cross(reference, forward).Normalized();
            var up = Float3.Cross(forward, right);
            return (right * local.X) + (up * local.Y) + (forward * local.Z);
        }

        /// <summary>
        /// Ray (origin + t * direction, direction unit, t >= 0) against a vertical capsule
        /// whose base point is the bottom cap's centre, total height includes both caps.
        /// </summary>
        public static bool TryIntersectCapsule(
            Float3 origin,
            Float3 direction,
            Float3 capsuleBase,
            float height,
            float radius,
            out float distance)
        {
            distance = 0f;
            var r = radius > 0f ? radius : 0f;
            var h = height > 0f ? height : 0f;
            var bottom = capsuleBase.Y + r;
            var top = capsuleBase.Y + (h > (2f * r) ? h - r : r);
            var best = float.PositiveInfinity;

            IntersectCylinderSide(origin, direction, capsuleBase.X, capsuleBase.Z, r, bottom, top, ref best);
            IntersectSphere(origin, direction, new Float3(capsuleBase.X, bottom, capsuleBase.Z), r, ref best);
            IntersectSphere(origin, direction, new Float3(capsuleBase.X, top, capsuleBase.Z), r, ref best);

            if (float.IsPositiveInfinity(best))
            {
                return false;
            }

            distance = best;
            return true;
        }

        public static bool IntersectsCapsule(
            Float3 origin,
            Float3 direction,
            Float3 capsuleBase,
            float height,
            float radius)
        {
            return TryIntersectCapsule(origin, direction, capsuleBase, height, radius, out _);
        }

        private static void IntersectCylinderSide(
            Float3 origin,
            Float3 direction,
            float centerX,
            float centerZ,
            float radius,
            float bottom,
            float top,
            ref float best)
        {
            var a = (direction.X * direction.X) + (direction.Z * direction.Z);
            if (a <= Epsilon)
            {
                return;
            }

            var ox = origin.X - centerX;
            var oz = origin.Z - centerZ;
            var b = 2f * ((ox * direction.X) + (oz * direction.Z));
            var c = (ox * ox) + (oz * oz) - (radius * radius);
            var discriminant = (b * b) - (4f * a * c);
            if (discriminant < 0f)
            {
                return;
            }

            var root = (float)Math.Sqrt(discriminant);
            var denominator = 2f * a;
            AcceptCylinderRoot(origin, direction, (-b - root) / denominator, bottom, top, ref best);
            AcceptCylinderRoot(origin, direction, (-b + root) / denominator, bottom, top, ref best);
        }

        private static void AcceptCylinderRoot(
            Float3 origin,
            Float3 direction,
            float t,
            float bottom,
            float top,
            ref float best)
        {
            if (!(t >= 0f) || t >= best)
            {
                return;
            }

            var y = origin.Y + (direction.Y * t);
            if (y >= bottom && y <= top)
            {
                best = t;
            }
        }

        private static void IntersectSphere(Float3 origin, Float3 direction, Float3 center, float radius, ref float best)
        {
            if (!(radius > 0f))
            {
                return;
            }

            var offset = origin - center;
            var b = Float3.Dot(offset, direction);
            var c = offset.LengthSquared - (radius * radius);
            var discriminant = (b * b) - c;
            if (discriminant < 0f)
            {
                return;
            }

            var root = (float)Math.Sqrt(discriminant);
            AcceptSphereRoot(-b - root, ref best);
            AcceptSphereRoot(-b + root, ref best);
        }

        private static void AcceptSphereRoot(float t, ref float best)
        {
            if (t >= 0f && t < best)
            {
                best = t;
            }
        }
    }
}
