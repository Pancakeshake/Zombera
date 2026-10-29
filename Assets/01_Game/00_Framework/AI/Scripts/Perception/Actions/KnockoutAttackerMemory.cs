// KnockoutAttackerMemory — the tiny bounded victim -> attacker map behind the knockout wake rule: when a
// knocked-out human comes round, it knows who put it out and searches for that attacker. Keyed by victim
// instance id, an entry expires after the knockout lifetime (300 s of game time), and the store never
// grows past its capacity. A fixed array plus a linear scan: no allocation after construction and no
// Dictionary ordering dependence.
using System;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Fixed-capacity, allocation-free memory of the last successful Knockout attacker per victim.</summary>
    public sealed class KnockoutAttackerMemory<T> where T : class
    {
        /// <summary>Live knockouts remembered at once; only a handful of NPCs can be out in practice.</summary>
        public const int DefaultCapacity = 64;

        /// <summary>Longer than Melee's 180 s maximum knockout, so a wake can always resolve its attacker.</summary>
        public const float DefaultLifetimeSeconds = 300f;

        private readonly Entry[] _entries;
        private readonly float _lifetimeSeconds;
        private int _next;

        public KnockoutAttackerMemory()
            : this(DefaultCapacity, DefaultLifetimeSeconds)
        {
        }

        public KnockoutAttackerMemory(int capacity, float lifetimeSeconds)
        {
            _entries = new Entry[capacity < 1 ? 1 : capacity];
            _lifetimeSeconds = lifetimeSeconds > 0f ? lifetimeSeconds : DefaultLifetimeSeconds;
        }

        /// <summary>Writes the latest attacker for a victim, replacing that victim's previous entry in place.</summary>
        public void Record(int victimId, int attackerId, T attacker, float now)
        {
            var entries = _entries;
            for (var i = 0; i < entries.Length; i++)
            {
                ref var entry = ref entries[i];
                if (!entry.Used || entry.VictimId != victimId) continue;

                entry.AttackerId = attackerId;
                entry.Attacker = attacker;
                entry.RecordedAt = now;
                return;
            }

            WriteSlot(FindFreeSlot(), victimId, attackerId, attacker, now);
        }

        /// <summary>
        ///     The remembered attacker, or false when the victim was never recorded or the entry is at or past
        ///     its lifetime. An expired entry is dropped while it is being rejected.
        /// </summary>
        public bool TryGet(int victimId, float now, out int attackerId, out T attacker)
        {
            attackerId = 0;
            attacker = null;
            var entries = _entries;

            for (var i = 0; i < entries.Length; i++)
            {
                ref var entry = ref entries[i];
                if (!entry.Used || entry.VictimId != victimId) continue;

                if (now - entry.RecordedAt >= _lifetimeSeconds)
                {
                    entry = default;
                    return false;
                }

                attackerId = entry.AttackerId;
                attacker = entry.Attacker;
                return true;
            }

            return false;
        }

        /// <summary>Forgets every entry (world exit, domain reload).</summary>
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

        private void WriteSlot(int index, int victimId, int attackerId, T attacker, float now)
        {
            ref var entry = ref _entries[index];
            entry.Used = true;
            entry.VictimId = victimId;
            entry.AttackerId = attackerId;
            entry.Attacker = attacker;
            entry.RecordedAt = now;
        }

        private struct Entry
        {
            public int VictimId;
            public int AttackerId;
            public T Attacker;
            public float RecordedAt;
            public bool Used;
        }
    }
}
