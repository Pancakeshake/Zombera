using System;

namespace Zombera.Characters
{
    /// <summary>
    ///     The single source of truth for how the two player-facing tiers map onto the append-only
    ///     <see cref="UnitStatKey" /> storage keys, and the canonical iteration lists that replace
    ///     hand-written enum bounds.
    /// </summary>
    /// <remarks>
    ///     WHY THIS TYPE EXISTS.
    ///     <para>
    ///         <c>UnitStats.Utility.ClampSkillsToBounds</c> and
    ///         <c>UnitStats.Skills.ResetAllSkillsToLevelOne</c> both looped
    ///         <c>for (var i = 0; i &lt;= (int)UnitSkillType.Stealth; i++)</c> — using the last
    ///         member as a numeric upper bound. That silently stops covering the enum the moment a
    ///         member is appended after <c>Stealth</c>, and <c>ClampSkillsToBounds</c> runs in both
    ///         <c>Awake</c> and <c>OnValidate</c>. The canonical lists below are what those loops
    ///         iterate instead, so adding a stat cannot silently escape them.
    ///     </para>
    ///     <para>
    ///         The mapping methods are exhaustive for the named keys. The discard arms cover table rows
    ///         only, so a row needs no compiler warning; <c>UnitStatDefinitionTests</c> replaces that
    ///         warning for rows and fails when an enum member and the table drift apart.
    ///     </para>
    /// </remarks>
    public static partial class UnitStatCatalog
    {
        /// <summary>Number of members in <see cref="UnitAttributeType" />.</summary>
        public const int AttributeCount = 5;

        /// <summary>Number of named skills, keys up to 25. Table rows are added separately.</summary>
        /// <remarks>
        ///     A count of named members, NOT a usable upper bound: the skill enum has gaps (13/14 are
        ///     reserved for NPC Dialogue's Charm/Intimidation, 16 for Landscaping), so
        ///     <c>(UnitSkillType)SkillCount</c> is not a skill. Iterate <see cref="AllSkillTypes" /> instead,
        ///     never a numeric range.
        /// </remarks>
        public const int SkillCount = 17;

        /// <summary>
        ///     Every named trainable stat, in storage-key order. Excludes the retired
        ///     <see cref="UnitStatKey.Toughness" /> slot, which is reserved but no longer leveled.
        /// </summary>
        public static readonly UnitStatKey[] NamedTrainableStatKeys =
        {
            UnitStatKey.Strength,
            UnitStatKey.Shooting,
            UnitStatKey.Melee,
            UnitStatKey.Medical,
            UnitStatKey.Engineering,
            UnitStatKey.Constitution,
            UnitStatKey.Agility,
            UnitStatKey.Endurance,
            UnitStatKey.Scavenging,
            UnitStatKey.Stealth,
            UnitStatKey.Perception,
            UnitStatKey.Crafting,
            UnitStatKey.Cooking,
            UnitStatKey.Vigilance,
            UnitStatKey.Negotiation,
            UnitStatKey.Mechanics,
            UnitStatKey.Leadership,

            // Appended with the perception / stealth feature. Values 19/20 are reserved for NPC
            // Dialogue's Charm/Intimidation, so Thieving and Takedown are not adjacent here.
            // Driving (23) follows a reserved Landscaping slot (22); Electrician (24) and Smithing (25) follow it.
            UnitStatKey.Thieving,
            UnitStatKey.Takedown,
            UnitStatKey.Driving,
            UnitStatKey.Electrician,
            UnitStatKey.Smithing
        };

        /// <summary>
        ///     Every named trainable stat plus one key per table row. Cached and rebuilt when the table
        ///     changes, so it never depends on static-initialiser order across the partial files.
        /// </summary>
        public static UnitStatKey[] TrainableStatKeys
        {
            get
            {
                EnsureDefinitions();
                return _trainableStatKeys;
            }
        }

        /// <summary>All five attributes. Iterate this, never an enum bound.</summary>
        public static readonly UnitAttributeType[] AllAttributeTypes =
        {
            UnitAttributeType.Strength,
            UnitAttributeType.Agility,
            UnitAttributeType.Constitution,
            UnitAttributeType.Endurance,
            UnitAttributeType.Perception
        };

