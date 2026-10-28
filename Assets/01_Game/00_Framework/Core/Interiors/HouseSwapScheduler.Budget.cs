// Budget half of HouseSwapScheduler: can this chunk fit, and if not which lower-priority chunks must be
// evicted together. Eviction is all-or-nothing: victims are chosen lowest priority then oldest first, and
// nothing is evicted unless the complete set frees both the slot and the weight the candidate needs.

using System.Collections.Generic;

namespace Zombera.Interiors
{
    public sealed partial class HouseSwapScheduler
    {
        private bool TryAdmit(ChunkState candidate, List<HouseSwapAction> actions)
        {
            if (FitsWithoutEviction(candidate))
            {
                EmitPending(candidate, actions);
                return true;
            }

            if (!CollectEvictions(candidate, out var victimCount)) return false;

            for (var i = 0; i < victimCount; i++) Evict(_victims[i], actions);
            EmitPending(candidate, actions);
            return true;
        }

        /// <summary>
        /// True when the chunk fits as-is. A single chunk heavier than the whole weight cap is still admitted
        /// when nothing is occupied, so an oversized prefab can never deadlock the schedule.
        /// </summary>
        private bool FitsWithoutEviction(ChunkState candidate)
        {
            if (candidate.Weight > _maxWeight) return OccupiedCount == 0 && _maxChunks > 0;
            return OccupiedCount < _maxChunks && OccupiedWeight + candidate.Weight <= _maxWeight;
        }

        /// <summary>
        /// Fills <see cref="_victims"/> with every eligible interactive chunk, ordered lowest priority then
        /// oldest first, and reports how many of that prefix must go. False = not enough can be freed, so the
        /// candidate waits and no partial eviction is performed.
        /// </summary>
        private bool CollectEvictions(ChunkState candidate, out int victimCount)
        {
            victimCount = 0;
            _victims.Clear();
            if (candidate.Weight > _maxWeight) return false;

            for (var i = 0; i < _states.Count; i++)
            {
                var state = _states[i];
                if (!state.Interactive) continue;
                var priority = EffectivePriority(state);
                if (priority == HouseSwapPriority.Focus || priority == HouseSwapPriority.SquadInside) continue;
                if (priority >= candidate.Priority) continue;
                _victims.Add(state);
            }

            if (_victims.Count == 0) return false;

            SortVictims();
            return TrySizeEviction(candidate, out victimCount);
        }

        private bool TrySizeEviction(ChunkState candidate, out int victimCount)
        {
            victimCount = 0;
            var chunks = OccupiedCount;
            var weight = OccupiedWeight;
            for (var i = 0; i < _victims.Count; i++)
            {
                chunks--;
                weight -= _victims[i].Weight;
                if (chunks + 1 <= _maxChunks && weight + candidate.Weight <= _maxWeight)
                {
                    victimCount = i + 1;
                    return true;
                }
            }

            return false;
        }

        private void SortVictims()
        {
            for (var i = 1; i < _victims.Count; i++)
            {
                var item = _victims[i];
                var j = i - 1;
                while (j >= 0 && CompareVictims(_victims[j], item) > 0)
                {
                    _victims[j + 1] = _victims[j];
                    j--;
                }

                _victims[j + 1] = item;
            }
        }

        private static int CompareVictims(ChunkState a, ChunkState b)
        {
            var byPriority = ((byte)EffectivePriority(a)).CompareTo((byte)EffectivePriority(b));
            if (byPriority != 0) return byPriority;

            var byFirstRequested = a.FirstRequestedAt.CompareTo(b.FirstRequestedAt);
            return byFirstRequested != 0 ? byFirstRequested : a.Key.CompareTo(b.Key);
        }

        private void EmitPending(ChunkState state, List<HouseSwapAction> actions)
        {
            state.Pending = true;
            _pendingCount++;
            _pendingWeight += state.Weight;
            Emit(actions, HouseSwapActionKind.SwapIn, state);
        }

        private void Evict(ChunkState state, List<HouseSwapAction> actions)
        {
            Emit(actions, HouseSwapActionKind.SwapOut, state);
            MarkSwappedOut(state);
        }
    }
}
