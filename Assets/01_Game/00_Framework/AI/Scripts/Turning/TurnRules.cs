// Pure rules for death-to-turn scheduling: role eligibility, seeded delay and turn guards.
// No Unity runtime APIs are used, so this file compiles and runs offline.

using Zombera.Characters;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Stateless rules shared by the runtime death-to-turn flow. Deterministic and allocation-free.
    /// </summary>
    public static class TurnRules
    {
        private const uint FnvOffsetBasis = 2166136261u;
        private const uint FnvPrime = 16777619u;
        private const double UIntRange = 4294967296.0;

        /// <summary>
        ///     True when a unit in <paramref name="role" /> turns on death. Zombies never turn; the player
        ///     turns only when explicitly enabled. An unknown future role turns, so new roles are not
        ///     silently skipped.
        /// </summary>
        public static bool RoleTurns(UnitRole role, bool turnPlayer)
        {
            switch (role)
            {
                case UnitRole.Zombie:
                    return false;

                case UnitRole.Player:
                    return turnPlayer;

                case UnitRole.SquadMember:
                case UnitRole.Survivor:
                case UnitRole.Enemy:
                case UnitRole.Bandit:
                    return true;

                default:
                    return true;
            }
        }

        /// <summary>
        ///     Deterministic uniform delay in [min, max], derived from FNV-1a(unitId) ^ sessionSeed.
        ///     Bounds are clamped to 0 and swapped when reversed.
        /// </summary>
        public static float DelaySeconds(string unitId, int sessionSeed, float min, float max)
        {
            if (min < 0f) min = 0f;
            if (max < 0f) max = 0f;
            if (min > max)
            {
                var swap = min;
                min = max;
                max = swap;
            }

            var hash = Fnv1a(unitId) ^ (uint)sessionSeed;

            // Avalanche the seed xor so nearby ids (unit-1, unit-2, ...) do not produce nearby delays.
            hash ^= hash >> 16;
            hash *= 0x7feb352du;
            hash ^= hash >> 15;
            hash *= 0x846ca68bu;
            hash ^= hash >> 16;

            var t = hash / UIntRange;
            return min + (float)((max - min) * t);
        }

        /// <summary>False when the head was destroyed or the unit already turned.</summary>
        public static bool CanTurn(bool headDestroyed, bool alreadyTurned)
        {
            return !headDestroyed && !alreadyTurned;
        }

        // 32-bit FNV-1a over UTF-16 code units. Stable across processes, unlike string.GetHashCode.
        private static uint Fnv1a(string value)
        {
            var hash = FnvOffsetBasis;
            if (string.IsNullOrEmpty(value)) return hash;

            for (var i = 0; i < value.Length; i++)
            {
                hash ^= value[i];
                hash *= FnvPrime;
            }

            return hash;
        }
    }
}
