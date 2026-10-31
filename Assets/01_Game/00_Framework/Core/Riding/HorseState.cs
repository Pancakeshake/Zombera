// Horse pose, speed, gait and stamina; yaw 0 faces +Z and positive yaw turns toward +X.
namespace Zombera.Riding
{
    /// <summary>Mutable horse simulation state. Heading is (sin yaw, cos yaw) in the XZ plane.</summary>
    public struct HorseState
    {
        public float X;
        public float Z;

        /// <summary>Degrees; 0 = +Z forward, 90 = +X, wrapped to [0, 360).</summary>
        public float YawDegrees;

        /// <summary>Forward speed in metres per second; never negative.</summary>
        public float Speed;

        public HorseGait Gait;

        /// <summary>Remaining stamina in [0, <see cref="HorseTuning.StaminaMax" />].</summary>
        public float Stamina;

        /// <summary>Whole-step backlog; advanced only by <see cref="HorseModel" />.</summary>
        internal float StepAccumulator;
    }
}
