// Vehicle handling presets: speed, acceleration, braking, steering, grip and health per car class.
namespace Zombera.Driving
{
    /// <summary>Per-vehicle tuning; public fields so a host can serialize them later.</summary>
    public sealed class VehicleTuning
    {
        public float MaxForwardSpeed = 28f;
        public float MaxReverseSpeed = 6f;
        public float Acceleration = 6.5f;
        public float ReverseAcceleration = 4f;
        public float BrakeDeceleration = 12f;
        public float RollingDeceleration = 0.6f;

        /// <summary>Per metre of speed squared: dv = AeroDrag * v * v * dt.</summary>
        public float AeroDrag = 0.0025f;

        public float MaxSteerDegrees = 32f;
        public float HighSpeedSteerFactor = 0.35f;
        public float SteerRateDegrees = 120f;
        public float SteerReturnRateDegrees = 180f;
        public float Wheelbase = 2.7f;
        public float LateralGrip = 8f;
        public float HandbrakeGrip = 1.5f;
        public float HandbrakeDeceleration = 6f;

        /// <summary>Grip-limited lateral acceleration while cornering (m/s^2); skipped under handbrake.</summary>
        public float MaxLateralAcceleration = 9f;

        public float MaxHealth = 100f;

        public static VehicleTuning Sedan()
        {
            return new VehicleTuning();
        }

        public static VehicleTuning Jeep()
        {
            return new VehicleTuning
            {
                MaxForwardSpeed = 25f,
                Acceleration = 5.5f,
                Wheelbase = 2.8f,
                LateralGrip = 7f,
                MaxLateralAcceleration = 8f,
                MaxHealth = 130f
            };
        }

        public static VehicleTuning Ute()
        {
            return new VehicleTuning
            {
                MaxForwardSpeed = 24f,
                Acceleration = 5f,
                Wheelbase = 3.1f,
                LateralGrip = 7f,
                MaxLateralAcceleration = 7.5f,
                MaxHealth = 140f
            };
        }

        public static VehicleTuning Interceptor()
        {
            return new VehicleTuning
            {
                MaxForwardSpeed = 36f,
                Acceleration = 8.5f,
                Wheelbase = 2.9f,
                LateralGrip = 9f,
                MaxLateralAcceleration = 10f,
                MaxHealth = 120f
            };
        }
    }
}
