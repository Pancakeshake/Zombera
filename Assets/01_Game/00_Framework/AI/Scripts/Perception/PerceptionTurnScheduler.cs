// Pure, allocation-free scheduling primitives for the perception host (unit-tested without a scene).
namespace Zombera.AI.Perception
{
    /// <summary>
    ///     Per-frame cap on occlusion rays. <see cref="TryConsume" /> never grants more than the capacity it was
    ///     built with, and a zero/negative capacity grants none.
    /// </summary>
    public struct PerceptionLinecastBudget
    {
        private readonly int _capacity;
        private int _used;

        public PerceptionLinecastBudget(int capacity)
        {
            _capacity = capacity < 0 ? 0 : capacity;
            _used = 0;
        }

        public int Capacity => _capacity;

        public int Remaining => _capacity - _used;

        public bool IsExhausted => _used >= _capacity;

        public bool TryConsume()
        {
            if (_used >= _capacity) return false;
            _used++;
            return true;
        }
    }

    /// <summary>
    ///     Fair round-robin cursor over a list whose length can change between frames (zombies spawn and are
    ///     pooled). Every call advances so a short list never starves the tail of a longer one.
    /// </summary>
    public sealed class PerceptionRoundRobin
    {
        private int _cursor;

        /// <summary>Index the next claim will start at (diagnostics only).</summary>
        public int Cursor => _cursor;

        /// <summary>Returns the next index in [0, count), or -1 when there is nothing to serve.</summary>
        public int Next(int count)
        {
            if (count <= 0)
            {
                _cursor = 0;
                return -1;
            }

            if (_cursor >= count) _cursor = 0;

            var index = _cursor;
            _cursor = index + 1 >= count ? 0 : index + 1;
            return index;
        }
    }
}
