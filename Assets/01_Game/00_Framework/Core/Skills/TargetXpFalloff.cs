// Per-attacker 8-target diminishing XP ring (PLAN.md §3 anti-farm): fixed-size, allocation-free per call.
using System;

namespace Zombera.Characters
{
    /// <summary>
    /// PLAN.md §3 anti-farm ring: per attacker, eight struct entries (<c>targetId</c>,
    /// <c>lastAtSeconds</c>, <c>count</c>). The first five hits on one target pay
    /// 100/60/30/10/0% and later hits pay 0; an entry resets after 60 s idle, and a ninth
    /// distinct target evicts the least-recently-used entry. Time is caller-supplied, so there
    /// is no clock inside and tests are deterministic.
    /// </summary>
    public sealed class TargetXpFalloff
    {
        public const int Capacity = 8;
        public const float IdleResetSeconds = 60f;

        private static readonly float[] AwardMultipliers = { 1f, 0.6f, 0.3f, 0.1f, 0f };

        private readonly Entry[] _entries = new Entry[Capacity];

        private struct Entry
        {
            public int TargetId;
            public float LastAtSeconds;
            public int Count;
        }

        /// <summary>
        /// Record one hit on <paramref name="targetId"/> at <paramref name="nowSeconds"/> and return
        /// the award multiplier for that hit. No heap allocation.
        /// </summary>
        public float NextMultiplier(int targetId, float nowSeconds)
        {
            var index = Find(targetId);
            if (index >= 0)
            {
                ref var entry = ref _entries[index];
                if (nowSeconds - entry.LastAtSeconds >= IdleResetSeconds)
                {
                    entry.Count = 0;
                }

                entry.LastAtSeconds = nowSeconds;
                entry.Count++;
                return MultiplierForCount(entry.Count);
            }

            var slot = FindFreeSlot();
            if (slot < 0)
            {
                slot = FindOldestSlot();
            }

            _entries[slot] = new Entry
            {
                TargetId = targetId,
                LastAtSeconds = nowSeconds,
                Count = 1
            };
            return AwardMultipliers[0];
        }

        /// <summary>Forget every target (e.g. on encounter reset).</summary>
        public void Reset()
        {
            for (var i = 0; i < _entries.Length; i++)
            {
                _entries[i] = default;
            }
        }

        private int Find(int targetId)
        {
            for (var i = 0; i < _entries.Length; i++)
            {
                if (_entries[i].Count > 0 && _entries[i].TargetId == targetId)
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindFreeSlot()
        {
            for (var i = 0; i < _entries.Length; i++)
            {
                if (_entries[i].Count <= 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindOldestSlot()
        {
            var oldest = 0;
            var oldestAt = _entries[0].LastAtSeconds;
            for (var i = 1; i < _entries.Length; i++)
            {
                if (_entries[i].LastAtSeconds < oldestAt)
                {
                    oldest = i;
                    oldestAt = _entries[i].LastAtSeconds;
                }
            }

            return oldest;
        }

        private static float MultiplierForCount(int count)
        {
            if (count <= 0)
            {
                return AwardMultipliers[0];
            }

            var index = count - 1;
            return index < AwardMultipliers.Length ? AwardMultipliers[index] : 0f;
        }
    }
}
