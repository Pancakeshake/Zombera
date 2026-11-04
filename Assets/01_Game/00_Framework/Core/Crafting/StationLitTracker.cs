// C4 lit-station state (PLAN.md section 8): a station is lit while a craft job is ticked there and goes
// dark a fixed hold after the last tick. Pure: the gameplay adapter owns the PerceptionService calls and
// only acts on the transitions this tracker reports. Entries are reused; no per-tick allocation.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    /// <summary>One light transition the adapter must apply.</summary>
    public struct StationLitChange
    {
        public string StationId;
        public bool Lit;
    }

    public sealed class StationLitTracker
    {
        /// <summary>How long a station stays lit after the last tick. Fixed by design, not tuned per station.</summary>
        public const float DefaultHoldSeconds = 3f;

        // FNV-1a offset/prime: stable per station id and independent of Unity instance ids.
        private const uint FnvOffset = 2166136261u;
        private const uint FnvPrime = 16777619u;
        private const int LightHashMask = 0x3FFFFFFF;

        private struct Entry
        {
            public string TypeId;
            public float ExpiresAt;
            public bool Lit;
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly List<string> _expired = new List<string>(4);
        private float _nextExpiry = float.PositiveInfinity;

        public StationLitTracker(float holdSeconds = DefaultHoldSeconds)
        {
            HoldSeconds = holdSeconds < 0f ? 0f : holdSeconds;
        }

        public float HoldSeconds { get; }

        /// <summary>Tracked station ids, lit or not.</summary>
        public int Count
        {
            get { return _entries.Count; }
        }

        /// <summary>Earliest expiry of any lit entry; <see cref="float.PositiveInfinity"/> when nothing is lit.</summary>
        public float NextExpiryAt
        {
            get { return _nextExpiry; }
        }

        /// <summary>
        ///     Records a tick at a lit-capable station. Returns true only on the off -> on edge, which is the
        ///     one moment the adapter registers a light; repeat ticks only push the expiry out.
        /// </summary>
        public bool NoteWork(string stationId, string typeId, float nowSeconds)
        {
            if (string.IsNullOrEmpty(stationId) || !StationTypes.CanBeLit(typeId))
            {
                return false;
            }

            var expiresAt = nowSeconds + HoldSeconds;
            Entry entry;
            if (_entries.TryGetValue(stationId, out entry))
            {
                var typeChanged = !string.Equals(entry.TypeId, typeId, StringComparison.Ordinal);
                if (!entry.Lit || typeChanged)
                {
                    _entries[stationId] = new Entry { TypeId = typeId, ExpiresAt = expiresAt, Lit = true };
                    if (expiresAt < _nextExpiry)
                    {
                        _nextExpiry = expiresAt;
                    }

                    return true;
                }

                entry.ExpiresAt = expiresAt;
                _entries[stationId] = entry;
                RecomputeNextExpiry();
                return false;
            }

            _entries[stationId] = new Entry { TypeId = typeId, ExpiresAt = expiresAt, Lit = true };
            if (expiresAt < _nextExpiry)
            {
                _nextExpiry = expiresAt;
            }

            return true;
        }

        /// <summary>
        ///     Fills the caller's reused list with every entry that passed its hold and returns the count.
        ///     A returned entry is always an on -> off transition.
        /// </summary>
        public int Expire(float nowSeconds, List<StationLitChange> into)
        {
            if (into != null)
            {
                into.Clear();
            }

            _expired.Clear();
            _nextExpiry = float.PositiveInfinity;
            foreach (var pair in _entries)
            {
                var entry = pair.Value;
                if (!entry.Lit)
                {
                    continue;
                }

                if (entry.ExpiresAt <= nowSeconds)
                {
                    _expired.Add(pair.Key);
                    continue;
                }

                if (entry.ExpiresAt < _nextExpiry)
                {
                    _nextExpiry = entry.ExpiresAt;
                }
            }

            for (var i = 0; i < _expired.Count; i++)
            {
                var stationId = _expired[i];
                var entry = _entries[stationId];
                entry.Lit = false;
                _entries[stationId] = entry;
                if (into != null)
                {
                    into.Add(new StationLitChange { StationId = stationId, Lit = false });
                }
            }

            return _expired.Count;
        }

        /// <summary>Forgets a station; returns true when it was lit so the adapter turns its light off.</summary>
        public bool Unregister(string stationId)
        {
            Entry entry;
            if (string.IsNullOrEmpty(stationId) || !_entries.TryGetValue(stationId, out entry))
            {
                return false;
            }

            _entries.Remove(stationId);
            RecomputeNextExpiry();
            return entry.Lit;
        }

        public bool IsLit(string stationId)
        {
            Entry entry;
            return !string.IsNullOrEmpty(stationId) &&
                   _entries.TryGetValue(stationId, out entry) &&
                   entry.Lit;
        }

        public void Clear()
        {
            _entries.Clear();
            _expired.Clear();
            _nextExpiry = float.PositiveInfinity;
        }

        /// <summary>
        ///     Negative light id for a station, so it can never collide with Base Building's
        ///     <c>StructurePointLight</c> ids (which fall back to <c>GetInstanceID()</c>, always positive).
        /// </summary>
        public static int LightIdFor(string stationId)
        {
            if (string.IsNullOrEmpty(stationId))
            {
                return 0;
            }

            var hash = FnvOffset;
            for (var i = 0; i < stationId.Length; i++)
            {
                hash ^= stationId[i];
                hash *= FnvPrime;
            }

            return -(1 + (int)(hash & LightHashMask));
        }

        private void RecomputeNextExpiry()
        {
            _nextExpiry = float.PositiveInfinity;
            foreach (var entry in _entries.Values)
            {
                if (entry.Lit && entry.ExpiresAt < _nextExpiry)
                {
                    _nextExpiry = entry.ExpiresAt;
                }
            }
        }
    }
}
