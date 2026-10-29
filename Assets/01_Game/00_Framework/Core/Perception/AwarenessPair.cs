// One observer-target awareness row: meter, state, last-known point and unseen bookkeeping.
namespace Zombera.Perception
{
    public struct AwarenessPair
    {
        public int ObserverId;
        public int TargetId;
        public float Value;
        public AwarenessState State;
        public PVec2 LastKnown;
        public bool HasLastKnown;
        public float UnseenSeconds;
        public float LastVisibility;
    }
}
