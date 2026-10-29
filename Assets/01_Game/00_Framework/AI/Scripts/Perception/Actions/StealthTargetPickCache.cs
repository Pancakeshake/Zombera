// StealthTargetPickCache — the one-per-frame memo of a stealth target pick, so the HUD prompt and the key press
// in the same frame can never disagree about which target "the target" is. Keyed by (attacker instance id,
// frame, kind); a fixed array of entries and a linear scan, so there is no allocation after construction.
// A cached default payload means "this frame's pick found no candidate" — that miss is cached too.
using System;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Fixed-capacity, allocation-free per-frame memo of a picked target.</summary>
    public sealed class StealthTargetPickCache<T>
    {
        /// <summary>How many (attacker, kind) pairs one frame can remember. One unit and two verbs is the norm.</summary>
        public const int DefaultCapacity = 16;

        private readonly Entry[] _entries;
        private int _next;

        public StealthTargetPickCache()
            : this(DefaultCapacity)
        {
        }

        public StealthTargetPickCache(int capacity)
        {
            _entries = new Entry[capacity < 1 ? 1 : capacity];
        }

        /// <summary>
        ///     True when this exact (attacker, frame, kind) pick was already stored this frame, including a
        ///     stored <c>default</c> that means "no candidate". A pick from an older frame reports false.
        /// </summary>
        public bool TryGet(int attackerId, int frame, int kind, out T value)
        {
            value = default;
            var entries = _entries;
            for (var i = 0; i < entries.Length; i++)
            {
                ref var entry = ref entries[i];
                if (!entry.Used || entry.AttackerId != attackerId || entry.Kind != kind) continue;
                if (entry.Frame != frame) return false;

                value = entry.Value;
                return true;
            }

            return false;
        }

        /// <summary>Stores the pick for this frame, replacing the same key's previous frame in place.</summary>
        public void Store(int attackerId, int frame, int kind, T value)
        {
            var entries = _entries;
            for (var i = 0; i < entries.Length; i++)
            {
                ref var entry = ref entries[i];
                if (!entry.Used || entry.AttackerId != attackerId || entry.Kind != kind) continue;

                entry.Frame = frame;
                entry.Value = value;
                return;
            }

            WriteSlot(FindFreeSlot(), attackerId, frame, kind, value);
        }

        /// <summary>Forgets every pick (world exit, domain reload).</summary>
        public void Clear()
        {
            Array.Clear(_entries, 0, _entries.Length);
            _next = 0;
        }

        private int FindFreeSlot()
        {
            for (var i = 0; i < _entries.Length; i++)
            {
                if (!_entries[i].Used) return i;
            }

            var slot = _next % _entries.Length;
            _next = (slot + 1) % _entries.Length;
            return slot;
        }

        private void WriteSlot(int index, int attackerId, int frame, int kind, T value)
        {
            ref var entry = ref _entries[index];
            entry.Used = true;
            entry.AttackerId = attackerId;
            entry.Frame = frame;
            entry.Kind = kind;
            entry.Value = value;
        }

        private struct Entry
        {
            public int AttackerId;
            public int Kind;
            public int Frame;
            public T Value;
            public bool Used;
        }
    }
}
