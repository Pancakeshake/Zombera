// Default ISocialRandom: xorshift64*, no System.Random and no shared global state.
namespace Zombera.Social
{
    public sealed class XorShiftSocialRandom : ISocialRandom
    {
        private const ulong ZeroSeedReplacement = 0x9E3779B97F4A7C15UL;
        private const float ULongToFloat = 1f / 16777216f;

        private ulong _state;

        public XorShiftSocialRandom(ulong seed)
        {
            _state = seed == 0UL ? ZeroSeedReplacement : seed;
        }

        public ulong NextULong()
        {
            ulong value = _state;
            value ^= value >> 12;
            value ^= value << 25;
            value ^= value >> 27;
            _state = value;
            return value * 2685821657736338717UL;
        }

        public ulong NextUInt()
        {
            return NextULong();
        }

        public float NextFloat01()
        {
            return (NextULong() >> 40) * ULongToFloat;
        }
    }
}
