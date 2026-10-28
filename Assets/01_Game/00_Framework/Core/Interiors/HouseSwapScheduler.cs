// Owns the per-storey chunk swap budget: per-tick requests keyed by (houseId, storey), priority dedupe,
// the chunk and weight caps, multi-victim eviction, swap-in pacing, the linger grace period and the damage
// lease. Pure state; the host confirms swaps through NotifySwappedIn / NotifySwappedOut. The tick path is
// allocation-free once every chunk key has been seen (dictionary/list capacity warmed).

using System.Collections.Generic;

namespace Zombera.Interiors
{
    /// <summary>Storey values shared by every chunk-keyed API. Real storeys are 0..storeyCount-1.</summary>
    public static class HouseChunk
    {
        /// <summary>The roof chunk: not a storey, so it never enters the focus window.</summary>
        public const int Roof = -1;
    }

    public enum HouseSwapPriority : byte
    {
        None = 0,
        Damaged = 1,
        SquadNear = 2,
        SquadInside = 3,
        Focus = 4,
    }

    public struct HouseSwapRequest
    {
        public int houseId;
        public int storey;
        public HouseSwapPriority priority;
        public string archetypeKey;
        public int weight;
    }

    public enum HouseSwapActionKind : byte
    {
        SwapIn,
        SwapOut,
    }

    public struct HouseSwapAction
    {
        public HouseSwapActionKind kind;
        public int houseId;
        public int storey;
        public string archetypeKey;
    }

    public sealed partial class HouseSwapScheduler
    {
        private sealed class ChunkState
        {
            public long Key;
            public int HouseId;
            public int Storey;
            public string ArchetypeKey = string.Empty;
            public int Weight;
            public HouseSwapPriority Priority;
            public HouseSwapPriority HeldPriority;
            public float FirstRequestedAt;
            public float LastRequestedAt = float.NegativeInfinity;
            public float LastDamageAt = float.NegativeInfinity;
            public bool RequestedThisTick;
            public bool Wanted;
            public bool Interactive;
            public bool Pending;
        }

        private readonly int _maxChunks;
        private readonly int _maxWeight;
        private readonly float _swapOutDelaySeconds;
        private readonly int _maxSwapInsPerTick;
        private readonly float _damageLeaseSeconds;

        private readonly Dictionary<long, ChunkState> _byKey = new();
        private readonly List<ChunkState> _states = new(16);
        private readonly List<ChunkState> _candidates = new(16);
        private readonly List<ChunkState> _victims = new(8);
        private int _interactiveCount;
        private int _interactiveWeight;
        private int _pendingCount;
        private int _pendingWeight;

        public HouseSwapScheduler(
            int maxChunks = 8,
            int maxWeight = 4000,
            float swapOutDelaySeconds = 20f,
            int maxSwapInsPerTick = 1,
            float damageLeaseSeconds = 30f)
        {
            _maxChunks = maxChunks < 0 ? 0 : maxChunks;
            _maxWeight = maxWeight < 0 ? 0 : maxWeight;
            _swapOutDelaySeconds = swapOutDelaySeconds < 0f ? 0f : swapOutDelaySeconds;
            _maxSwapInsPerTick = maxSwapInsPerTick < 0 ? 0 : maxSwapInsPerTick;
            _damageLeaseSeconds = damageLeaseSeconds < 0f ? 0f : damageLeaseSeconds;
        }

        public int MaxChunks => _maxChunks;

        public int MaxWeight => _maxWeight;

        /// <summary>Confirmed interactive chunks (pending swap-ins are not counted here).</summary>
        public int InteractiveCount => _interactiveCount;

        public int InteractiveWeight => _interactiveWeight;

        public int PendingCount => _pendingCount;

        /// <summary>Interactive + pending chunks; both caps are applied against this.</summary>
        public int OccupiedCount => _interactiveCount + _pendingCount;

        public int OccupiedWeight => _interactiveWeight + _pendingWeight;

        public bool IsInteractive(int houseId, int storey) =>
            _byKey.TryGetValue(Key(houseId, storey), out var state) && state.Interactive;

        /// <summary>Applies this tick's requests and fills the actions the host must perform. Returns the action count.</summary>
        public int Tick(float now, IReadOnlyList<HouseSwapRequest> requests, List<HouseSwapAction> actions)
        {
            if (actions == null) return 0;

            actions.Clear();
            _candidates.Clear();
            ResetTickFlags();
            ApplyRequests(now, requests);
            UpdateWanted(now);
            EmitDueSwapOuts(actions);
            EmitSwapIns(actions);
            return actions.Count;
        }

        /// <summary>Host confirms a SwapIn: the chunk now occupies its slot and weight.</summary>
        public void NotifySwappedIn(int houseId, int storey)
        {
            if (!_byKey.TryGetValue(Key(houseId, storey), out var state)) return;
            ClearPending(state);
            if (state.Interactive) return;
            state.Interactive = true;
            _interactiveCount++;
            _interactiveWeight += state.Weight;
        }

        /// <summary>Host confirms a SwapOut: the chunk no longer occupies a slot or weight.</summary>
        public void NotifySwappedOut(int houseId, int storey)
        {
            if (!_byKey.TryGetValue(Key(houseId, storey), out var state)) return;
            MarkSwappedOut(state);
        }

        /// <summary>The house was unloaded; forget every chunk timer and slot it held.</summary>
        public void Forget(int houseId)
        {
            for (var i = _states.Count - 1; i >= 0; i--)
            {
                var state = _states[i];
                if (state.HouseId != houseId) continue;
                MarkSwappedOut(state);
                _byKey.Remove(state.Key);
                _states.RemoveAt(i);
            }
        }

