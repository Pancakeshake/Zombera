// Fixed-size event payloads plus the event kind enum; drained by the host each frame.
namespace Zombera.Wanted
{
    public enum WantedEventKind
    {
        StarsChanged = 0,
        ReportStarted,
        ReportCompleted,
        ReportCancelled,
        ReportAbsorbed,
        TrespassWarning,
        PoliceDispatched,
        NoResponse,
        PoliceArrived,
        PursuitStarted,
        SearchStarted,
        CooldownStep,
        Cleared,
        LedgerGap
    }

    public struct WantedEvent
    {
        public WantedEventKind Kind;
        public long TargetKey;
        public long ObserverKey;
        public uint Sequence;
        public CrimeKind Crime;
        public int Stars;
        public int PreviousStars;
        public float Seconds;
        public int Cars;
        public int Officers;
        public NoResponseReason Reason;
    }
}
