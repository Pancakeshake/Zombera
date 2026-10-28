// Pure plan for a body the player finds: whether it rises, which death pose it wears, its yaw and
// its wake delay. Deterministic from (seed, position quantised to 0.5 m) through FNV-1a, so it uses
// no Unity runtime API and compiles/runs offline.

using UnityEngine;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Stateless rules for found bodies. Two calls with the same seed and a position in the same
    ///     0.5 m cell always return the same plan, on every process and every session.
    /// </summary>
    public static class FoundBodyPlan
    {
        /// <summary>Share of found bodies that get up when the player comes close.</summary>
        public const float DefaultRiseFraction = 0.6f;

        /// <summary>Side of the position cell a plan is quantised to, in metres.</summary>
        public const float QuantumMetres = 0.5f;

        private const uint FnvOffsetBasis = 2166136261u;
        private const uint FnvPrime = 16777619u;

        // The low 24 bits are an exact power-of-two fraction, so a unit value never reaches 1.
        private const uint UnitMask = 0x00FFFFFFu;
        private const float UnitScale = 1f / 16777216f;
        private const float DegreesPerTurn = 360f;
        private const uint PoseCount = 3u;

        // One hash stream per decision, so rise, pose and yaw do not move together.
        private const uint RiseChannel = 1u;
        private const uint PoseChannel = 2u;
        private const uint YawChannel = 3u;
        private const uint WakeDelayChannel = 4u;

        /// <summary>Rolls the plan with the default rise fraction.</summary>
        public static void Roll(
            int seed,
            Vector3 position,
            out bool willRise,
            out int deathPose,
            out float yawDegrees)
        {
            Roll(seed, position, DefaultRiseFraction, out willRise, out deathPose, out yawDegrees);
        }

        /// <summary>
        ///     Rolls the plan. <paramref name="riseFraction" /> is clamped to 0..1; 0 means the body never
        ///     rises, 1 means it always does. The death pose is 1..3 and the yaw is in [0, 360).
        /// </summary>
        public static void Roll(
            int seed,
            Vector3 position,
            float riseFraction,
            out bool willRise,
            out int deathPose,
            out float yawDegrees)
        {
            var clampedRise = riseFraction < 0f ? 0f : riseFraction > 1f ? 1f : riseFraction;

            willRise = Unit(Hash(seed, position, RiseChannel)) < clampedRise;
            deathPose = 1 + (int)(Hash(seed, position, PoseChannel) % PoseCount);
            yawDegrees = Unit(Hash(seed, position, YawChannel)) * DegreesPerTurn;
        }

        /// <summary>
        ///     Deterministic wake delay in [min, max]. Bounds are clamped to 0 and swapped when reversed.
        /// </summary>
        public static float WakeDelay(int seed, Vector3 position, float min, float max)
        {
            if (min < 0f) min = 0f;
            if (max < 0f) max = 0f;

            if (min > max)
            {
                var swap = min;
                min = max;
                max = swap;
            }

            return min + (max - min) * Unit(Hash(seed, position, WakeDelayChannel));
        }

        // 32-bit FNV-1a over the seed, the quantised cell and a channel salt, then an avalanche so
        // neighbouring cells do not produce neighbouring plans.
        private static uint Hash(int seed, Vector3 position, uint channel)
        {
            var hash = FnvOffsetBasis;
            hash = Mix(hash, (uint)seed);
            hash = Mix(hash, (uint)Quantise(position.x));
            hash = Mix(hash, (uint)Quantise(position.y));
            hash = Mix(hash, (uint)Quantise(position.z));
            hash = Mix(hash, channel);

            hash ^= hash >> 16;
            hash *= 0x7feb352du;
            hash ^= hash >> 15;
            hash *= 0x846ca68bu;
            hash ^= hash >> 16;
            return hash;
        }

        // FNV-1a over the four bytes of the value, low byte first.
        private static uint Mix(uint hash, uint value)
        {
            hash = (hash ^ (value & 0xFFu)) * FnvPrime;
            hash = (hash ^ ((value >> 8) & 0xFFu)) * FnvPrime;
            hash = (hash ^ ((value >> 16) & 0xFFu)) * FnvPrime;
            hash = (hash ^ (value >> 24)) * FnvPrime;
            return hash;
        }

        // 0.5 m cells, addressed in half-metres so the hash consumes exact integers.
        private static int Quantise(float value)
        {
            return Mathf.RoundToInt(value * (1f / QuantumMetres));
        }

        private static float Unit(uint hash)
        {
            return (hash & UnitMask) * UnitScale;
        }
    }
}
