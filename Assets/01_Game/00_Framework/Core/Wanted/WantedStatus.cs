// HUD-facing snapshot of one perpetrator's wanted state.
namespace Zombera.Wanted
{
    public struct WantedStatus
    {
        public int Stars;
        public int Heat;
        public WantedPhase Phase;
        public float ArrivalRemaining;
        public float SearchRemaining;
        public float CooldownRemaining;
        public float SearchAnchorX;
        public float SearchAnchorZ;
        public float SearchRadius;
        public bool HousesAllowed;
        public PolicePresence Presence;
        public int PendingReports;
        public int MemoryStars;
        public float MemoryRemaining;
    }
}
