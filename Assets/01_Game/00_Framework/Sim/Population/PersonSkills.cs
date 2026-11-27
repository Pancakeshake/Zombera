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
    ///     DISTRIBUTION RULE (PLAN.md §9, Q12 answered).
    ///     <list type="bullet">
    ///         <item>
    ///             Attributes: <see cref="MinAttributeLevel" />-<see cref="MaxAttributeLevel" /> (1-10), the lower
    ///             of two uniform draws, so most people sit low and a 10 is rare.
    ///         </item>
    ///         <item>
    ///             Skills: every rolled skill is <see cref="MinSkillLevel" /> (1). Only a specialist — a veteran,
    ///             or a trade background that passes the 1-in-3 gate — gets skills above 1: its background's
    ///             primary at <see cref="MinSpecialistPrimaryLevel" />-<see cref="MaxSpecialtyLevel" /> (the lower
    ///             of two uniform draws) and an optional secondary at <c>max(1, primary / 2)</c>.
    ///         </item>
    ///         <item>
    ///             The main stream (<see cref="PersonSeed.Of" />) draws ONLY the attributes, in ascending key
    ///             order. Skills consume no stream value at all, so appending a skill row cannot move an
    ///             attribute; appending a non-rolled row consumes nothing either.
    ///         </item>
    ///         <item>
    ///             The specialist decision is on a SEPARATE stream (<see cref="PersonSeed.Of" /> XOR
    ///             <see cref="SpecialistSalt" />). Its fixed order is: the veteran draw (always consumed), the
    ///             trade gate (always consumed), the primary's two draws, then the secondary derived from the
    ///             primary with no draw.
    ///         </item>
    ///     </list>
    /// </remarks>
    public static class PersonSkills
    {
        /// <summary>Lowest rolled attribute level.</summary>
        public const int MinAttributeLevel = 1;

        /// <summary>Highest rolled attribute level.</summary>
        public const int MaxAttributeLevel = 10;

        /// <summary>Lowest rolled level of a non-specialist skill.</summary>
        public const int MinSkillLevel = 1;

        /// <summary>Lowest primary level a specialist can roll.</summary>
        public const int MinSpecialistPrimaryLevel = 10;

        /// <summary>Highest level any skill can reach, specialist and override included.</summary>
        public const int MaxSpecialtyLevel = 50;

        private const int VeteranMinAge = 25;
        private const int VeteranMaxAge = 60;
        private const ulong VeteranPercent = 4UL;
        private const ulong TradeGateDivisor = 3UL;

        /// <summary>Distinguishes the specialist stream from the attribute stream. Fixed and odd.</summary>
        private const ulong SpecialistSalt = 0xD1B54A32D192ED03UL;

        /// <summary>
        ///     Roll one person's block: same (personId, worldSeed) always gives the same block, different persons
        ///     differ. Attributes roll 1-10; every skill is <see cref="MinSkillLevel" /> and no veteran is
        ///     possible because this overload has no age. Use the background overload for veterans.
        /// </summary>
        /// <remarks>
        ///     A negative id (<c>PopulationIds.NoPerson</c> is -1) means "not from the population layer" and
        ///     returns an all-zero block — it never invents a person. Anonymous crowd fillers are rolled by the
        ///     caller from its own non-negative key (a per-spawn seed), not by passing -1 here.
        /// </remarks>
        public static PersonSkillBlock Roll(int personId, int worldSeed)
        {
            return Roll(personId, worldSeed, null);
        }

        /// <summary>As <see cref="Roll(int, int)" />, then every key the overrides know replaces its rolled level.</summary>
        public static PersonSkillBlock Roll(int personId, int worldSeed, IPersonSkillOverrides overrides)
        {
            if (personId < 0) return default;

            var state = PersonSeed.Of(worldSeed, personId);
            var block = BuildAttributeBlock(ref state);
            return overrides == null ? block : ApplyOverrides(block, personId, overrides);
        }

        /// <summary>
        ///     As <see cref="Roll(int, int)" /> plus the §9 specialist roll. Veterans need this overload because
        ///     the 25-60 age gate cannot be evaluated without an age.
        /// </summary>
        /// <param name="background">The trade from <see cref="PersonBackgrounds.FromOccupation" />.</param>
        /// <param name="age">Person's age; only the veteran draw uses it.</param>
        public static PersonSkillBlock Roll(
            int personId, int worldSeed, PersonBackground background, int age,
            IPersonSkillOverrides overrides = null)
        {
            if (personId < 0) return default;

            var state = PersonSeed.Of(worldSeed, personId);
            var block = BuildAttributeBlock(ref state);
            block = ApplySpecialistRoll(block, personId, worldSeed, background, age);
            return overrides == null ? block : ApplyOverrides(block, personId, overrides);
        }

        /// <summary>Attributes drawn in ascending key order; every rolled skill starts at 1 and consumes nothing.</summary>
        private static PersonSkillBlock BuildAttributeBlock(ref ulong state)
        {
            var block = default(PersonSkillBlock);
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (!spec.Rolled) continue;

                block = spec.Tier == PersonStatTier.Attribute
                    ? block.WithLevel(spec.Key, RollAttribute(ref state))
                    : block.WithLevel(spec.Key, MinSkillLevel);
            }

            return block;
        }

        /// <summary>
        ///     The separate specialist stream, in its fixed order of two always-consumed gates, then the
        ///     primary's two draws and a derived secondary with no draw.
        /// </summary>
        private static PersonSkillBlock ApplySpecialistRoll(
            PersonSkillBlock block, int personId, int worldSeed, PersonBackground background, int age)
        {
            var state = PersonSeed.Of(worldSeed, personId) ^ SpecialistSalt;
            var veteranDraw = Next(ref state);
            var tradeDraw = Next(ref state);

            var isVeteran = age >= VeteranMinAge && age <= VeteranMaxAge && veteranDraw % 100UL < VeteranPercent;
            var isSpecialist = isVeteran ||
                (background != PersonBackground.None && tradeDraw % TradeGateDivisor == 0UL);
            if (!isSpecialist) return block;

            var row = isVeteran ? PersonBackground.Veteran : background;
            if (!PersonBackgrounds.TryGetSkills(row, out var primaryKey, out var secondaryKey)) return block;

            var primary = RollSpecialistPrimary(ref state);
            block = block.WithLevel(primaryKey, primary);
            if (secondaryKey >= 0) block = block.WithLevel(secondaryKey, primary / 2 < 1 ? 1 : primary / 2);
            return block;
        }

        /// <summary>1..10, the lower of two uniform draws (mean about 3.9; a 10 is 1% of rolls).</summary>
        private static int RollAttribute(ref ulong state)
        {
            var span = (ulong)(MaxAttributeLevel - MinAttributeLevel + 1);
            var low = (int)(Next(ref state) % span);
            var high = (int)(Next(ref state) % span);
            return MinAttributeLevel + (low < high ? low : high);
        }

        /// <summary>10..50, the lower of two uniform draws (mean about 24).</summary>
        private static int RollSpecialistPrimary(ref ulong state)
        {
            var span = (ulong)(MaxSpecialtyLevel - MinSpecialistPrimaryLevel + 1);
            var low = MinSpecialistPrimaryLevel + (int)(Next(ref state) % span);
            var high = MinSpecialistPrimaryLevel + (int)(Next(ref state) % span);
            return low < high ? low : high;
        }

        private static PersonSkillBlock ApplyOverrides(
            PersonSkillBlock block, int personId, IPersonSkillOverrides overrides)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (!overrides.TryGetLevel(personId, spec.Key, out var level)) continue;

                // PLAN.md §9: no recruit roll or override exceeds 50 in a skill.
                if (spec.Tier == PersonStatTier.Skill && level > MaxSpecialtyLevel) level = MaxSpecialtyLevel;
                block = block.WithLevel(spec.Key, level);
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
