using Zombera.Core;

namespace Zombera.Inventory
{
    /// <summary>Deterministic SplitMix64 source for loot rolls; no BCL randomness.</summary>
    public sealed class InventoryRandom : IRandomSource
    {
        private ulong _state;

        public InventoryRandom(ulong seed)
        {
            _state = seed == 0UL ? 0x9E3779B97F4A7C15UL : seed;
        }

        public ulong Seed { get { return _state; } }

        public float NextFloat01()
        {
            var value = NextUInt64() >> 40;
            return value * (1f / 16777216f);
        }

        public ulong NextUInt64()
        {
            unchecked
            {
                _state += 0x9E3779B97F4A7C15UL;
                var z = _state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
    }
}
