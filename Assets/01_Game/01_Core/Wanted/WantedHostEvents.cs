// Bus payloads for the wanted host: one small struct per WantedEventKind, every one IGameEvent so systems
// can subscribe through CoreEventBus without referencing the core event ring.
using Zombera.Characters;
using Zombera.Core;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    public struct WantedStarsChangedEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public int Stars;
        public int PreviousStars;
    }

    public struct WantedReportEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public long ObserverKey;
        public WantedEventKind Kind;
        public CrimeKind Crime;
        public uint Sequence;
        public float Seconds;
    }

    public struct WantedDispatchEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public int Stars;
        public int Cars;
        public int Officers;
        public float ArrivalSeconds;
    }

    public struct WantedNoResponseEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public int Stars;
        public NoResponseReason Reason;
    }

    public struct WantedPursuitEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public int Stars;
    }

    public struct WantedSearchEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public int Stars;
        public float Seconds;
    }

    public struct WantedCooldownEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public int Stars;
        public int PreviousStars;
        public float Seconds;
    }

    public struct WantedClearedEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public int PreviousStars;
    }

    public struct WantedTrespassWarningEvent : IGameEvent
    {
        public long PerpetratorKey;
        public Unit Perpetrator;
        public CrimeKind Crime;
        public float Seconds;
    }

    public struct WantedLedgerGapEvent : IGameEvent
    {
        public uint Sequence;
        public int MissingRecords;
    }

    public struct WantedLawStandingEvent : IGameEvent
    {
        public string FactionId;
        public int Delta;
        public int Standing;
        public string Reason;
    }
}
