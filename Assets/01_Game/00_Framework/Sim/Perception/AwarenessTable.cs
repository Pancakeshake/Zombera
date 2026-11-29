// Fixed-capacity, zero-allocation observer-target awareness meter with hysteresis and last-known memory.
using System;
using System.Collections.Generic;

namespace Zombera.Perception
{
    public sealed class AwarenessTable
    {
        private readonly AwarenessPair[] _pairs;
        private readonly PerceptionTuning _tuning;
        private int _count;

        // Pair lookups were a linear scan, so 500 observers cost O(pairs) per lookup (O6 perf).
        private readonly Dictionary<long, int> _indexByPair;
        private readonly Dictionary<int, int> _headOfObserver;
        private readonly int[] _nextOfObserver;
        private readonly int[] _prevOfObserver;

        public AwarenessTable(int capacity, PerceptionTuning tuning)
        {
            int safeCapacity = capacity < 0 ? 0 : capacity;
            _pairs = new AwarenessPair[safeCapacity];
            _indexByPair = new Dictionary<long, int>(safeCapacity);
            _headOfObserver = new Dictionary<int, int>(safeCapacity);
            _nextOfObserver = new int[safeCapacity];
            _prevOfObserver = new int[safeCapacity];
            _tuning = tuning;
        }

        public int Count => _count;

        public int Capacity => _pairs.Length;

        public ref AwarenessPair At(int index)
        {
            return ref _pairs[index];
        }

        /// <summary>Index of the pair, or -1 when absent.</summary>
        public int Find(int observerId, int targetId)
        {
            return _indexByPair.TryGetValue(PairKey(observerId, targetId), out int index) ? index : -1;
        }

        /// <summary>First pair index of an observer, or -1. Walk on with <see cref="NextOfObserver" />.</summary>
        public int FirstOfObserver(int observerId)
        {
            return _headOfObserver.TryGetValue(observerId, out int head) ? head : -1;
        }

        /// <summary>Next pair index of the same observer after <paramref name="index" />, or -1.</summary>
        public int NextOfObserver(int index)
        {
            return index >= 0 && index < _count ? _nextOfObserver[index] : -1;
        }

        /// <summary>Index of the pair, adding it when absent; -1 when the table is full.</summary>
        public int GetOrAdd(int observerId, int targetId)
        {
            int index = Find(observerId, targetId);
            if (index >= 0) return index;
            if (_count >= _pairs.Length) return -1;

            index = _count;
            _pairs[index] = new AwarenessPair
            {
                ObserverId = observerId,
                TargetId = targetId,
                State = AwarenessState.Unaware
            };
            _indexByPair[PairKey(observerId, targetId)] = index;
            LinkObserver(index);
            _count++;
            return index;
        }

        /// <summary>Feed one sight evaluation; visibility 0 means the target was unseen this tick.</summary>
        public void ApplySight(int observerId, int targetId, float visibility, PVec2 targetPos, float dt)
        {
            int index = GetOrAdd(observerId, targetId);
            if (index < 0) return;

            ref AwarenessPair pair = ref _pairs[index];
            float step = dt < 0f ? 0f : dt;
            float seen = PerceptionMath.Clamp01(visibility);
            if (seen >= _tuning.MinEffectiveVisibility)
            {
                pair.Value = MathF.Min(1f, pair.Value + _tuning.RiseRatePerSecond * seen * step);
                pair.LastKnown = targetPos;
                pair.HasLastKnown = true;
                pair.UnseenSeconds = 0f;
                pair.LastVisibility = seen;
                pair.State = ResolveState(pair.State, pair.Value, _tuning);
                return;
            }

            ApplyUnseen(ref pair, step);
        }

        /// <summary>Add an audible impulse; noise alone is capped below the Alerted threshold.</summary>
        public void ApplyNoise(int observerId, int targetId, float received01, float hearingMultiplier, PVec2 noisePos)
        {
            float received = PerceptionMath.Clamp01(received01);
            if (received <= 0f) return;

            int index = GetOrAdd(observerId, targetId);
            if (index < 0) return;

            ref AwarenessPair pair = ref _pairs[index];
            float hearing = hearingMultiplier < 0f ? 0f : hearingMultiplier;
            float raised = pair.Value + _tuning.NoiseImpulseGain * received * hearing;
            float cap = MathF.Max(pair.Value, _tuning.NoiseOnlyCap);
            pair.Value = MathF.Min(PerceptionMath.Clamp01(raised), cap);
            pair.LastKnown = noisePos;
            pair.HasLastKnown = true;
            pair.State = ResolveState(pair.State, pair.Value, _tuning);
        }

        /// <summary>Force a minimum awareness (alarm shouts, found bodies); the meter never decreases here.</summary>
        public void RaiseTo(int observerId, int targetId, float minValue, PVec2 pos)
        {
            int index = GetOrAdd(observerId, targetId);
            if (index < 0) return;

            ref AwarenessPair pair = ref _pairs[index];
            float raised = PerceptionMath.Clamp01(minValue);
            if (raised > pair.Value) pair.Value = raised;
            pair.LastKnown = pos;
            pair.HasLastKnown = true;
            pair.UnseenSeconds = 0f;
            pair.State = ResolveState(pair.State, pair.Value, _tuning);
        }

