// Fixed-capacity per-shot victim dedupe: pellets on one victim become one aggregated damage event.
using System;

namespace Zombera.Combat.Firearms
{
    /// <summary>
    /// Aggregates every pellet of one shot per victim, so a shotgun blast deals one summed damage
    /// event per victim instead of one event per pellet. The buffers are allocated once; resolving
    /// a shot performs no allocation.
    /// </summary>
    public sealed class ShotVictimAggregator
    {
        /// <summary>Maximum number of distinct victims one shot can aggregate.</summary>
        public const int Capacity = 16;

        private readonly int[] _victimIds = new int[Capacity];
        private readonly float[] _damages = new float[Capacity];
        private readonly int[] _pelletCounts = new int[Capacity];
        private int _count;

        /// <summary>Number of distinct victims currently aggregated.</summary>
        public int Count => _count;

        /// <summary>Clears every aggregated victim without touching the allocated buffers.</summary>
        public void Reset()
        {
            _count = 0;
        }

        /// <summary>
        /// Adds one pellet to a victim, creating the victim entry on first contact. Returns false
        /// only when the buffer is full and <paramref name="victimId"/> is new; an id already in
        /// the buffer keeps aggregating even when the buffer is full.
        /// </summary>
        public bool AddHit(int victimId, float damage, int pellets)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_victimIds[i] != victimId)
                {
                    continue;
                }

                _damages[i] += damage;
                _pelletCounts[i] += pellets;
                return true;
            }

            if (_count >= Capacity)
            {
                return false;
            }

            _victimIds[_count] = victimId;
            _damages[_count] = damage;
            _pelletCounts[_count] = pellets;
            _count++;
            return true;
        }

        /// <summary>Victim id at an aggregated slot, from 0 to <see cref="Count"/> - 1.</summary>
        public int VictimIdAt(int index)
        {
            CheckIndex(index);
            return _victimIds[index];
        }

        /// <summary>Summed damage at an aggregated slot, from 0 to <see cref="Count"/> - 1.</summary>
        public float DamageAt(int index)
        {
            CheckIndex(index);
            return _damages[index];
        }

        /// <summary>Summed pellet count at an aggregated slot, from 0 to <see cref="Count"/> - 1.</summary>
        public int PelletCountAt(int index)
        {
            CheckIndex(index);
            return _pelletCounts[index];
        }

        private void CheckIndex(int index)
        {
            if (index < 0 || index >= _count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }
}
