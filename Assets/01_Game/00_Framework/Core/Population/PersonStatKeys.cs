// PersonStatKeys.cs
// Scope: the ONE table of stat keys a person's roll may touch, plus the int key constants that mirror UnitStatKey.
// Unity-free and dependency-free (Zombera.Core references nothing) so popsim2d, the offline labs and the EditMode
// tests link this file unchanged.
//
// WHY INT CONSTANTS INSTEAD OF THE ENUMS: UnitStatKey / UnitAttributeType / UnitSkillType live in
// Assets/01_Game/03_Characters/Stats/UnitStatTypes.cs, which compiles into Zombera.Gameplay. A reference from
// Zombera.Core to Zombera.Gameplay would be new and backwards (Zombera.World already references both), so the
// values are mirrored here, in one table, and PersonStatKeysTests (Assets/Tests/EditMode/Population) asserts the
// table still matches those three enums. Keys are append-only, exactly like UnitStatKey.

namespace Zombera.Core.Population
{
    /// <summary>Which tier a rollable stat belongs to. Only the distribution differs; the storage is one block.</summary>
    public enum PersonStatTier
    {
        /// <summary>Innate capability, rolled mid-range.</summary>
        Attribute = 0,

        /// <summary>Learned competence, rolled low with one or two specialties.</summary>
        Skill = 1
    }

    /// <summary>One stat in the table: its append-only key, its tier, and the <c>UnitStatKey</c> member name.</summary>
    public readonly struct PersonStatSpec
    {
        /// <summary>Rolled spec (the default): <see cref="PersonSkills.Roll" /> draws this key.</summary>
        public PersonStatSpec(int key, PersonStatTier tier, string name)
            : this(key, tier, name, true)
        {
        }

        public PersonStatSpec(int key, PersonStatTier tier, string name, bool rolled)
        {
            Key = key;
            Tier = tier;
            Name = name;
            Rolled = rolled;
        }

        /// <summary>Value in the <c>UnitStatKey</c> domain; also the index into <see cref="PersonSkillBlock" />.</summary>
        public int Key { get; }

        /// <summary>Attribute or skill.</summary>
        public PersonStatTier Tier { get; }

        /// <summary><c>UnitStatKey</c> member name, for diagnostics and the enum-drift test.</summary>
        public string Name { get; }

        /// <summary>
        ///     False for a stat that is in the table (and can be set by an override) but is never drawn by
        ///     <see cref="PersonSkills.Roll" />: the roll consumes no stream value for it and the block keeps its
        ///     default level. Driving, Electrician and Smithing are player-trained, so NPCs start without them.
        /// </summary>
        public bool Rolled { get; }
    }

    /// <summary>
    ///     Every stat key a person's block can carry, in ascending key order. A spec's
    ///     <see cref="PersonStatSpec.Rolled" /> flag says whether <see cref="PersonSkills.Roll" /> draws it.
    ///     <see cref="PersonSkillBlock" /> has <see cref="SlotCount" /> slots (64) so keys appended after
    ///     <see cref="MaxKey" /> need no storage change; only a key above the slot count would.
    /// </summary>
    public static class PersonStatKeys
    {
        // ── Mirrored from UnitStatKey (Assets/01_Game/03_Characters/Stats/UnitStatTypes.cs:27-69).
        //    Values 0-10 are load-bearing (already in AttributeConfiguration assets and saves).
        //    Tier mapping mirrors UnitAttributeType (:79-91) and UnitSkillType (:101-142). ────────────────

        public const int Strength = 0;
        public const int Shooting = 1;
        public const int Melee = 2;
        public const int Medical = 3;
        public const int Engineering = 4;

        /// <summary>UnitStatKey.Toughness (5) is a RETIRED slot: reserved in the enum, never rolled here.</summary>
        public const int Toughness = 5;

        public const int Constitution = 6;
        public const int Agility = 7;
        public const int Endurance = 8;
        public const int Scavenging = 9;
        public const int Stealth = 10;
        public const int Perception = 11;
        public const int Crafting = 12;
        public const int Cooking = 13;
        public const int Vigilance = 14;
        public const int Negotiation = 15;
        public const int Mechanics = 16;
        public const int Leadership = 17;

