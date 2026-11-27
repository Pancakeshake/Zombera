// Default IRandomSource for perception: xorshift32, no System.Random and no shared global state.
using Zombera.Core;

namespace Zombera.Perception
{
    public sealed class XorShiftPerceptionRandom : IRandomSource
    {
        private const uint ZeroSeedReplacement = 0x9E3779B9u;
        private const float UInt24ToFloat = 1f / 16777216f;

        private uint _state;

        public XorShiftPerceptionRandom(uint seed)
        {
            _state = seed == 0u ? ZeroSeedReplacement : seed;
        }

        public uint NextUInt()
        {
            uint value = _state;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            _state = value;
            return value;
        }

        public float NextFloat01()
        {
            return (NextUInt() >> 8) * UInt24ToFloat;
        }
    }
}
