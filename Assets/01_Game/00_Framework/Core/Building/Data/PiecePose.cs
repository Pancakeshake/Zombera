// Yaw-only world pose: position plus rotation about +Y. No UnityEngine dependency.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Placement pose for a building piece. Yaw follows Unity's left-handed convention:
    /// 0 degrees faces +Z and positive yaw turns towards +X.
    /// </summary>
    public struct PiecePose
    {
        public Vec3 Position;
        public float YawDegrees;

        public PiecePose(Vec3 position, float yawDegrees)
        {
            Position = position;
            YawDegrees = yawDegrees;
        }

        public float YawRadians => YawDegrees * (MathF.PI / 180f);

        /// <summary>Horizontal forward direction (sin yaw, 0, cos yaw).</summary>
        public Vec3 Forward
        {
            get
            {
                var radians = YawRadians;
                return new Vec3(MathF.Sin(radians), 0f, MathF.Cos(radians));
            }
        }

        /// <summary>Horizontal right direction (cos yaw, 0, -sin yaw).</summary>
        public Vec3 Right
        {
            get
            {
                var radians = YawRadians;
                return new Vec3(MathF.Cos(radians), 0f, -MathF.Sin(radians));
            }
        }

        public PiecePose WithPosition(Vec3 position) => new PiecePose(position, YawDegrees);

        public PiecePose WithYaw(float yawDegrees) => new PiecePose(Position, yawDegrees);

        /// <summary>Yaw wrapped into [0, 360).</summary>
        public float NormalizedYawDegrees
        {
            get
            {
                var wrapped = YawDegrees % 360f;
                return wrapped < 0f ? wrapped + 360f : wrapped;
            }
        }

        public override string ToString() =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} yaw {1:0.###}", Position, YawDegrees);
    }
}
