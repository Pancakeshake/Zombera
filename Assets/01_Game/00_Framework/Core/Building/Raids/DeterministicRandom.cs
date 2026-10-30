// Deterministic PRNG used by raids and the siege sim (PLAN §7A.2 / §7B.2). No System.Random.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Allocation-free SplitMix64 stream. Same state = same sequence on every platform:
    /// all mixing is integer arithmetic and <see cref="NextFloat01"/> keeps exactly 24 bits.
    /// </summary>
    public struct DeterministicRandom
    {
        private const ulong GoldenGamma = 0x9E3779B97F4A7C15UL;
        private const float FloatScale = 1f / 16777216f; // 2^-24

        private ulong _state;

        public DeterministicRandom(ulong seed)
        {
            _state = Mix(seed ^ GoldenGamma);
        }

        /// <summary>Raw state; used by tests and save games to record a stream position.</summary>
        public ulong State => _state;

        /// <summary>
        /// Mixes the three raid facts of PLAN §7B.2 — world seed, base id and game hour — into
        /// one stream. Each component changes the sequence.
        /// </summary>
        public void Seed(int worldSeed, int baseId, int gameHour)
        {
            var hash = GoldenGamma;
            hash = Mix(hash ^ (uint)worldSeed);
            hash = Mix(hash ^ ((ulong)(uint)baseId << 32));
            hash = Mix(hash ^ (uint)gameHour);
            _state = hash;
        }

        public void Seed(ulong seed)
        {
            _state = Mix(seed ^ GoldenGamma);
        }

        /// <summary>Next 64-bit output (the SplitMix64 step).</summary>
        public ulong NextUInt64()
        {
            _state += GoldenGamma;
            return Mix(_state);
        }

        /// <summary>Uniform float in [0, 1). Never returns exactly 1.</summary>
        public float NextFloat01()
        {
            return (NextUInt64() >> 40) * FloatScale;
        }

        /// <summary>Uniform int in [minInclusive, maxExclusive); an empty range returns the minimum.</summary>
        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive)
            {
                return minInclusive;
            }

            var range = (ulong)((long)maxExclusive - minInclusive);
            return (int)(minInclusive + (long)(NextUInt64() % range));
        }

        private static ulong Mix(ulong value)
        {
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            return value ^ (value >> 31);
        }
    }
}