        /// <summary>Key layout fixed by the design: house high bits, storey low 8 bits (roof = -1 = 0xFF).</summary>
        private static long Key(int houseId, int storey) => ((long)houseId << 8) | (uint)(storey & 0xFF);

        private static int NormalizeWeight(int weight) => weight < 0 ? 0 : weight;

        private void ResetTickFlags()
        {
            for (var i = 0; i < _states.Count; i++)
            {
                var state = _states[i];
                state.Priority = HouseSwapPriority.None;
                state.RequestedThisTick = false;
            }
        }

        private void ApplyRequests(float now, IReadOnlyList<HouseSwapRequest> requests)
        {
            if (requests == null) return;

            for (var i = 0; i < requests.Count; i++)
                ApplyRequest(now, requests[i]);
        }

        private void ApplyRequest(float now, in HouseSwapRequest request)
        {
            var priority = request.priority;
            if (priority == HouseSwapPriority.None) return;

            var state = GetOrCreate(Key(request.houseId, request.storey), request.houseId, request.storey);
            var stillWanted = state.Wanted && now < WantedUntil(state);
            if (!stillWanted) state.FirstRequestedAt = now;
            state.RequestedThisTick = true;
            state.LastRequestedAt = now;
            if (priority == HouseSwapPriority.Damaged) state.LastDamageAt = now;

            var highest = priority > state.Priority;
            if (highest)
            {
                state.Priority = priority;
                state.Weight = NormalizeWeight(request.weight);
            }

            if ((highest || string.IsNullOrEmpty(state.ArchetypeKey)) &&
                !string.IsNullOrEmpty(request.archetypeKey))
            {
                state.ArchetypeKey = request.archetypeKey;
            }

            state.HeldPriority = state.Priority;
        }

        /// <summary>
        /// Priority of the last tick that requested the chunk. A chunk lingering unrequested keeps it, so a
        /// Focus/SquadInside chunk can never become an eviction victim just because it skipped one tick.
        /// </summary>
        private static HouseSwapPriority EffectivePriority(ChunkState state) =>
            state.RequestedThisTick ? state.Priority : state.HeldPriority;

        private void UpdateWanted(float now)
        {
            for (var i = 0; i < _states.Count; i++)
            {
                var state = _states[i];
                state.Wanted = state.RequestedThisTick || now < WantedUntil(state);
            }
        }

        private float WantedUntil(ChunkState state)
        {
            var requestUntil = state.LastRequestedAt + _swapOutDelaySeconds;
            var damageUntil = state.LastDamageAt + _damageLeaseSeconds;
            return requestUntil > damageUntil ? requestUntil : damageUntil;
        }

        private void EmitDueSwapOuts(List<HouseSwapAction> actions)
        {
            for (var i = 0; i < _states.Count; i++)
            {
                var state = _states[i];
                if (!state.Interactive || state.Wanted) continue;

                Emit(actions, HouseSwapActionKind.SwapOut, state);
                MarkSwappedOut(state);
            }
        }

        private void EmitSwapIns(List<HouseSwapAction> actions)
        {
            if (_maxChunks <= 0 || _maxSwapInsPerTick <= 0) return;

            BuildCandidates();
            SortCandidates();

            var emitted = 0;
            for (var i = 0; i < _candidates.Count && emitted < _maxSwapInsPerTick; i++)
            {
                var candidate = _candidates[i];
                if (candidate.Pending || candidate.Interactive) continue;
                if (!TryAdmit(candidate, actions)) continue;
                emitted++;
            }
        }

        private void BuildCandidates()
        {
            for (var i = 0; i < _states.Count; i++)
            {
                var state = _states[i];
                if (!state.RequestedThisTick || state.Interactive || state.Pending) continue;
                _candidates.Add(state);
            }
        }

        private void SortCandidates()
        {
            for (var i = 1; i < _candidates.Count; i++)
            {
                var item = _candidates[i];
                var j = i - 1;
                while (j >= 0 && CompareCandidates(_candidates[j], item) > 0)
                {
                    _candidates[j + 1] = _candidates[j];
                    j--;
                }

                _candidates[j + 1] = item;
            }
        }

        private static int CompareCandidates(ChunkState a, ChunkState b)
        {
            var byPriority = ((byte)b.Priority).CompareTo((byte)a.Priority);
            if (byPriority != 0) return byPriority;

            var byFirstRequested = a.FirstRequestedAt.CompareTo(b.FirstRequestedAt);
            return byFirstRequested != 0 ? byFirstRequested : a.Key.CompareTo(b.Key);
        }

        private ChunkState GetOrCreate(long key, int houseId, int storey)
        {
            if (_byKey.TryGetValue(key, out var state)) return state;

            state = new ChunkState { Key = key, HouseId = houseId, Storey = storey };
            _byKey.Add(key, state);
            _states.Add(state);
            return state;
        }

        private void ClearPending(ChunkState state)
        {
            if (!state.Pending) return;
            state.Pending = false;
            _pendingCount--;
            _pendingWeight -= state.Weight;
        }

        private void MarkSwappedOut(ChunkState state)
        {
            ClearPending(state);
            if (!state.Interactive) return;
            state.Interactive = false;
            _interactiveCount--;
            _interactiveWeight -= state.Weight;
        }

        private static void Emit(List<HouseSwapAction> actions, HouseSwapActionKind kind, ChunkState state)
        {
            actions.Add(new HouseSwapAction
            {
                kind = kind,
                houseId = state.HouseId,
                storey = state.Storey,
                archetypeKey = state.ArchetypeKey,
            });
        }
    }
}