        /// <summary>All seventeen named skills. Table rows are added to the <see cref="AllSkillTypes" /> property.</summary>
        public static readonly UnitSkillType[] NamedSkillTypes =
        {
            UnitSkillType.Shooting,
            UnitSkillType.Melee,
            UnitSkillType.Medical,
            UnitSkillType.Engineering,
            UnitSkillType.Scavenging,
            UnitSkillType.Stealth,
            UnitSkillType.Crafting,
            UnitSkillType.Cooking,
            UnitSkillType.Vigilance,
            UnitSkillType.Negotiation,
            UnitSkillType.Mechanics,
            UnitSkillType.Leadership,
            UnitSkillType.Thieving,
            UnitSkillType.Takedown,
            UnitSkillType.Driving,
            UnitSkillType.Electrician,
            UnitSkillType.Smithing
        };

        /// <summary>All named skills plus one per table row, cached like <see cref="TrainableStatKeys" />.</summary>
        public static UnitSkillType[] AllSkillTypes
        {
            get
            {
                EnsureDefinitions();
                return _allSkillTypes;
            }
        }

        /// <summary>Maps a tier-1 attribute onto its stable storage key.</summary>
        public static UnitStatKey ToStatKey(this UnitAttributeType attribute)
        {
            return attribute switch
            {
                UnitAttributeType.Strength => UnitStatKey.Strength,
                UnitAttributeType.Agility => UnitStatKey.Agility,
                UnitAttributeType.Constitution => UnitStatKey.Constitution,
                UnitAttributeType.Endurance => UnitStatKey.Endurance,
                UnitAttributeType.Perception => UnitStatKey.Perception
            };
        }

        /// <summary>Maps a tier-2 skill onto its stable storage key.</summary>
        public static UnitStatKey ToStatKey(this UnitSkillType skill)
        {
            return skill switch
            {
                UnitSkillType.Shooting => UnitStatKey.Shooting,
                UnitSkillType.Melee => UnitStatKey.Melee,
                UnitSkillType.Medical => UnitStatKey.Medical,
                UnitSkillType.Engineering => UnitStatKey.Engineering,
                UnitSkillType.Scavenging => UnitStatKey.Scavenging,
                UnitSkillType.Stealth => UnitStatKey.Stealth,
                UnitSkillType.Crafting => UnitStatKey.Crafting,
                UnitSkillType.Cooking => UnitStatKey.Cooking,
                UnitSkillType.Vigilance => UnitStatKey.Vigilance,
                UnitSkillType.Negotiation => UnitStatKey.Negotiation,
                UnitSkillType.Mechanics => UnitStatKey.Mechanics,
                UnitSkillType.Leadership => UnitStatKey.Leadership,
                UnitSkillType.Thieving => UnitStatKey.Thieving,
                UnitSkillType.Takedown => UnitStatKey.Takedown,
                UnitSkillType.Driving => UnitStatKey.Driving,
                UnitSkillType.Electrician => UnitStatKey.Electrician,
                UnitSkillType.Smithing => UnitStatKey.Smithing,
                _ => ResolveTableSkillStatKey(skill)
            };
        }

        private static UnitStatKey ResolveTableSkillStatKey(UnitSkillType skill)
        {
            var key = (UnitStatKey)((int)skill + 6);
            if (TryGetDefinition(key, out _)) return key;

            throw new ArgumentOutOfRangeException(nameof(skill), skill, "No stat definition row exists for this skill.");
        }

        /// <summary>True when <paramref name="key" /> is one of the five tier-1 attributes.</summary>
        public static bool IsAttribute(UnitStatKey key)
        {
            return key is UnitStatKey.Strength
                or UnitStatKey.Agility
                or UnitStatKey.Constitution
                or UnitStatKey.Endurance
                or UnitStatKey.Perception;
        }

        /// <summary>True when <paramref name="key" /> is one of the seventeen tier-2 skills.</summary>
        public static bool IsSkill(UnitStatKey key)
        {
            // Goes through the switch table instead of "not an attribute and not Toughness": with
            // gaps in the enum (19/20 and 22 reserved), a cast of an undefined integer would otherwise
            // read as a skill.
            return TryGetSkill(key, out _);
        }

