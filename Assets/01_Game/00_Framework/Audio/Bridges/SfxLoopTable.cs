namespace Zombera.Audio
{
    /// <summary>
    ///     Fixed-capacity table of live engine loops keyed by car id. Any <see cref="int" /> is a valid key,
    ///     including zero and negative ids. <see cref="Diff" /> compares the ids picked this poll with the table
    ///     and returns the ids to start and the handles to stop, writing into caller-owned arrays so a poll
    ///     allocates nothing. Removing an entry from the stop list is the caller's job, done after
    ///     <see cref="Diff" />.
    /// </summary>
    public sealed class SfxLoopTable
    {
        private const byte StateEmpty = 0;
        private const byte StateUsed = 1;
        private const byte StateTombstone = 2;

        private readonly int[] _keys;
        private readonly int[] _handles;
        private readonly int[] _seen;
        private readonly byte[] _state;
        private readonly int _mask;
        private int _count;
        private int _poll;

        public SfxLoopTable(int capacity = 16)
        {
            var size = 1;
            while (size < capacity) size <<= 1;
            _keys = new int[size];
            _handles = new int[size];
            _seen = new int[size];
            _state = new byte[size];
            _mask = size - 1;
        }

        public int Capacity => _keys.Length;
        public int Count => _count;

        /// <summary>Starts a new diff round; entries not touched by <see cref="Diff" /> become stops.</summary>
        public void BeginPoll()
        {
            _poll++;
        }

        /// <summary>Adds or replaces the handle for a newly started loop.</summary>
        public void Set(int id, int handle)
        {
            if (handle == 0) return;
            var slot = FindExisting(id);
            if (slot < 0) slot = FindInsertSlot(id);
            if (slot < 0)
            {
                EvictOne();
                slot = FindInsertSlot(id);
            }

            if (slot < 0) return;
            if (_state[slot] != StateUsed) _count++;
            _keys[slot] = id;
            _handles[slot] = handle;
            _state[slot] = StateUsed;
            _seen[slot] = _poll;
        }

        public bool TryGetHandle(int id, out int handle)
        {
            var slot = FindExisting(id);
            if (slot < 0)
            {
                handle = 0;
                return false;
            }

            handle = _handles[slot];
            return handle != 0;
        }

        /// <summary>
        ///     Writes the picked ids that are absent from the table into <paramref name="startIds" /> and
        ///     the ids of table entries that were not picked into <paramref name="stopIds" />. Marks every
        ///     id already present as seen this poll. Never removes an entry, so a caller can still read
        ///     its handle through <see cref="TryGetHandle" /> before calling <see cref="Remove" />.
        /// </summary>
        public void Diff(int[] pickedIds, int pickedCount, int[] startIds, out int startCount, int[] stopIds,
            out int stopCount)
        {
            startCount = 0;
            stopCount = 0;
            var safePicked = pickedIds == null ? 0 : System.Math.Min(pickedCount, pickedIds.Length);
            if (safePicked < 0) safePicked = 0;
            for (var i = 0; i < safePicked; i++)
            {
                var id = pickedIds[i];
                var slot = FindExisting(id);
                if (slot >= 0)
                {
                    _seen[slot] = _poll;
                    continue;
                }

                if (startIds != null && startCount < startIds.Length) startIds[startCount++] = id;
            }

            for (var slot = 0; slot < _keys.Length; slot++)
            {
                if (_state[slot] != StateUsed || _seen[slot] == _poll) continue;
                if (stopIds == null || stopCount >= stopIds.Length) continue;
                stopIds[stopCount++] = _keys[slot];
            }
        }

        /// <summary>Removes an entry whose loop has been stopped. Keeps the table bounded by live loops.</summary>
        public bool Remove(int id)
        {
            var slot = FindExisting(id);
            if (slot < 0) return false;
            _state[slot] = StateTombstone;
            _count--;
            return true;
        }

        /// <summary>Removes every entry and writes its handle into <paramref name="handles" />.</summary>
        public int Drain(int[] handles)
        {
            var count = 0;
            for (var slot = 0; slot < _keys.Length; slot++)
            {
                if (_state[slot] != StateUsed) continue;
                if (handles != null && count < handles.Length) handles[count++] = _handles[slot];
                _state[slot] = StateEmpty;
            }

            _count = 0;
            _poll = 0;
            return count;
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
            for (var slot = 0; slot < _keys.Length; slot++)
            {
                if (_state[slot] != StateUsed) continue;
                _state[slot] = StateTombstone;
                _count--;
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
