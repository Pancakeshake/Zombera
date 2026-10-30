// Fixed-capacity internal entries for the wanted system; all arrays are preallocated by the ctor.
namespace Zombera.Wanted
{
    internal static class WantedLimits
    {
        public const int GroupActs = 32;
    }

    internal struct PerpetratorState
    {
        public long Key;
        public int Heat;
        public int Stars;
        public WantedPhase Phase;
        public float KnownX;
        public float KnownZ;
        public bool HasKnown;
        public float ArrivalAt;
        public int PackageStars;
        public int Cars;
        public int Officers;
        public bool ArmedResponse;
        public PolicePresence Presence;
        public float SearchStart;
        public float SearchUntil;
        public float CooldownAt;
        public int CooldownEntryStars;
        public float WaveAt;
        public int MemoryStars;
        public float MemoryExpiry;
        public float SubStarDecayAt;
    }

    internal struct CrimeGroup
    {
        public long TargetKey;
        public CrimeKind Crime;
        public long VictimKey;
        public float LastActTime;
        public int ActCount;
        public int StoredActs;
        public int ExtraHeat;
        public int ExtraApplied;
        public bool Reported;
        public bool Closed;
        public bool GraceActive;
        public float GraceUntil;
        public int HouseIdAtOpen;
    }

    internal struct PendingReport
    {
        public uint Sequence;
        public long ObserverKey;
        public long TargetKey;
        public CrimeKind Crime;
        public ReportPath Path;
        public int GroupIndex;
        public float CompleteAt;
        public float CrimeX;
        public float CrimeZ;
        public bool Started;
    }
}
