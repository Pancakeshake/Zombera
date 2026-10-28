namespace Zombera.Audio
{
    /// <summary>
    ///     Fixed-capacity stride distance accumulator keyed by pooled instance id. Any <see cref="int" /> is a
    ///     valid key, including zero and negative <c>GetInstanceID()</c> values. One call per poll adds
    ///     <c>speed * dt</c>; the call reports a step when the stride is crossed and carries the overshoot.
    ///     <see cref="BeginPoll" /> + <see cref="EvictUnseen" /> reset an entry when an instance leaves the
    ///     active set, so a reused zombie does not inherit a half-finished stride.
    /// </summary>
    public sealed class SfxStrideAccumulator
    {
        private const byte StateEmpty = 0;
        private const byte StateUsed = 1;
        private const byte StateTombstone = 2;

        private readonly int[] _keys;
        private readonly float[] _values;
        private readonly int[] _seen;
        private readonly byte[] _state;
        private readonly int _mask;
        private int _count;
        private int _poll;
        private int _evictCursor;

        public SfxStrideAccumulator(int capacity = 16)
        {
            var size = 1;
            while (size < capacity) size <<= 1;
            _keys = new int[size];
            _values = new float[size];
            _seen = new int[size];
            _state = new byte[size];
            _mask = size - 1;
        }

        public int Capacity => _keys.Length;
        public int Count => _count;

        public void BeginPoll()
        {
            _poll++;
        }

        /// <summary>Adds distance and returns true exactly when a step boundary was crossed.</summary>
        public bool Accumulate(int id, float meters, float strideMeters)
        {
            if (strideMeters <= 0f || meters <= 0f) return false;
            var slot = FindExisting(id);
            if (slot < 0)
            {
                slot = FindInsertSlot(id);
                if (slot < 0)
                {
                    EvictOne();
                    slot = FindInsertSlot(id);
                }

                if (slot < 0) return false;
                _keys[slot] = id;
                _values[slot] = 0f;
                _state[slot] = StateUsed;
                _count++;
            }

            _seen[slot] = _poll;
            _values[slot] += meters;
            if (_values[slot] < strideMeters) return false;
            _values[slot] -= strideMeters;
            return true;
        }

        /// <summary>Zeroes an instance that is visible but too slow to step; keeps it for this poll.</summary>
        public void Reset(int id)
        {
            var slot = FindExisting(id);
            if (slot < 0) return;
            _values[slot] = 0f;
            _seen[slot] = _poll;
        }

        public bool TryGet(int id, out float value)
        {
            var slot = FindExisting(id);
            if (slot < 0)
            {
                value = 0f;
                return false;
            }

            value = _values[slot];
            return true;
        }

        public bool Remove(int id)
        {
            var slot = FindExisting(id);
            if (slot < 0) return false;
            _state[slot] = StateTombstone;
            _count--;
            return true;
        }

        public int EvictUnseen()
        {
            var removed = 0;
            for (var slot = 0; slot < _keys.Length; slot++)
            {
                if (_state[slot] != StateUsed || _seen[slot] == _poll) continue;
                _state[slot] = StateTombstone;
                _count--;
                removed++;
            }

            return removed;
        }

        public void Clear()
        {
            System.Array.Clear(_state, 0, _state.Length);
            _count = 0;
            _poll = 0;
        }

        private int FindExisting(int id)
        {
            var start = Hash(id) & _mask;
            for (var probe = 0; probe <= _mask; probe++)
            {
                var slot = (start + probe) & _mask;
                var state = _state[slot];
                if (state == StateEmpty) return -1;
                if (state == StateUsed && _keys[slot] == id) return slot;
            }

            return -1;
        }

        private int FindInsertSlot(int id)
        {
            var start = Hash(id) & _mask;
            var firstTombstone = -1;
            for (var probe = 0; probe <= _mask; probe++)
            {
                var slot = (start + probe) & _mask;
                var state = _state[slot];
                if (state == StateUsed)
                {
                    if (_keys[slot] == id) return slot;
                    continue;
                }

                if (state == StateTombstone)
                {
                    if (firstTombstone < 0) firstTombstone = slot;
                    continue;
                }

                return firstTombstone >= 0 ? firstTombstone : slot;
            }

            return firstTombstone;
        }

        private void EvictOne()
        {
            for (var probe = 0; probe <= _mask; probe++)
            {
                var slot = (_evictCursor + probe) & _mask;
                if (_state[slot] != StateUsed) continue;
                _state[slot] = StateTombstone;
                _count--;
                _evictCursor = (slot + 1) & _mask;
                return;
            }
        }

        private static int Hash(int key)
        {
            unchecked
            {
                var hash = (uint)key;
                hash ^= hash >> 16;
                hash *= 0x7FEB352D;
                hash ^= hash >> 15;
                return (int)(hash & 0x7FFFFFFF);
            }
        }
    }
}
