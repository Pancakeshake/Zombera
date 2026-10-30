// PersonSkills.cs
// Scope: PersonSkills.Roll — the whole "every NPC has a deterministic random mix of skills/attributes" rule, with
// no storage and no save field. Unity-free, allocation-free, dependency-free.

namespace Zombera.Core.Population
{
    /// <summary>
    ///     Optional, storage-free override seam: a system that already knows a person's level for a key (an authored
    ///     companion sheet, a scenario's scripted NPC) can replace the rolled value without adding a save field.
    ///     Return false to keep the roll. Overrides never invent a person: an anonymous (-1) id stays an empty block.
    /// </summary>
    public interface IPersonSkillOverrides
    {
        /// <summary>True to use <paramref name="level" /> for this (person, key) instead of the rolled level.</summary>
        bool TryGetLevel(int personId, int key, out int level);
    }

    /// <summary>
    ///     Deterministic, storage-free skill roll. <see cref="Roll(int, int)" /> derives every level from
    ///     (personId, worldSeed) through the shared <see cref="PersonSeed" />, so a person keeps the same mix with no
    ///     save data, no per-person object and no allocation per call — and two systems that ask for the same person
    ///     get the same answer.
    /// </summary>
    /// <remarks>
    ///     DISTRIBUTION RULE (agreed with the Stealth Perception and NPC Dialogue chats).
    ///     <list type="bullet">
    ///         <item>
    ///             Skills: exactly <see cref="MinSpecialties" />-<see cref="MaxSpecialties" /> "specialty" skills at
    ///             <see cref="MinSpecialtyLevel" />-<see cref="MaxSpecialtyLevel" />; every other skill is
    ///             <see cref="MinSkillLevel" />-<see cref="MaxNormalSkillLevel" />, skewed low (the lower of two
    ///             uniform draws). Most people are mediocre; a few are good at one or two things.
    ///         </item>
    ///         <item>
    ///             Attributes: <see cref="MinAttributeLevel" />-<see cref="MaxAttributeLevel" />, centred at 50
    ///             (the mean of two uniform draws), so nobody starts superhuman or crippled.
    ///         </item>
    ///         <item>
    ///             The bands meet at 40: the normal band stops at 39 and 40 belongs to the specialty band, so
    ///             "level &gt;= 40" unambiguously means "specialty" for callers and tests. A key the roll does not
    ///             draw (absent from <see cref="PersonStatKeys" />, or a spec with
    ///             <see cref="PersonStatSpec.Rolled" /> false) stays 0 until an override sets it.
    ///         </item>
    ///         <item>
    ///             The draw order is part of the contract: specialty picks first, then attributes and skills in
    ///             ascending key order. Appending a ROLLED key adds its draws after the existing ones, but the
    ///             specialty pick depends on the rolled skill count, so appending a rolled skill may re-pick
    ///             specialties. Skills are not saved, so a deliberate table change re-rolling people is allowed —
    ///             an accidental one is not.
    ///         </item>
    ///         <item>
    ///             A spec with <see cref="PersonStatSpec.Rolled" /> false is skipped before it could consume a
    ///             stream value and does not advance the skill ordinal, so appending one changes no existing level.
    ///         </item>
    ///     </list>
    /// </remarks>
    public static class PersonSkills
    {
        /// <summary>Lowest rolled attribute level.</summary>
        public const int MinAttributeLevel = 30;

        /// <summary>Highest rolled attribute level.</summary>
        public const int MaxAttributeLevel = 70;

        /// <summary>Lowest rolled level of a non-specialty skill.</summary>
        public const int MinSkillLevel = 1;

        /// <summary>Highest rolled level of a non-specialty skill; 40 is the specialty floor, so the bands never overlap.</summary>
        public const int MaxNormalSkillLevel = 39;

        /// <summary>Lowest rolled level of a specialty skill.</summary>
        public const int MinSpecialtyLevel = 40;

        /// <summary>Highest rolled level of a specialty skill.</summary>
        public const int MaxSpecialtyLevel = 90;

        /// <summary>Fewest specialties one person can have.</summary>
        public const int MinSpecialties = 1;

        /// <summary>Most specialties one person can have.</summary>
        public const int MaxSpecialties = 2;

