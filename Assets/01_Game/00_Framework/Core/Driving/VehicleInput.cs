// Driver input frame: throttle and steer are clamped on use by the kinematics.
namespace Zombera.Driving
{
    /// <summary>Throttle -1..1 (+ forward), steer -1..1 (+ right), with an optional handbrake.</summary>
    public struct VehicleInput
    {
        public float Throttle;
        public float Steer;
        public bool Handbrake;
    }
}