        // ── Coming skills, agreed with the Stealth Perception and NPC Dialogue chats. UnitSkillType values
        //    12-15 and UnitStatKey values 18-21, appended after Leadership (17). Takedown is provisional. ─────

        public const int Thieving = 18;
        public const int Charm = 19;
        public const int Intimidation = 20;
        public const int Takedown = 21;

        // Claimed by Vehicle Driving in skill-ids.md; 22 is reserved for Landscaping.
        public const int Driving = 23;

        // Appended after Driving. Both are player-trained, so the NPC roll skips them.
        public const int Electrician = 24;
        public const int Smithing = 25;

        /// <summary>Last id claimed by the skill id registry.</summary>
        public const int LastClaimedKey = 56;

        /// <summary>Largest key in the table. 0 = "not a rollable key" once a key is above it.</summary>
        public const int MaxKey = LastClaimedKey;

        /// <summary>Slots in one <see cref="PersonSkillBlock" /> — 64 keys of 8 bits, i.e. 64 bytes.</summary>
        public const int SlotCount = 64;

        /// <summary>Highest level a slot can carry (one byte per slot, so 100 fits with room to spare).</summary>
        public const int MaxLevel = 100;

        private static readonly PersonStatSpec[] Specs =
        {
            new PersonStatSpec(Strength, PersonStatTier.Attribute, "Strength"),
            new PersonStatSpec(Shooting, PersonStatTier.Skill, "Shooting"),
            new PersonStatSpec(Melee, PersonStatTier.Skill, "Melee"),
            new PersonStatSpec(Medical, PersonStatTier.Skill, "Medical"),
            new PersonStatSpec(Engineering, PersonStatTier.Skill, "Engineering"),
            new PersonStatSpec(Constitution, PersonStatTier.Attribute, "Constitution"),
            new PersonStatSpec(Agility, PersonStatTier.Attribute, "Agility"),
            new PersonStatSpec(Endurance, PersonStatTier.Attribute, "Endurance"),
            new PersonStatSpec(Scavenging, PersonStatTier.Skill, "Scavenging"),
            new PersonStatSpec(Stealth, PersonStatTier.Skill, "Stealth"),
            new PersonStatSpec(Perception, PersonStatTier.Attribute, "Perception"),
            new PersonStatSpec(Crafting, PersonStatTier.Skill, "Crafting"),
            new PersonStatSpec(Cooking, PersonStatTier.Skill, "Cooking"),
            new PersonStatSpec(Vigilance, PersonStatTier.Skill, "Vigilance"),
            new PersonStatSpec(Negotiation, PersonStatTier.Skill, "Negotiation"),
            new PersonStatSpec(Mechanics, PersonStatTier.Skill, "Mechanics"),
            new PersonStatSpec(Leadership, PersonStatTier.Skill, "Leadership"),
            new PersonStatSpec(Thieving, PersonStatTier.Skill, "Thieving"),
            new PersonStatSpec(Charm, PersonStatTier.Skill, "Charm"),
            new PersonStatSpec(Intimidation, PersonStatTier.Skill, "Intimidation"),
            new PersonStatSpec(Takedown, PersonStatTier.Skill, "Takedown"),
            new PersonStatSpec(Driving, PersonStatTier.Skill, "Driving", rolled: false),
            new PersonStatSpec(Electrician, PersonStatTier.Skill, "Electrician", rolled: false),
            new PersonStatSpec(Smithing, PersonStatTier.Skill, "Smithing", rolled: false),

            // Claimed ids 26-56 stay out of UnitStatKey until their gameplay lands, but the block
            // reserves a slot for each now so a person can carry it without a storage change.
            // 22 is deliberately absent: Landscaping has it reserved.
            new PersonStatSpec(26, PersonStatTier.Skill, "Pistols", rolled: false),
            new PersonStatSpec(27, PersonStatTier.Skill, "Rifles", rolled: false),
            new PersonStatSpec(28, PersonStatTier.Skill, "Shotguns", rolled: false),
            new PersonStatSpec(29, PersonStatTier.Skill, "Blades", rolled: false),
            new PersonStatSpec(30, PersonStatTier.Skill, "Blunt", rolled: false),
            new PersonStatSpec(31, PersonStatTier.Skill, "Polearms", rolled: false),
            new PersonStatSpec(32, PersonStatTier.Skill, "Unarmed", rolled: false),
            new PersonStatSpec(33, PersonStatTier.Skill, "Archery", rolled: false),
            new PersonStatSpec(34, PersonStatTier.Skill, "Throwing", rolled: false),
            new PersonStatSpec(35, PersonStatTier.Skill, "ShieldUse", rolled: false),
            new PersonStatSpec(36, PersonStatTier.Skill, "DualWielding", rolled: false),
            new PersonStatSpec(37, PersonStatTier.Skill, "Riding", rolled: false),
            new PersonStatSpec(38, PersonStatTier.Skill, "Explosives", rolled: false),
            new PersonStatSpec(39, PersonStatTier.Skill, "Carpentry", rolled: false),
            new PersonStatSpec(40, PersonStatTier.Skill, "Masonry", rolled: false),
            new PersonStatSpec(41, PersonStatTier.Skill, "Weaponsmithing", rolled: false),
            new PersonStatSpec(42, PersonStatTier.Skill, "Armoursmithing", rolled: false),
            new PersonStatSpec(43, PersonStatTier.Skill, "Gunsmithing", rolled: false),
            new PersonStatSpec(44, PersonStatTier.Skill, "Tailoring", rolled: false),
            new PersonStatSpec(45, PersonStatTier.Skill, "Leatherworking", rolled: false),
            new PersonStatSpec(46, PersonStatTier.Skill, "Chemistry", rolled: false),
            new PersonStatSpec(47, PersonStatTier.Skill, "Farming", rolled: false),
            new PersonStatSpec(48, PersonStatTier.Skill, "Hunting", rolled: false),
            new PersonStatSpec(49, PersonStatTier.Skill, "Fishing", rolled: false),
            new PersonStatSpec(50, PersonStatTier.Skill, "Woodcutting", rolled: false),
            new PersonStatSpec(51, PersonStatTier.Skill, "Mining", rolled: false),
            new PersonStatSpec(52, PersonStatTier.Skill, "Taming", rolled: false),
            new PersonStatSpec(53, PersonStatTier.Skill, "Swimming", rolled: false),
            new PersonStatSpec(54, PersonStatTier.Skill, "Lockpicking", rolled: false),
            new PersonStatSpec(55, PersonStatTier.Skill, "Disguise", rolled: false),
            new PersonStatSpec(56, PersonStatTier.Skill, "Music", rolled: false)
        };

