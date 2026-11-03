namespace Zombera.Vfx.Runtime
{
    /// <summary>Fixed ring of decal slots. The oldest slot is returned when the ring is full.</summary>
    public sealed class DecalRing
    {
        public const int DefaultCapacity = 96;

        private readonly int _capacity;
        private int _next;
        private int _count;

        public DecalRing(int capacity = DefaultCapacity)
        {
            _capacity = capacity < 1 ? 1 : capacity;
        }

        public int Capacity => _capacity;

        public int Count => _count;

        /// <summary>Returns the slot to reuse. The first 96 calls are sequential; call 97 returns slot 0.</summary>
        public int Allocate()
        {
            var slot = _next;
            _next++;
            if (_next >= _capacity) _next = 0;
            if (_count < _capacity) _count++;
            return slot;
        }

        public int PeekOldest() => _next;

        public void Clear()
        {
            _next = 0;
            _count = 0;
        }
    }
}
