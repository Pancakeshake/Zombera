// Facade for the pure wanted core: fields, construction, tick order and reset.
using System;

namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        private readonly WantedTuning _tuning;
        private readonly IWitnessSource _source;
        private readonly IWantedWorld _world;
        private readonly WitnessView[] _feedBuffer;
        private readonly PerpetratorState[] _perps;
        private readonly CrimeGroup[] _groups;
        private readonly uint[][] _groupActIds;
        private readonly PendingReport[] _reports;
        private readonly WantedEvent[] _events;

        private int _perpCount;
        private int _groupCount;
        private int _reportCount;
        private int _eventHead;
        private int _eventCount;
        private int _droppedEvents;
        private uint _cursor;
        private int _ledgerGapRecords;
        private int _rejectedItems;
        private bool _gapEventEmitted;
        private float _now;

        public WantedSystem(WantedTuning tuning, IWitnessSource source, IWantedWorld world)
        {
            _tuning = tuning ?? WantedTuning.CreateDefault();
            _source = source;
            _world = world;

            int feedCapacity = _tuning.FeedBatch < 1 ? 1 : _tuning.FeedBatch;
            _feedBuffer = new WitnessView[feedCapacity];

            int perpCapacity = _tuning.MaxPerpetrators < 0 ? 0 : _tuning.MaxPerpetrators;
            _perps = new PerpetratorState[perpCapacity];

            int groupCapacity = _tuning.MaxGroups < 0 ? 0 : _tuning.MaxGroups;
            _groups = new CrimeGroup[groupCapacity];
            _groupActIds = new uint[groupCapacity][];
            for (int i = 0; i < groupCapacity; i++)
            {
                _groupActIds[i] = new uint[WantedLimits.GroupActs];
            }

            int reportCapacity = _tuning.MaxPendingReports < 0 ? 0 : _tuning.MaxPendingReports;
            _reports = new PendingReport[reportCapacity];

            int eventCapacity = _tuning.EventCapacity < 0 ? 0 : _tuning.EventCapacity;
            _events = new WantedEvent[eventCapacity];
        }

        public int PendingReportCount => _reportCount;

        public int LedgerGapRecords => _ledgerGapRecords;

        public int DroppedEvents => _droppedEvents;

        public int RejectedItems => _rejectedItems;

        public void Tick(float nowSeconds)
        {
            _now = nowSeconds;
            PullFeed();
            ResolveGraceGroups();
            AdvanceReports();
            PurgeGroups();
            AdvancePerpetrators();
        }

        public void ResetAll()
        {
            Array.Clear(_perps, 0, _perpCount);
            Array.Clear(_reports, 0, _reportCount);
            Array.Clear(_groups, 0, _groupCount);
            Array.Clear(_events, 0, _events.Length);
            _perpCount = 0;
            _groupCount = 0;
            _reportCount = 0;
            _eventHead = 0;
            _eventCount = 0;
            _droppedEvents = 0;
            _cursor = 0u;
            _ledgerGapRecords = 0;
            _rejectedItems = 0;
            _gapEventEmitted = false;
            _now = 0f;
        }

        private int FindPerpetrator(long targetKey)
        {
            for (int i = 0; i < _perpCount; i++)
            {
                if (_perps[i].Key == targetKey) return i;
            }
            return -1;
        }
    }
}
