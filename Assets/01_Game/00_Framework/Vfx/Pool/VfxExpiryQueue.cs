namespace Zombera.Vfx.Runtime
{
    /// <summary>Binary min-heap of one-shot expiry entries. Fixed storage; no allocation after construction.</summary>
    public sealed class VfxExpiryQueue
    {
        private readonly float[] _endTimes;
        private readonly int[] _slots;
        private readonly int[] _generations;
        private int _count;

        public VfxExpiryQueue(int capacity)
        {
            if (capacity < 1) capacity = 1;

            _endTimes = new float[capacity];
            _slots = new int[capacity];
            _generations = new int[capacity];
        }

        public int Count => _count;

        public int Capacity => _endTimes.Length;

        public bool Push(float endTime, VfxHandle handle)
        {
            if (_count >= _endTimes.Length) return false;

            var index = _count++;
            _endTimes[index] = endTime;
            _slots[index] = handle.Slot;
            _generations[index] = handle.Generation;
            SiftUp(index);
            return true;
        }

        public bool TryPopExpired(float now, out VfxHandle handle)
        {
            if (_count == 0 || _endTimes[0] > now)
            {
                handle = default;
                return false;
            }

            handle = new VfxHandle(_slots[0], _generations[0]);
            _count--;
            if (_count > 0)
            {
                _endTimes[0] = _endTimes[_count];
                _slots[0] = _slots[_count];
                _generations[0] = _generations[_count];
                SiftDown(0);
            }

            return true;
        }

        public void Clear()
        {
            _count = 0;
        }

        private void SiftUp(int index)
        {
            while (index > 0)
            {
                var parent = (index - 1) / 2;
                if (_endTimes[parent] <= _endTimes[index]) break;

                Swap(parent, index);
                index = parent;
            }
        }

        private void SiftDown(int index)
        {
            while (true)
            {
                var left = index * 2 + 1;
                if (left >= _count) return;

                var right = left + 1;
                var smallest = right < _count && _endTimes[right] < _endTimes[left] ? right : left;
                if (_endTimes[index] <= _endTimes[smallest]) return;

                Swap(index, smallest);
                index = smallest;
            }
        }

        private void Swap(int left, int right)
        {
            var time = _endTimes[left];
            _endTimes[left] = _endTimes[right];
            _endTimes[right] = time;

            var slot = _slots[left];
            _slots[left] = _slots[right];
            _slots[right] = slot;

            var generation = _generations[left];
            _generations[left] = _generations[right];
            _generations[right] = generation;
        }
    }
}
