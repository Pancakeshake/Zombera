// Pure tick-driven queue of pending turns. One list, no per-turn heap objects, no allocations while
// collecting, so the runtime can call CollectDue every tick.

using System.Collections.Generic;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Holds turns until their due time, refuses duplicates and remembers what already turned this
    ///     session. Not thread-safe; a single simulation owner drives it.
    /// </summary>
    public sealed class TurnScheduler
    {
        private const int DefaultCapacity = 256;

        // Turned ids are kept with headroom so collecting does not resize this set during a session.
        private const int TurnedCapacityFactor = 8;
        private const int MinimumTurnedCapacity = 64;

        private readonly List<PendingTurn> _pending;
        private readonly HashSet<string> _pendingIds;
        private readonly HashSet<string> _turnedIds;

        public TurnScheduler()
            : this(DefaultCapacity)
        {
        }

        public TurnScheduler(int capacity)
        {
            if (capacity < 0) capacity = 0;

            _pending = new List<PendingTurn>(capacity);
            _pendingIds = new HashSet<string>(capacity);
            _turnedIds = new HashSet<string>(capacity * TurnedCapacityFactor < MinimumTurnedCapacity
                ? MinimumTurnedCapacity
                : capacity * TurnedCapacityFactor);
        }

        /// <summary>Number of turns still waiting.</summary>
        public int Count => _pending.Count;

        /// <summary>
        ///     Queues a turn unless its unit is already pending or already turned this session.
        /// </summary>
        public bool Schedule(in PendingTurn turn)
        {
            if (string.IsNullOrEmpty(turn.UnitId)) return false;
            if (_turnedIds.Contains(turn.UnitId)) return false;
            if (!_pendingIds.Add(turn.UnitId)) return false;

            _pending.Add(turn);
            return true;
        }

        /// <summary>Removes a pending turn by id. Returns false when it was not pending.</summary>
        public bool Cancel(string unitId)
        {
            if (string.IsNullOrEmpty(unitId)) return false;
            if (!_pendingIds.Remove(unitId)) return false;

            for (var i = _pending.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(_pending[i].UnitId, unitId)) continue;

                _pending[i] = _pending[_pending.Count - 1];
                _pending.RemoveAt(_pending.Count - 1);
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Removes every turn due at or before <paramref name="now" />, appends them to
        ///     <paramref name="output" /> in DueTime order and marks them turned. Allocation-free when
        ///     <paramref name="output" /> already has capacity.
        /// </summary>
        public int CollectDue(double now, List<PendingTurn> output)
        {
            var start = output.Count;
            var collected = 0;

            for (var i = _pending.Count - 1; i >= 0; i--)
            {
                var turn = _pending[i];
                if (turn.DueTime > now) continue;

                // Swap-remove keeps this loop O(pending) without shifting the tail.
                _pending[i] = _pending[_pending.Count - 1];
                _pending.RemoveAt(_pending.Count - 1);
                _pendingIds.Remove(turn.UnitId);

                InsertByDueTime(output, start, turn);
                _turnedIds.Add(turn.UnitId);
                collected++;
            }

            return collected;
        }

        /// <summary>Appends saved pending turns with their remaining time measured from <paramref name="now" />.</summary>
        public void Snapshot(double now, List<PendingTurnSave> output)
        {
            for (var i = 0; i < _pending.Count; i++)
            {
                var turn = _pending[i];
                output.Add(new PendingTurnSave
                {
                    unitId = turn.UnitId,
                    remainingSeconds = (float)(turn.DueTime - now),
                    position = turn.Position,
                    yaw = turn.Yaw,
                    bodyHint = turn.BodyHint,
                    PersonId = turn.PersonId
                });
            }
        }

        /// <summary>
        ///     Replaces the pending queue from a snapshot. Negative remaining time is clamped to 0, so a
        ///     turn whose timer already elapsed fires on the next collect.
        /// </summary>
        public void Restore(double now, IReadOnlyList<PendingTurnSave> saved)
        {
            _pending.Clear();
            _pendingIds.Clear();
            if (saved == null) return;

            for (var i = 0; i < saved.Count; i++)
            {
                var save = saved[i];
                if (save == null || string.IsNullOrEmpty(save.unitId)) continue;
                if (!RestoreAllowed(save.unitId)) continue;

                var remaining = save.remainingSeconds > 0f ? save.remainingSeconds : 0f;
                _pending.Add(new PendingTurn(save.unitId, now + remaining, save.position, save.yaw, save.bodyHint,
                    save.PersonId));
            }
        }

        // Restoring must not resurrect a unit that already turned, nor accept the same id twice.
        private bool RestoreAllowed(string unitId)
        {
            if (_turnedIds.Contains(unitId)) return false;
            return _pendingIds.Add(unitId);
        }

        // Keeps the newly appended block ordered without sorting (List.Sort allocates a comparer).
        private static void InsertByDueTime(List<PendingTurn> output, int start, in PendingTurn turn)
        {
            var index = output.Count;
            while (index > start && output[index - 1].DueTime > turn.DueTime)
            {
                index--;
            }

            output.Insert(index, turn);
        }
    }
}
