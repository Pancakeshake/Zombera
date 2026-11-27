using System;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Small deterministic PRNG (splitmix64 stream). A seed plus the input list produces the same city on
    ///     every run and every machine, which is what makes the delta save a delta and not a full copy.
    /// </summary>
    public sealed class DeterministicRng
    {
        private ulong _state;

        public DeterministicRng(ulong seed)
        {
            _state = seed == 0UL ? 0x9E3779B97F4A7C15UL : seed;
        }

        public ulong NextULong()
        {
            _state += 0x9E3779B97F4A7C15UL;
            var z = _state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Uniform integer in [0, maxExclusive).</summary>
        public int NextInt(int maxExclusive)
        {
            if (maxExclusive <= 1) return 0;
            return (int)(NextULong() % (ulong)maxExclusive);
        }

        /// <summary>Uniform float in [0, 1), using the top 24 bits so every value is representable.</summary>
        public float NextFloat()
        {
            return (NextULong() >> 40) * (1f / 16777216f);
        }

        /// <summary>Uniform double in [0, 1), from 53 bits so consumers that need precision get it.</summary>
        public double NextDouble()
        {
            return (NextULong() >> 11) * (1.0 / 9007199254740992.0);
        }

        public float Range(float minInclusive, float maxExclusive)
        {
            return minInclusive + (maxExclusive - minInclusive) * NextFloat();
        }

        public int Range(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + NextInt(maxExclusive - minInclusive);
        }

        public bool Chance(float probability)
        {
            return NextFloat() < probability;
        }
    }
}