        public float MaxValueForTarget(int targetId)
        {
            float max = 0f;
            for (int i = 0; i < _count; i++)
            {
                if (_pairs[i].TargetId == targetId && _pairs[i].Value > max) max = _pairs[i].Value;
            }
            return max;
        }

        public AwarenessState WorstStateForTarget(int targetId)
        {
            AwarenessState worst = AwarenessState.Unaware;
            for (int i = 0; i < _count; i++)
            {
                if (_pairs[i].TargetId == targetId && _pairs[i].State > worst) worst = _pairs[i].State;
            }
            return worst;
        }

        public AwarenessState StateOf(int observerId, int targetId)
        {
            int index = Find(observerId, targetId);
            return index < 0 ? AwarenessState.Unaware : _pairs[index].State;
        }

        public bool TryGetLastKnown(int observerId, int targetId, out PVec2 pos)
        {
            int index = Find(observerId, targetId);
            if (index >= 0 && _pairs[index].HasLastKnown)
            {
                pos = _pairs[index].LastKnown;
                return true;
            }
            pos = new PVec2(0f, 0f);
            return false;
        }

        /// <summary>Swap-remove every pair for an observer (pooled zombie reuse calls this on spawn).</summary>
        public void RemoveObserver(int observerId)
        {
            RemoveWhere(observerId, true);
        }

        public void RemoveTarget(int targetId)
        {
            RemoveWhere(targetId, false);
        }

        public void Clear()
        {
            Array.Clear(_pairs, 0, _count);
            _count = 0;
            _indexByPair.Clear();
            _headOfObserver.Clear();
        }

        private void ApplyUnseen(ref AwarenessPair pair, float dt)
        {
            pair.UnseenSeconds += dt;
            pair.LastVisibility = 0f;

            if (pair.State == AwarenessState.Alerted)
            {
                if (pair.UnseenSeconds < _tuning.AlertedHoldSeconds) return;
                pair.State = AwarenessState.Searching;
            }

            if (pair.UnseenSeconds > _tuning.DecayGraceSeconds)
            {
                pair.Value = MathF.Max(0f, pair.Value - _tuning.DecayPerSecond * dt);
            }
            pair.State = ResolveState(pair.State, pair.Value, _tuning);
        }

        private static AwarenessState ResolveState(AwarenessState current, float value, PerceptionTuning t)
        {
            if (value >= 1f) return AwarenessState.Alerted;
            if (current == AwarenessState.Alerted) return AwarenessState.Alerted;

            AwarenessState target = AwarenessState.Unaware;
            if (value >= t.SearchingThreshold) target = AwarenessState.Searching;
            else if (value >= t.SuspiciousThreshold) target = AwarenessState.Suspicious;

            if (target >= current) return target;

            if (current == AwarenessState.Searching)
            {
                if (value >= t.SearchingThreshold - t.DowngradeHysteresis) return AwarenessState.Searching;
                return AwarenessState.Suspicious;
            }
            if (current == AwarenessState.Suspicious)
            {
                if (value >= t.SuspiciousThreshold - t.DowngradeHysteresis) return AwarenessState.Suspicious;
                return AwarenessState.Unaware;
            }
            return target;
        }

        private void RemoveWhere(int id, bool byObserver)
        {
            for (int i = 0; i < _count;)
            {
                int candidate = byObserver ? _pairs[i].ObserverId : _pairs[i].TargetId;
                if (candidate != id)
                {
                    i++;
                    continue;
                }
                RemoveAt(i);
            }
        }

        private static long PairKey(int observerId, int targetId)
        {
            return ((long)observerId << 32) | (uint)targetId;
        }

        /// <summary>Swap-remove: the last pair moves into <paramref name="index" /> and keeps its key and chain.</summary>
        private void RemoveAt(int index)
        {
            UnlinkObserver(index);
            _indexByPair.Remove(PairKey(_pairs[index].ObserverId, _pairs[index].TargetId));
            _count--;
            if (index != _count) MoveSlot(_count, index);
            _pairs[_count] = default;
        }

        private void MoveSlot(int from, int to)
        {
            _pairs[to] = _pairs[from];
            _indexByPair[PairKey(_pairs[to].ObserverId, _pairs[to].TargetId)] = to;
            int prev = _prevOfObserver[from];
            int next = _nextOfObserver[from];
            _prevOfObserver[to] = prev;
            _nextOfObserver[to] = next;
            if (prev >= 0) _nextOfObserver[prev] = to;
            else _headOfObserver[_pairs[to].ObserverId] = to;
            if (next >= 0) _prevOfObserver[next] = to;
        }

        private void LinkObserver(int index)
        {
            int observerId = _pairs[index].ObserverId;
            int head = FirstOfObserver(observerId);
            _prevOfObserver[index] = -1;
            _nextOfObserver[index] = head;
            if (head >= 0) _prevOfObserver[head] = index;
            _headOfObserver[observerId] = index;
        }

        private void UnlinkObserver(int index)
        {
            int prev = _prevOfObserver[index];
            int next = _nextOfObserver[index];
            if (prev >= 0) _nextOfObserver[prev] = next;
            else if (next >= 0) _headOfObserver[_pairs[index].ObserverId] = next;
            else _headOfObserver.Remove(_pairs[index].ObserverId);
            if (next >= 0) _prevOfObserver[next] = prev;
        }
    }
}
