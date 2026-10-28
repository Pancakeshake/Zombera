namespace Zombera.Audio
{
    /// <summary>
    ///     Per-cue active-instance and minimum-interval accounting. Fixed capacity, open addressing,
    ///     and no allocation on <see cref="TryAcquire" /> / <see cref="Release" />.
    /// </summary>
    public sealed class SfxVoiceGate
    {
        private readonly int[] _keys;
        private readonly int[] _active;
        private readonly float[] _lastStart;
        private readonly bool[] _used;
        private readonly bool[] _hasStart;
        private readonly int _mask;

        public SfxVoiceGate(int capacity = 256)
        {
            var size = 1;
            while (size < capacity) size <<= 1;
            _keys = new int[size];
            _active = new int[size];
            _lastStart = new float[size];
            _used = new bool[size];
            _hasStart = new bool[size];
            _mask = size - 1;
        }

        public int Capacity => _keys.Length;

        public bool TryAcquire(int cueKey, float now, int maxInstances, float minInterval)
        {
            if (maxInstances <= 0) return false;
            var slot = FindSlot(cueKey);
            if (slot < 0) slot = ReserveSlot(cueKey);
            if (slot < 0) return false;
            if (_active[slot] >= maxInstances) return false;
            if (_hasStart[slot] && now - _lastStart[slot] < minInterval) return false;
            _active[slot]++;
            _lastStart[slot] = now;
            _hasStart[slot] = true;
            return true;
        }

        public void Release(int cueKey)
        {
            var slot = FindSlot(cueKey);
            if (slot >= 0 && _active[slot] > 0) _active[slot]--;
        }

        public int ActiveCount(int cueKey)
        {
            var slot = FindSlot(cueKey);
            return slot >= 0 ? _active[slot] : 0;
        }

        private int FindSlot(int cueKey)
        {
            var start = Hash(cueKey) & _mask;
            for (var probe = 0; probe <= _mask; probe++)
            {
                var slot = (start + probe) & _mask;
                if (!_used[slot]) return -1;
                if (_keys[slot] == cueKey) return slot;
            }

            return -1;
        }

        private int ReserveSlot(int cueKey)
        {
            var start = Hash(cueKey) & _mask;
            for (var probe = 0; probe <= _mask; probe++)
            {
                var slot = (start + probe) & _mask;
                if (_used[slot]) continue;
                _used[slot] = true;
                _keys[slot] = cueKey;
                return slot;
            }

            return -1;
        }

        private static int Hash(int key)
        {
            unchecked
            {
                var hash = key * 397;
                return hash & 0x7FFFFFFF;
            }
        }
    }
}
