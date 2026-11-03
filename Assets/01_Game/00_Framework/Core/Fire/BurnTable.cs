// Scope: F0 fire core - fixed-capacity burning status table and its damage rows.
using System;

namespace Zombera.Fire
{
    /// <summary>One damage row emitted by <see cref="BurnTable.Tick"/>.</summary>
    public readonly struct BurnDamage
    {
        public readonly int UnitId;

        public readonly float Amount;

        public readonly int SourceId;

        public BurnDamage(int unitId, float amount, int sourceId)
        {
            UnitId = unitId;
            Amount = amount;
            SourceId = sourceId;
        }
    }

    /// <summary>
    /// Fixed parallel arrays of burning units. Nothing is allocated after the constructor, so the
    /// director can tick it without GC pressure.
    /// </summary>
    public sealed class BurnTable
    {
        private readonly int[] _unitIds;
        private readonly float[] _remainingSeconds;
        private readonly float[] _damagePerSecond;
        private readonly int[] _sourceIds;
        private int _count;

        public BurnTable(int capacity = 64)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));

            _unitIds = new int[capacity];
            _remainingSeconds = new float[capacity];
            _damagePerSecond = new float[capacity];
            _sourceIds = new int[capacity];
        }

        public int Count => _count;

        public int Capacity => _unitIds.Length;

        /// <summary>
        /// Refreshes an existing unit to the longer remaining time and the higher dps, or appends a
        /// new unit. False only when a new unit cannot fit.
        /// </summary>
        public bool Apply(int unitId, float seconds, float dps, int sourceId)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_unitIds[i] != unitId) continue;

                if (seconds > _remainingSeconds[i]) _remainingSeconds[i] = seconds;
                if (dps > _damagePerSecond[i])
                {
                    _damagePerSecond[i] = dps;
                    _sourceIds[i] = sourceId;
                }

                return true;
            }

            if (_count >= _unitIds.Length) return false;

            _unitIds[_count] = unitId;
            _remainingSeconds[_count] = seconds;
            _damagePerSecond[_count] = dps;
            _sourceIds[_count] = sourceId;
            _count++;
            return true;
        }

        public bool Remove(int unitId)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_unitIds[i] != unitId) continue;

                RemoveAtSwap(i);
                return true;
            }

            return false;
        }

        public void Clear()
        {
            _count = 0;
        }

        public bool IsBurning(int unitId)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_unitIds[i] == unitId) return true;
            }

            return false;
        }

        /// <summary>
        /// Writes one row per burning unit, caps the amount at the damage its remaining time can
        /// still deliver, then drops entries whose time ran out. Returns the written row count.
        /// </summary>
        public int Tick(float realDt, BurnDamage[] output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (output.Length < _count) throw new ArgumentException("Output is smaller than the burn table.", nameof(output));

            var dt = realDt > 0f ? realDt : 0f;
            var written = 0;
            var i = 0;

            while (i < _count)
            {
                var remaining = _remainingSeconds[i];
                var step = dt < remaining ? dt : remaining;
                output[written] = new BurnDamage(_unitIds[i], _damagePerSecond[i] * step, _sourceIds[i]);
                written++;

                remaining -= dt;
                if (remaining <= 0f)
                {
                    RemoveAtSwap(i);
                    continue;
                }

                _remainingSeconds[i] = remaining;
                i++;
            }

            return written;
        }

        private void RemoveAtSwap(int index)
        {
            var last = _count - 1;
            if (index != last)
            {
                _unitIds[index] = _unitIds[last];
                _remainingSeconds[index] = _remainingSeconds[last];
                _damagePerSecond[index] = _damagePerSecond[last];
                _sourceIds[index] = _sourceIds[last];
            }

            _count = last;
        }
    }
}
