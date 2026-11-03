namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Fixed-capacity slot table with a generation per slot. A handle whose generation no longer matches is
    ///     stale and every operation on it is a no-op.
    /// </summary>
    public sealed class VfxHandleTable
    {
        private readonly int[] _generations;
        private readonly bool[] _live;
        private readonly int[] _free;
        private int _freeCount;

        public VfxHandleTable(int capacity)
        {
            if (capacity < 1) capacity = 1;

            _generations = new int[capacity];
            _live = new bool[capacity];
            _free = new int[capacity];
            _freeCount = capacity;

            for (var i = 0; i < capacity; i++)
            {
                _generations[i] = 1;
                _free[i] = i;
            }
        }

        public int Capacity => _generations.Length;

        public int LiveCount => _generations.Length - _freeCount;

        public VfxHandle Allocate()
        {
            if (_freeCount == 0) return default;

            var slot = _free[--_freeCount];
            _live[slot] = true;
            return new VfxHandle(slot, _generations[slot]);
        }

        public bool Free(VfxHandle handle)
        {
            if (!IsLive(handle)) return false;

            _live[handle.Slot] = false;
            _generations[handle.Slot]++;
            if (_generations[handle.Slot] <= 0) _generations[handle.Slot] = 1;
            _free[_freeCount++] = handle.Slot;
            return true;
        }

        public bool IsLive(VfxHandle handle)
        {
            if (handle.Slot < 0 || handle.Slot >= _generations.Length) return false;
            if (handle.Generation <= 0 || !_live[handle.Slot]) return false;
            return _generations[handle.Slot] == handle.Generation;
        }
    }
}
