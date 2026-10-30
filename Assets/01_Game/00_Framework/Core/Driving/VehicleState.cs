// Vehicle pose and body-frame velocity; yaw 0 faces +Z, positive yaw turns clockwise seen from above.
using System;

namespace Zombera.Driving
{
    /// <summary>Mutable vehicle simulation state. Body frame: forward +Z, lateral positive to the right.</summary>
    public struct VehicleState
    {
        public float X;
        public float Z;

        /// <summary>Radians; 0 = +Z forward, positive = clockwise seen from above (heading = (sin, cos)).</summary>
        public float Yaw;

        public float ForwardSpeed;
        public float LateralSpeed;
        public float SteerAngle;
        public float Health;

        public readonly float Speed
        {
            get
            {
                return MathF.Sqrt((ForwardSpeed * ForwardSpeed) + (LateralSpeed * LateralSpeed));
            }
        }

        public readonly float HeadingX
        {
            get
            {
                return MathF.Sin(Yaw);
            }
        }

        public readonly float HeadingZ
        {
            get
            {
                return MathF.Cos(Yaw);
            }
        }

        public readonly float VelocityX
        {
            get
            {
                return (ForwardSpeed * MathF.Sin(Yaw)) + (LateralSpeed * MathF.Cos(Yaw));
            }
        }

        public readonly float VelocityZ
        {
            get
            {
                return (ForwardSpeed * MathF.Cos(Yaw)) - (LateralSpeed * MathF.Sin(Yaw));
            }
        }
    }
}
