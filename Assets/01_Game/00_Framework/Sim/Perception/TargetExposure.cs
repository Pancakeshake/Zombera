// Per-target perception inputs (stance, movement, stealth skill and local light).
namespace Zombera.Perception
{
    public struct TargetExposure
    {
        public int Id;
        public PVec2 Position;
        public PerceptionPosture Posture;
        public float SpeedMps;
        public int StealthLevel;
        public float Light01;
    }
}
