// Fixed-capacity witness ring: zero allocation after construction, oldest record overwritten when full.
using System;

namespace Zombera.Perception
{
    public sealed class WitnessLedger
    {
        private readonly WitnessRecord[] _records;
        private int _next;
        private int _count;
        private uint _sequence;

        public WitnessLedger(int capacity)
        {
            int safeCapacity = capacity < 1 ? 1 : capacity;
            _records = new WitnessRecord[safeCapacity];
        }

        public int Count => _count;

        public int Capacity => _records.Length;

        /// <summary>
        ///     Sequence of the oldest record still held, or 0 when the ledger is empty. A consumer that keeps its
        ///     own cursor can detect that it fell behind the ring (cursor &lt; OldestSequence − 1) instead of
        ///     silently missing records. Read-only: it never advances <see cref="Add" />'s sequence.
        /// </summary>
        public uint OldestSequence => _count == 0 ? 0u : _records[LogicalIndex(0)].Sequence;

        /// <summary>Appends a record, assigns its monotonic sequence and returns that sequence.</summary>
        public uint Add(in WitnessRecord record)
        {
            _sequence++;
            WitnessRecord stored = record;
            stored.Sequence = _sequence;
            _records[_next] = stored;
            _next = (_next + 1) % _records.Length;
            if (_count < _records.Length) _count++;
            return _sequence;
        }

        /// <summary>True when this observer has a record of this target at or after <paramref name="sinceTime"/>.</summary>
        public bool HasWitnessed(long observerKey, long targetKey, float sinceTime)
        {
            for (int i = 0; i < _count; i++)
            {
                ref WitnessRecord record = ref _records[LogicalIndex(i)];
                if (record.ObserverKey != observerKey || record.TargetKey != targetKey) continue;
                if (record.TimeSeconds >= sinceTime) return true;
            }
            return false;
        }

        /// <summary>Most recent record for the pair (highest sequence), if any.</summary>
        public bool TryGetLatest(long observerKey, long targetKey, out WitnessRecord latest)
        {
            latest = default;
            bool found = false;
            for (int i = 0; i < _count; i++)
            {
                ref WitnessRecord record = ref _records[LogicalIndex(i)];
                if (record.ObserverKey != observerKey || record.TargetKey != targetKey) continue;
                latest = record;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// Copies records newer than <paramref name="afterSequence"/> in ascending sequence order into
        /// <paramref name="dest"/>; returns how many were written (never allocates).
        /// </summary>
        public int CopySince(uint afterSequence, WitnessRecord[] dest)
        {
            if (dest == null) return 0;
            int written = 0;
            for (int i = 0; i < _count && written < dest.Length; i++)
            {
                ref WitnessRecord record = ref _records[LogicalIndex(i)];
                if (record.Sequence <= afterSequence) continue;
                dest[written] = record;
                written++;
            }
            return written;
        }

        public void Clear()
        {
            Array.Clear(_records, 0, _records.Length);
            _next = 0;
            _count = 0;
        }

        private int LogicalIndex(int offset) => (_next - _count + offset + _records.Length) % _records.Length;
    }
}
