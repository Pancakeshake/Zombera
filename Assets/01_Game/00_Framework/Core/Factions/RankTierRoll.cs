// Scope: PLAN §11d rank stat roll — a Banded (tier, rank) cell draws each in-band key from the person seed.
using Zombera.Core.Population;

namespace Zombera.Factions
{
    /// <summary>
    ///     The rank-tier stat roll (PLAN §11d): a Banded (tier, rank) cell gives every in-band key its own
    ///     uniform level in the cell's band; a PersonRoll or unknown cell keeps the §9 background roll.
    /// </summary>
    /// <remarks>
    ///     In-band keys are the five attributes, Melee and Shooting, the five catalogued weapon specialities,
    ///     Vigilance and Leadership. A speciality joins this list when its catalog row lands; Polearms,
    ///     Unarmed, Archery and Throwing have no row yet and stay out.
    /// </remarks>
    public static class RankTierRoll
    {
        /// <summary>Distinguishes the rank-band stream from the §9 attribute and specialist streams. Fixed and odd.</summary>
        private const ulong RankSalt = 0x6A09E667F3BCC909UL;

        /// <summary>Spreads the per-key streams apart. Fixed and odd.</summary>
        private const ulong KeyMultiplier = 0x9E3779B97F4A7C15UL;

        // Catalogued specialities with no PersonStatKeys constant yet.
        private const int Pistols = 26;
        private const int Rifles = 27;
        private const int Shotguns = 28;
        private const int Blades = 29;
        private const int Blunt = 30;

        private static readonly int[] Keys =
        {
            PersonStatKeys.Strength,
            PersonStatKeys.Constitution,
            PersonStatKeys.Agility,
            PersonStatKeys.Endurance,
            PersonStatKeys.Perception,
            PersonStatKeys.Melee,
            PersonStatKeys.Shooting,
            Pistols,
            Rifles,
            Shotguns,
            Blades,
            Blunt,
            PersonStatKeys.Vigilance,
            PersonStatKeys.Leadership
        };

        /// <summary>Number of keys a Banded cell rolls (14).</summary>
        public static int InBandKeyCount => Keys.Length;

        /// <summary>In-band stat key at <paramref name="index" />; -1 when the index is out of range.</summary>
        public static int InBandKey(int index)
        {
            return index >= 0 && index < Keys.Length ? Keys[index] : -1;
        }

        /// <summary>
        ///     Rolls one person's band block: every in-band key at its own uniform level in [min, max], every
        ///     other key 0. A negative id, a PersonRoll cell, an unknown tier or a rank the tier does not have
        ///     returns <c>default</c>, so there is no band to apply and the §9 roll stands.
        /// </summary>
        /// <remarks>
        ///     The draw depends only on (worldSeed, personId, key), never on the tier or rank, so a person's
        ///     place inside any band is stable.
        /// </remarks>
        public static PersonSkillBlock Roll(int personId, int worldSeed, string tierId, FactionRank baseRank)
        {
            if (personId < 0) return default;
            if (!RankTierBands.TryGet(tierId, baseRank, out var min, out var max)) return default;

            var span = (ulong)(max - min + 1);
            var block = default(PersonSkillBlock);
            for (var i = 0; i < Keys.Length; i++)
            {
                var key = Keys[i];
                var state = PersonSeed.Of(worldSeed, personId) ^ RankSalt ^ ((ulong)(key + 1) * KeyMultiplier);
                var level = min + (int)(Next(ref state) % span);
                block = block.WithLevel(key, level);
            }

            return block;
        }

        /// <summary>
        ///     Sum of the in-band levels: <see cref="Roll" /> for a Banded cell, otherwise the §9
        ///     <see cref="PersonSkills.Roll(int, int)" /> levels over the same keys, so candidates in a §9 tier
        ///     can still be ranked. Population Sim calls this with <c>BaseRank</c>, never the current rank, to
        ///     pick who is promoted.
        /// </summary>
        public static int Strength(int personId, int worldSeed, string tierId, FactionRank baseRank)
        {
            if (personId < 0) return 0;

            var block = RankTierBands.TryGet(tierId, baseRank, out _, out _)
                ? Roll(personId, worldSeed, tierId, baseRank)
                : PersonSkills.Roll(personId, worldSeed);
            return SumInBand(block);
        }

        private static int SumInBand(PersonSkillBlock block)
        {
            var total = 0;
            for (var i = 0; i < Keys.Length; i++) total += block[Keys[i]];
            return total;
        }

        /// <summary>
        ///     splitmix64 step — the same stream as <see cref="PersonSkills" />, but a <c>ref</c> state so the
        ///     roll needs no object and therefore no allocation.
        /// </summary>
        private static ulong Next(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