        /// <summary>Number of keys in the table, rolled or not.</summary>
        public static int Count => Specs.Length;

        /// <summary>Number of keys in one tier, rolled or not. For the specialty rule use <see cref="CountRolled" />.</summary>
        public static int CountOf(PersonStatTier tier)
        {
            var count = 0;
            for (var i = 0; i < Specs.Length; i++)
            {
                if (Specs[i].Tier == tier) count++;
            }

            return count;
        }

        /// <summary>Number of keys in one tier that <see cref="PersonSkills.Roll" /> actually draws (16 skills today).</summary>
        public static int CountRolled(PersonStatTier tier)
        {
            var count = 0;
            for (var i = 0; i < Specs.Length; i++)
            {
                if (Specs[i].Tier == tier && Specs[i].Rolled) count++;
            }

            return count;
        }

        /// <summary>Table entry at <paramref name="index" />, or a default spec for an out-of-range index.</summary>
        public static PersonStatSpec Spec(int index)
        {
            return index >= 0 && index < Specs.Length ? Specs[index] : default;
        }

        /// <summary>Looks a key up; false when the table does not roll it (Toughness, a negative, or a future key).</summary>
        public static bool TryGetSpec(int key, out PersonStatSpec spec)
        {
            for (var i = 0; i < Specs.Length; i++)
            {
                if (Specs[i].Key != key) continue;
                spec = Specs[i];
                return true;
            }

            spec = default;
            return false;
        }

        /// <summary>
        ///     True when <paramref name="key" /> is drawn by <see cref="PersonSkills.Roll" /> (and therefore non-zero).
        ///     A non-rolled table key such as Driving returns false; an override can still set it.
        /// </summary>
        public static bool IsRollable(int key)
        {
            return TryGetSpec(key, out var spec) && spec.Rolled;
        }
    }
}
