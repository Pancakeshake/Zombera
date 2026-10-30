// Axis-aligned or yaw-rotated rectangle footprint in the XZ plane. No UnityEngine dependency.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// A rectangle on the XZ plane defined by a centre, half extents and a yaw in degrees.
    /// <see cref="Contains"/> includes the boundary; <see cref="Overlaps"/> treats exactly
    /// touching edges as NOT overlapping, so adjacent 3 m pieces may share a face.
    /// Overlap is a separating-axis test on the two rectangles' four local axes.
    /// </summary>
    public readonly struct Footprint2D
    {
        /// <summary>Below this gap two projections are considered to be touching, not overlapping.</summary>
        public const float TouchingEpsilon = 0.0001f;

        public readonly Vec2 Center;
        public readonly Vec2 HalfExtents;
        public readonly float YawDegrees;

        public Footprint2D(Vec2 center, Vec2 halfExtents, float yawDegrees)
        {
            Center = center;
            HalfExtents = new Vec2(MathF.Abs(halfExtents.X), MathF.Abs(halfExtents.Y));
            YawDegrees = yawDegrees;
        }

        public Footprint2D(Vec2 center, float halfExtentX, float halfExtentZ, float yawDegrees)
            : this(center, new Vec2(halfExtentX, halfExtentZ), yawDegrees)
        {
        }

        /// <summary>Local X axis (right) in XZ: (cos yaw, -sin yaw).</summary>
        public Vec2 AxisX
        {
            get
            {
                var radians = YawDegrees * (MathF.PI / 180f);
                return new Vec2(MathF.Cos(radians), -MathF.Sin(radians));
            }
        }

        /// <summary>Local Y axis (forward) in XZ: (sin yaw, cos yaw).</summary>
        public Vec2 AxisZ
        {
            get
            {
                var radians = YawDegrees * (MathF.PI / 180f);
                return new Vec2(MathF.Sin(radians), MathF.Cos(radians));
            }
        }

        /// <summary>Footprint of a catalogue piece at a pose (half of footprint X and Z).</summary>
        public static Footprint2D FromDef(BuildPieceDef def, in PiecePose pose)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            var center = new Vec2(pose.Position.X, pose.Position.Z);
            return new Footprint2D(
                center,
                def.FootprintMeters.X * 0.5f,
                def.FootprintMeters.Z * 0.5f,
                pose.YawDegrees);
        }

        /// <summary>World point projected into the rectangle's local frame.</summary>
        public Vec2 ToLocal(Vec2 worldPoint)
        {
            var offset = worldPoint - Center;
            return new Vec2(Vec2.Dot(offset, AxisX), Vec2.Dot(offset, AxisZ));
        }

        /// <summary>Local point (in the rectangle's frame) projected into world XZ.</summary>
        public Vec2 ToWorld(Vec2 localPoint) => Center + AxisX * localPoint.X + AxisZ * localPoint.Y;

        /// <summary>True when the point is inside or on the rectangle's boundary.</summary>
        public bool Contains(Vec2 point)
        {
            var local = ToLocal(point);
            return MathF.Abs(local.X) <= HalfExtents.X + TouchingEpsilon
                && MathF.Abs(local.Y) <= HalfExtents.Y + TouchingEpsilon;
        }

        /// <summary>Separating-axis overlap test for two rotated rectangles.</summary>
        public bool Overlaps(Footprint2D other)
        {
            var offset = other.Center - Center;
            if (SeparatedOn(this, other, offset, AxisX))
            {
                return false;
            }

            if (SeparatedOn(this, other, offset, AxisZ))
            {
                return false;
            }

            if (SeparatedOn(this, other, offset, other.AxisX))
            {
                return false;
            }

            return !SeparatedOn(this, other, offset, other.AxisZ);
        }

        private static bool SeparatedOn(in Footprint2D a, in Footprint2D b, Vec2 offset, Vec2 axis)
        {
            var distance = MathF.Abs(Vec2.Dot(offset, axis));
            var radiusA = a.ProjectedRadius(axis);
            var radiusB = b.ProjectedRadius(axis);
            return distance >= radiusA + radiusB - TouchingEpsilon;
        }

        private float ProjectedRadius(Vec2 axis)
        {
            return MathF.Abs(HalfExtents.X * Vec2.Dot(AxisX, axis))
                 + MathF.Abs(HalfExtents.Y * Vec2.Dot(AxisZ, axis));
        }

        public override string ToString() =>
            string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "center {0} half {1} yaw {2:0.###}",
                Center,
                HalfExtents,
                YawDegrees);
    }
}
