using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal sealed class MutableStageSource : IOutbreakStageSource
    {
        public OutbreakStage Stage { get; set; }

        public OutbreakStage GetStage(WorldPoint p)
        {
            return Stage;
        }
    }

    internal sealed class FakeResidency : IHouseResidency
    {
        private readonly int[] _residents;
        private readonly int _wealthTier;

        public FakeResidency(int[] residents, bool allDeadOrTurned, int wealthTier)
        {
            _residents = residents ?? new int[0];
            AllDeadOrTurned = allDeadOrTurned;
            _wealthTier = wealthTier;
        }

        public bool AllDeadOrTurned { get; set; }

        public int CopyResidentsByStableKey(string stableKey, int[] buffer)
        {
            if (buffer == null)
            {
                return _residents.Length;
            }

            var count = _residents.Length < buffer.Length ? _residents.Length : buffer.Length;
            for (var i = 0; i < count; i++)
            {
                buffer[i] = _residents[i];
            }

            return _residents.Length;
        }

        public bool TryGetPersonAlive(int personId, out bool aliveHuman)
        {
            aliveHuman = !AllDeadOrTurned;
            return true;
        }

        public bool TryGetHouseWealth(string stableKey, out int tier0to3)
        {
            tier0to3 = _wealthTier;
            return true;
        }

        public bool AllResidentsDeadOrTurned(string stableKey)
        {
            var buffer = new int[_residents.Length == 0 ? 1 : _residents.Length];
            var total = CopyResidentsByStableKey(stableKey, buffer);
            if (total == 0)
            {
                return true;
            }

            var limit = total < buffer.Length ? total : buffer.Length;
            for (var i = 0; i < limit; i++)
            {
                if (TryGetPersonAlive(buffer[i], out var alive) && alive)
                {
                    return false;
                }
            }

            return true;
        }
    }

    internal sealed class CountingNoiseSink : ISearchNoiseSink
    {
        public int Count { get; private set; }
        public WorldPoint LastPosition { get; private set; }
        public float LastRadiusM { get; private set; }
        public object LastSource { get; private set; }

        public void Publish(WorldPoint p, float radiusM, object source)
        {
            Count++;
            LastPosition = p;
            LastRadiusM = radiusM;
            LastSource = source;
        }
    }

    internal sealed class CountingTheftReporter : ITheftReporter
    {
        public int Count { get; private set; }
        public long LastOwnerKey { get; private set; }
        public object LastActor { get; private set; }
        public WorldPoint LastPosition { get; private set; }

        public int ReportTheft(object actor, WorldPoint p, long ownerStolenKey)
        {
            Count++;
            LastActor = actor;
            LastPosition = p;
            LastOwnerKey = ownerStolenKey;
            return 1;
        }
    }
}
