// PersonBackgrounds.cs
// Scope: the occupation-to-background mapping and the per-background primary/secondary skill table
// (PLAN.md §9). Unity-free; it uses the int key numbers and PersonStatKeys constants because
// Zombera.Core cannot see UnitStatKey or UnitStatCatalog.

using System;
using System.Collections.Generic;

namespace Zombera.Core.Population
{
    /// <summary>
    ///     Maps an <see cref="OccupationInfo.Name" /> onto a <see cref="PersonBackground" /> and resolves
    ///     that background's skill row against the ids that have actually landed.
    /// </summary>
    /// <remarks>
    ///     A row names a target key plus a fallback used while the target is not landed
    ///     (<see cref="NotYetLandedKeys" />). The fallback is what keeps a specialist skilled today instead
    ///     of silently sitting at level 1 for a skill whose gameplay does not exist yet.
    /// </remarks>
    public static class PersonBackgrounds
    {
        // Landed with Vehicle Driving (Electrician, Smithing); the rows target them directly.
        private const int ElectricianSkillKey = 24;
        private const int SmithingSkillKey = 25;
        // Ids claimed in the skill registry but with no UnitStatKey / UnitStatCatalog row yet.
        private const int CarpentrySkillKey = 39;
        private const int GunsmithingSkillKey = 43;
        private const int ChemistrySkillKey = 46;

        private static readonly int[] UnlandedKeySet =
        {
            CarpentrySkillKey,
            GunsmithingSkillKey,
            ChemistrySkillKey
        };

        private static readonly SkillRow[] Rows =
        {
            new SkillRow(PersonBackground.None, -1, -1, -1, -1),
            new SkillRow(PersonBackground.Veteran, PersonStatKeys.Shooting, -1, PersonStatKeys.Melee, -1),
            new SkillRow(PersonBackground.Police, PersonStatKeys.Shooting, -1, PersonStatKeys.Melee, -1),
            new SkillRow(PersonBackground.Medic, PersonStatKeys.Medical, -1, -1, -1),
            new SkillRow(PersonBackground.Pharmacist, PersonStatKeys.Medical, -1, ChemistrySkillKey, -1),
            new SkillRow(PersonBackground.Builder, PersonStatKeys.Engineering, -1, CarpentrySkillKey, -1),
            new SkillRow(PersonBackground.Mechanic, PersonStatKeys.Mechanics, -1, PersonStatKeys.Driving, -1),
            new SkillRow(PersonBackground.Electrician, ElectricianSkillKey, PersonStatKeys.Mechanics,
                PersonStatKeys.Mechanics, -1),
            new SkillRow(PersonBackground.Welder, SmithingSkillKey, PersonStatKeys.Crafting,
                PersonStatKeys.Mechanics, -1),
            new SkillRow(PersonBackground.Machinist, PersonStatKeys.Crafting, -1, GunsmithingSkillKey, -1),
            new SkillRow(PersonBackground.Butcher, PersonStatKeys.Cooking, -1, -1, -1),
            new SkillRow(PersonBackground.Driver, PersonStatKeys.Driving, -1, -1, -1),
            new SkillRow(PersonBackground.Trader, PersonStatKeys.Negotiation, -1, -1, -1)
        };

        /// <summary>Keys claimed by the id registry but not yet trainable, so a row must use its fallback.</summary>
        public static IReadOnlyList<int> NotYetLandedKeys => UnlandedKeySet;

        /// <summary>
        ///     True when <paramref name="key" /> has a real <c>UnitStatKey</c> / catalog row. A row whose
        ///     target is not landed resolves through its fallback instead.
        /// </summary>
        public static bool IsLanded(int key)
        {
            for (var i = 0; i < UnlandedKeySet.Length; i++)
            {
                if (UnlandedKeySet[i] == key) return false;
            }

            return true;
        }

        /// <summary>
        ///     The occupation name from <c>OccupationCatalog</c> as a background. Ordinal and
        ///     case-insensitive; null, empty or unknown gives <see cref="PersonBackground.None" />.
        ///     This never returns <see cref="PersonBackground.Veteran" />.
        /// </summary>
        public static PersonBackground FromOccupation(string occupation)
        {
            if (string.IsNullOrEmpty(occupation)) return PersonBackground.None;

            switch (occupation.ToLowerInvariant())
            {
                case "officer": return PersonBackground.Police;
                case "nurse":
                case "paramedic": return PersonBackground.Medic;
                case "pharmacist": return PersonBackground.Pharmacist;
                case "labourer":
                case "hardware store owner": return PersonBackground.Builder;
                case "mechanic": return PersonBackground.Mechanic;
                case "electrician": return PersonBackground.Electrician;
                case "welder": return PersonBackground.Welder;
                case "machinist": return PersonBackground.Machinist;
                case "butcher": return PersonBackground.Butcher;
                case "driver": return PersonBackground.Driver;
                case "shopkeeper": return PersonBackground.Trader;
                default: return PersonBackground.None;
            }
        }

        /// <summary>
        ///     Resolves a background's primary and secondary skill key, applying each row's fallback when
        ///     its target has not landed. Returns false for <see cref="PersonBackground.None" />; a
        ///     secondary equal to the primary is dropped so one skill is never doubled.
        /// </summary>
        public static bool TryGetSkills(
            PersonBackground background, out int primaryKey, out int secondaryKey)
        {
            primaryKey = -1;
            secondaryKey = -1;
            if (!TryGetRow(background, out var row)) return false;

            primaryKey = Resolve(row.PrimaryKey, row.PrimaryFallback);
            if (primaryKey < 0) return false;

            secondaryKey = Resolve(row.SecondaryKey, row.SecondaryFallback);
            if (secondaryKey == primaryKey) secondaryKey = -1;
            return true;
        }

        private static int Resolve(int targetKey, int fallbackKey)
        {
            if (targetKey < 0) return -1;
            return IsLanded(targetKey) ? targetKey : fallbackKey;
        }

        private static bool TryGetRow(PersonBackground background, out SkillRow row)
        {
            for (var i = 0; i < Rows.Length; i++)
            {
                if (Rows[i].Background != background) continue;
                row = Rows[i];
                return true;
            }

            row = default;
            return false;
        }

        private readonly struct SkillRow
        {
            public SkillRow(PersonBackground background, int primaryKey, int primaryFallback,
                int secondaryKey, int secondaryFallback)
            {
                Background = background;
                PrimaryKey = primaryKey;
                PrimaryFallback = primaryFallback;
                SecondaryKey = secondaryKey;
                SecondaryFallback = secondaryFallback;
            }

            public PersonBackground Background { get; }
            public int PrimaryKey { get; }
            public int PrimaryFallback { get; }
            public int SecondaryKey { get; }
            public int SecondaryFallback { get; }
        }
    }
}