        /// <summary>
        ///     True when the key still holds a leveled value. <see cref="UnitStatKey.Toughness" /> is
        ///     the one retired slot: its value is derived at read time, never trained.
        /// </summary>
        /// <remarks>
        ///     Expressed as "belongs to a tier" rather than "is not Toughness", so a cast of one of
        ///     the reserved gap values (19/20 and 22) is rejected here instead of reaching a level switch
        ///     that would throw.
        /// </remarks>
        public static bool IsTrainable(UnitStatKey key)
        {
            return IsAttribute(key) || TryGetSkill(key, out _);
        }

        public static bool TryGetAttribute(UnitStatKey key, out UnitAttributeType attribute)
        {
            switch (key)
            {
                case UnitStatKey.Strength: attribute = UnitAttributeType.Strength; return true;
                case UnitStatKey.Agility: attribute = UnitAttributeType.Agility; return true;
                case UnitStatKey.Constitution: attribute = UnitAttributeType.Constitution; return true;
                case UnitStatKey.Endurance: attribute = UnitAttributeType.Endurance; return true;
                case UnitStatKey.Perception: attribute = UnitAttributeType.Perception; return true;
                default: attribute = default; return false;
            }
        }

        public static bool TryGetSkill(UnitStatKey key, out UnitSkillType skill)
        {
            switch (key)
            {
                case UnitStatKey.Shooting: skill = UnitSkillType.Shooting; return true;
                case UnitStatKey.Melee: skill = UnitSkillType.Melee; return true;
                case UnitStatKey.Medical: skill = UnitSkillType.Medical; return true;
                case UnitStatKey.Engineering: skill = UnitSkillType.Engineering; return true;
                case UnitStatKey.Scavenging: skill = UnitSkillType.Scavenging; return true;
                case UnitStatKey.Stealth: skill = UnitSkillType.Stealth; return true;
                case UnitStatKey.Crafting: skill = UnitSkillType.Crafting; return true;
                case UnitStatKey.Cooking: skill = UnitSkillType.Cooking; return true;
                case UnitStatKey.Vigilance: skill = UnitSkillType.Vigilance; return true;
                case UnitStatKey.Negotiation: skill = UnitSkillType.Negotiation; return true;
                case UnitStatKey.Mechanics: skill = UnitSkillType.Mechanics; return true;
                case UnitStatKey.Leadership: skill = UnitSkillType.Leadership; return true;
                case UnitStatKey.Thieving: skill = UnitSkillType.Thieving; return true;
                case UnitStatKey.Takedown: skill = UnitSkillType.Takedown; return true;
                case UnitStatKey.Driving: skill = UnitSkillType.Driving; return true;
                case UnitStatKey.Electrician: skill = UnitSkillType.Electrician; return true;
                case UnitStatKey.Smithing: skill = UnitSkillType.Smithing; return true;
                default:
                    if (TryGetDefinition(key, out var definition))
                    {
                        skill = definition.Skill;
                        return true;
                    }

                    skill = default;
                    return false;
            }
        }

        /// <summary>
        ///     Resolves the display name for a storage key, including the retired Toughness slot which
        ///     no longer belongs to either tier.
        /// </summary>
        public static string GetDisplayName(UnitStatKey key)
        {
            return TryGetDefinition(key, out var definition) ? definition.Name : key.ToString();
        }

        /// <summary>
        ///     The section a stat belongs to on any stats surface.
        /// </summary>
        /// <remarks>
        ///     Category names, not an enum, because they are rendered directly as group headers and the
        ///     grouping is presentational. First-encounter order is the display order, so the tier the
        ///     split exists to express ("Attributes" before any "Skills —" group) is expressed here
        ///     rather than in each panel.
        /// </remarks>
        public static string GetCategory(UnitStatKey key)
        {
            return key switch
            {
                UnitStatKey.Strength => AttributesCategory,
                UnitStatKey.Agility => AttributesCategory,
                UnitStatKey.Constitution => AttributesCategory,
                UnitStatKey.Endurance => AttributesCategory,
                UnitStatKey.Perception => AttributesCategory,

                UnitStatKey.Shooting => CombatCategory,
                UnitStatKey.Melee => CombatCategory,
                UnitStatKey.Vigilance => CombatCategory,
                UnitStatKey.Takedown => CombatCategory,

                UnitStatKey.Medical => SupportCategory,
                UnitStatKey.Cooking => SupportCategory,

                UnitStatKey.Engineering => ProductionCategory,
                UnitStatKey.Crafting => ProductionCategory,
                UnitStatKey.Mechanics => ProductionCategory,

                UnitStatKey.Scavenging => FieldCategory,
                UnitStatKey.Stealth => FieldCategory,
                UnitStatKey.Thieving => FieldCategory,
                UnitStatKey.Driving => FieldCategory,
                UnitStatKey.Electrician => FieldCategory,
                UnitStatKey.Smithing => ProductionCategory,
                UnitStatKey.Negotiation => FieldCategory,
                UnitStatKey.Leadership => FieldCategory,

                UnitStatKey.Toughness => DerivedCategory,
                _ => RequireDefinition(key).Category
            };
        }

