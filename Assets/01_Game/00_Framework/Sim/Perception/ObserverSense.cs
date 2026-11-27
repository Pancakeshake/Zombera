// Per-observer perception inputs (zombie range, NPC perception multiplier, hearing boost).
namespace Zombera.Perception
{
    public struct ObserverSense
    {
        public int Id;
        public PVec2 Position;
        public float FacingYawDegrees;
        public float SightRange;
        public float PerceptionMultiplier;
        public float HearingMultiplier;
    }
}
