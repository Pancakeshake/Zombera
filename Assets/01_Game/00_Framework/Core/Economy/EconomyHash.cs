// Local SplitMix64, so stock/pocket rolls never touch System.Random.
using Zombera.Core;

namespace Zombera.Economy
{
    internal static class EconomyHash
    {
        private const ulong Golden = 0x9E3779B97F4A7C15UL;

        public static ulong Mix(ulong value)
        {
            var z = value + Golden;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public static ulong Combine(int seed, int day)
        {
            var value = ((ulong)(uint)seed << 32) ^ (uint)day;
            return Mix(value);
        }
    }

    internal sealed class SplitMixRandom : IRandomSource
    {
        private ulong _state;

        public SplitMixRandom(ulong seed)
        {
            _state = seed;
        }

        public ulong NextUInt64()
        {
            _state += 0x9E3779B97F4A7C15UL;
            var z = _state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public float NextFloat01()
        {
            return (NextUInt64() >> 40) * (1f / (1 << 24));
        }

        public int NextInt(int maxExclusive)
        {
            if (maxExclusive <= 1)
            {
                return 0;
            }

            return (int)(NextUInt64() % (ulong)maxExclusive);
        }
    }
}