        public const string AttributesCategory = "Attributes";
        public const string CombatCategory = "Skills — Combat";
        public const string SupportCategory = "Skills — Support";
        public const string ProductionCategory = "Skills — Production";
        public const string FieldCategory = "Skills — Field";
        public const string DerivedCategory = "Derived";

        /// <summary>
        ///     One-line description of what a stat is for. Shared by every stats surface so the wording
        ///     cannot drift between them.
        /// </summary>
        public static string GetBlurb(UnitStatKey key)
        {
            return key switch
            {
                UnitStatKey.Strength => "Carry capacity, melee force and heavy-weapon handling.",
                UnitStatKey.Agility => "Move speed and evasion.",
                UnitStatKey.Constitution => "Max health, resilience and recovery.",
                UnitStatKey.Endurance => "Stamina pool, regen and how long work can continue.",
                UnitStatKey.Perception => "How early threats and opportunities are noticed.",

                UnitStatKey.Shooting => "Ranged damage, range and hit chance.",
                UnitStatKey.Melee => "Close-quarters damage, speed and knockback.",
                UnitStatKey.Vigilance => "Watch duty — how far out a sentry acquires a threat.",
                UnitStatKey.Takedown => "Silent kills and knockouts from behind.",

                UnitStatKey.Medical => "Healing output and stabilisation.",
                UnitStatKey.Cooking => "Nutrition and food safety.",

                UnitStatKey.Engineering => "Construction speed for structures.",
                UnitStatKey.Crafting => "Speed and quality of items made at a station.",
                UnitStatKey.Mechanics => "Repair of vehicles, generators and turrets.",

                UnitStatKey.Scavenging => "Loot yield from containers.",
                UnitStatKey.Stealth => "Noise, posture and detection radius.",
                UnitStatKey.Thieving => "Pickpocket and theft success.",
                UnitStatKey.Driving => "Handling, top speed and crash damage behind the wheel.",
                UnitStatKey.Electrician => "Hotwiring only: hotwire time and alarm chance.",
                UnitStatKey.Smithing => "Car armour only: forging armour plates for cars.",
                UnitStatKey.Negotiation => "Faction standing gained and trade prices.",
                UnitStatKey.Leadership => "Squad capacity and command aura.",

                UnitStatKey.Toughness => "Incoming damage reduction. Derived, not trained.",
                _ => RequireDefinition(key).Blurb
            };
        }

        /// <summary>How the stat is trained. Named text stays on the HUD; table rows read their own row.</summary>
        public static string GetHowToLevel(UnitStatKey key)
        {
            return RequireDefinition(key).HowToLevel;
        }

        /// <summary>
        ///     Parses a stat from its name, for the string-keyed recipe gate
        ///     (<c>CraftingRecipe.requiredSkillType</c>).
        /// </summary>
        /// <remarks>
        ///     Recipes reference stats by name in content. Both existing parse sites
        ///     (<c>CraftingService</c> and <c>CraftingRecipeRegistry</c>) currently fail in
        ///     <i>opposite</i> directions on an unparseable name — one skips the gate so the recipe
        ///     becomes craftable by anyone, the other hides the recipe entirely. Routing both through
        ///     one method with one documented failure mode is the fix; returning false here means
        ///     "the content is wrong", and both callers must treat that the same way.
        /// </remarks>
        public static bool TryParseStatKey(string statName, out UnitStatKey key)
        {
            key = default;
            if (string.IsNullOrWhiteSpace(statName)) return false;

            return Enum.TryParse(statName.Trim(), true, out key) && IsTrainable(key);
        }
    }
}
