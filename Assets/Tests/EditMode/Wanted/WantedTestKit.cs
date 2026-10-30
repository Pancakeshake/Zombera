// Offline fakes for the wanted core: a settable witness ledger and a settable world.
using System.Collections.Generic;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class FakeWitnessSource : IWitnessSource
    {
        private readonly List<WitnessView> _records = new List<WitnessView>();
        private uint _nextSequence = 1u;

        public int Count => _records.Count;

        public void Clear()
        {
            _records.Clear();
            _nextSequence = 1u;
        }

        public WitnessView Add(
            long observerKey,
            long targetKey,
            CrimeKind crime,
            float timeSeconds,
            uint actId = 0u,
            long victimKey = 0L,
            bool police = false,
            int seed = 0,
            float x = 0f,
            float z = 0f,
            uint sequence = 0u)
        {
            var record = new WitnessView();
            record.Sequence = sequence == 0u ? _nextSequence++ : sequence;
            if (record.Sequence >= _nextSequence) _nextSequence = record.Sequence + 1u;
            record.ObserverKey = observerKey;
            record.TargetKey = targetKey;
            record.VictimKey = victimKey;
            record.ActId = actId;
            record.Crime = crime;
            record.TimeSeconds = timeSeconds;
            record.X = x;
            record.Z = z;
            record.ObserverIsPolice = police;
            record.ObserverSeed = seed;
            _records.Add(record);
            return record;
        }

        public int CopySince(uint afterSequence, WitnessView[] dest)
        {
            if (dest == null || dest.Length == 0) return 0;
            int count = 0;
            for (int i = 0; i < _records.Count; i++)
            {
                if (_records[i].Sequence <= afterSequence) continue;
                dest[count] = _records[i];
                count++;
                if (count == dest.Length) return count;
            }
            return count;
        }
    }

    public sealed class FakeWantedWorld : IWantedWorld
    {
        public readonly Dictionary<long, ObserverView> Observers = new Dictionary<long, ObserverView>();
        public readonly Dictionary<long, PerpetratorView> Perpetrators = new Dictionary<long, PerpetratorView>();
        public readonly Dictionary<long, PoliceAwareness> Awareness = new Dictionary<long, PoliceAwareness>();

        public CityContext City = new CityContext
        {
            Collapse01 = 0f,
            LivingOfficers = 10,
            HasStation = true,
            StationX = 0f,
            StationZ = 0f
        };

        public float RouteMeters = -1f;
        public int RouteQueries;

        public void SetObserver(long key, bool alive = true, bool incapacitated = false, float x = 0f, float z = 0f)
        {
            var view = new ObserverView();
            view.Alive = alive;
            view.Incapacitated = incapacitated;
            view.X = x;
            view.Z = z;
            Observers[key] = view;
        }

        public void SetPerpetrator(long key, bool exists = true, float x = 0f, float z = 0f, int houseId = -1, bool insideClosedHouse = false)
        {
            var view = new PerpetratorView();
            view.Exists = exists;
            view.X = x;
            view.Z = z;
            view.HouseId = houseId;
            view.InsideClosedHouse = insideClosedHouse;
            Perpetrators[key] = view;
        }

        public void SetAwareness(long key, bool alerted, bool hasLastKnown = false, float lastKnownX = 0f, float lastKnownZ = 0f)
        {
            var view = new PoliceAwareness();
            view.AnyAlerted = alerted;
            view.HasLastKnown = hasLastKnown;
            view.LastKnownX = lastKnownX;
            view.LastKnownZ = lastKnownZ;
            Awareness[key] = view;
        }

        public void SetCity(float collapse01 = 0f, int livingOfficers = 10, bool hasStation = true, float stationX = 0f, float stationZ = 0f)
        {
            City.Collapse01 = collapse01;
            City.LivingOfficers = livingOfficers;
            City.HasStation = hasStation;
            City.StationX = stationX;
            City.StationZ = stationZ;
        }

        public bool TryGetObserver(long observerKey, out ObserverView view)
        {
            return Observers.TryGetValue(observerKey, out view);
        }

        public bool TryGetPerpetrator(long targetKey, out PerpetratorView view)
        {
            return Perpetrators.TryGetValue(targetKey, out view);
        }

        public bool TryGetPoliceAwareness(long targetKey, out PoliceAwareness view)
        {
            return Awareness.TryGetValue(targetKey, out view);
        }

        public CityContext GetCity(float x, float z)
        {
            return City;
        }

        public float EstimateRouteMeters(float fromX, float fromZ, float toX, float toZ)
        {
            RouteQueries++;
            return RouteMeters;
        }
    }

    public sealed class WantedHarness
    {
        public readonly WantedTuning Tuning;
        public readonly FakeWitnessSource Source;
        public readonly FakeWantedWorld World;
        public readonly WantedSystem System;

        public WantedHarness(WantedTuning tuning = null)
        {
            Tuning = tuning ?? WantedTuning.CreateDefault();
            Source = new FakeWitnessSource();
            World = new FakeWantedWorld();
            System = new WantedSystem(Tuning, Source, World);
        }

        public WitnessView Witness(
            long observerKey,
            long targetKey,
            CrimeKind crime,
            float timeSeconds,
            uint actId = 0u,
            long victimKey = 0L,
            bool police = false,
            int seed = 0,
            float x = 0f,
            float z = 0f,
            uint sequence = 0u)
        {
            return Source.Add(observerKey, targetKey, crime, timeSeconds, actId, victimKey, police, seed, x, z, sequence);
        }

        public List<WantedEvent> DrainEvents()
        {
            var buffer = new WantedEvent[512];
            int count = System.DrainEvents(buffer);
            var drained = new List<WantedEvent>(count);
            for (int i = 0; i < count; i++) drained.Add(buffer[i]);
            return drained;
        }

        public int CountEvents(WantedEventKind kind)
        {
            int count = 0;
            List<WantedEvent> events = DrainEvents();
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Kind == kind) count++;
            }
            return count;
        }

        public bool HasEvent(WantedEventKind kind)
        {
            List<WantedEvent> events = DrainEvents();
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Kind == kind) return true;
            }
            return false;
        }
    }
}