        private static readonly int SkillCount = PersonStatKeys.CountRolled(PersonStatTier.Skill);

        /// <summary>
        ///     Roll one person's block: same (personId, worldSeed) always gives the same block, different persons
        ///     differ. A negative id (<c>PopulationIds.NoPerson</c> is -1) means "not from the population layer"
        ///     and returns an all-zero block — it never invents a person. Anonymous crowd fillers are rolled by the
        ///     caller from its own non-negative key (a per-spawn seed), not by passing -1 here.
        /// </summary>
        public static PersonSkillBlock Roll(int personId, int worldSeed)
        {
            return Roll(personId, worldSeed, null);
        }

        /// <summary>As <see cref="Roll(int, int)" />, then every key the overrides know replaces its rolled level.</summary>
        public static PersonSkillBlock Roll(int personId, int worldSeed, IPersonSkillOverrides overrides)
        {
            if (personId < 0) return default;

            var state = PersonSeed.Of(worldSeed, personId);
            var specialtyCount = MinSpecialties +
                (int)(Next(ref state) % (ulong)(MaxSpecialties - MinSpecialties + 1));
            var firstSpecialty = PickSkillOrdinal(ref state, -1);
            var secondSpecialty = specialtyCount > 1 ? PickSkillOrdinal(ref state, firstSpecialty) : -1;

            var block = BuildBlock(ref state, firstSpecialty, secondSpecialty);
            return overrides == null ? block : ApplyOverrides(block, personId, overrides);
        }

        private static PersonSkillBlock BuildBlock(ref ulong state, int firstSpecialty, int secondSpecialty)
        {
            var block = default(PersonSkillBlock);
            var skillOrdinal = 0;
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (!spec.Rolled) continue;

                if (spec.Tier == PersonStatTier.Attribute)
                {
                    block = block.WithLevel(spec.Key, RollAttribute(ref state));
                    continue;
                }

                var isSpecialty = skillOrdinal == firstSpecialty || skillOrdinal == secondSpecialty;
                block = block.WithLevel(spec.Key,
                    isSpecialty ? RollSpecialty(ref state) : RollNormalSkill(ref state));
                skillOrdinal++;
            }

            return block;
        }

        /// <summary>Uniform ordinal in [0, SkillCount), skipping <paramref name="avoid" /> when it is not negative.</summary>
        private static int PickSkillOrdinal(ref ulong state, int avoid)
        {
            if (SkillCount <= 1) return 0;
            if (avoid < 0) return (int)(Next(ref state) % (ulong)SkillCount);

            var pick = (int)(Next(ref state) % (ulong)(SkillCount - 1));
            return pick >= avoid ? pick + 1 : pick;
        }

        /// <summary>30..70, triangular around 50 (mean of two uniform draws), so the edges are rare.</summary>
        private static int RollAttribute(ref ulong state)
        {
            var span = (ulong)(MaxAttributeLevel - MinAttributeLevel + 1);
            var low = (int)(Next(ref state) % span);
            var high = (int)(Next(ref state) % span);
            return MinAttributeLevel + (low + high) / 2;
        }

        /// <summary>1..39, skewed low: the lower of two uniform draws.</summary>
        private static int RollNormalSkill(ref ulong state)
        {
            var span = (ulong)(MaxNormalSkillLevel - MinSkillLevel + 1);
            var low = (int)(Next(ref state) % span);
            var high = (int)(Next(ref state) % span);
            return MinSkillLevel + (low < high ? low : high);
        }

        /// <summary>40..90, uniform.</summary>
        private static int RollSpecialty(ref ulong state)
        {
            var span = (ulong)(MaxSpecialtyLevel - MinSpecialtyLevel + 1);
            return MinSpecialtyLevel + (int)(Next(ref state) % span);
        }

        private static PersonSkillBlock ApplyOverrides(
            PersonSkillBlock block, int personId, IPersonSkillOverrides overrides)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var key = PersonStatKeys.Spec(i).Key;
                if (overrides.TryGetLevel(personId, key, out var level)) block = block.WithLevel(key, level);
            }

            return block;
        }

        /// <summary>
        ///     splitmix64 step — the same stream as <c>DeterministicRng</c>, but a <c>ref</c> state so the roll needs
        ///     no object and therefore no allocation.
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
