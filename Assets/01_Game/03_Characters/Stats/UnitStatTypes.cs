namespace Zombera.Characters
{
    /// <summary>
    ///     Stable persistence key for every trainable character stat.
    /// </summary>
    /// <remarks>
    ///     WHY THIS TYPE EXISTS, SEPARATE FROM THE TWO TIERS BELOW.
    ///     <para>
    ///         <see cref="UnitAttributeType" /> and <see cref="UnitSkillType" /> are the two
    ///         player-facing tiers: attributes are trained by living, skills are trained by doing a
    ///         job. Neither of them is a safe thing to persist, because they are the tiers most
    ///         likely to be re-ordered or re-cut as the design moves, and
    ///         <c>AttributeConfiguration.skillProgression[].skillType</c> is serialized as an
    ///         <b>integer</b> in a <c>.asset</c> file.
    ///     </para>
    ///     <para>
    ///         This enum is the append-only contract instead. Members 0-10 are the original flat
    ///         skill list in its original order, so every entry already authored in an
    ///         <c>AttributeConfiguration</c> asset still resolves to the stat it was written for.
    ///         New stats are added at the END, never inserted.
    ///     </para>
    ///     <para>
    ///         <b>Never reorder, never remove, never renumber.</b> Adding a member is safe.
    ///         Reusing a retired slot for a different meaning is not.
    ///     </para>
    /// </remarks>
    public enum UnitStatKey
    {
        // ── Original flat skill list. Values 0-10 are load-bearing: they are what is already
        //    written into AttributeConfiguration assets and into existing saves. ──────────────

        Strength = 0,
        Shooting = 1,
        Melee = 2,
        Medical = 3,
        Engineering = 4,

        /// <summary>
        ///     RETIRED as a trainable stat. Kept in place so values 6-10 do not shift.
        /// </summary>
        /// <remarks>
        ///     Toughness was "damage reduction %, plus a slight max HP bonus, XP from taking
        ///     damage", which meant being shot made you tougher. That is backwards: nobody
        ///     practises being tough. Damage reduction is now derived from Constitution plus
        ///     armour (see <c>UnitStats.Effects.GetToughnessDamageReduction</c>).
        ///     <para>
        ///         The slot is reserved rather than deleted. Deleting it would renumber
        ///         Constitution through Stealth and silently re-point every already-authored
        ///         progression entry at the wrong stat.
        ///     </para>
        /// </remarks>
        Toughness = 5,

        Constitution = 6,
        Agility = 7,
        Endurance = 8,
        Scavenging = 9,
        Stealth = 10,

        // ── Appended. Safe to extend; each new stat takes the next free value. ───────────────

        Perception = 11,
        Crafting = 12,
        Cooking = 13,
        Vigilance = 14,
        Negotiation = 15,
        Mechanics = 16,
        Leadership = 17,

        // ── Appended with the perception / stealth feature. ─────────────────────────────────

        /// <summary>Stealing: pickpocketing, container theft and burglary.</summary>
        Thieving = 18,

        // Values 19 and 20 are RESERVED for NPC Dialogue's Charm (19) and Intimidation (20).
        // They are deliberately absent: an enum value has no [FormerlySerializedAs], so reusing a
        // reserved number for a different stat would silently re-point authored data and saves.

        /// <summary>Silent kills and knockouts from behind.</summary>
        Takedown = 21,

        // 22 reserved: Landscaping

        /// <summary>Handling, top speed and crash damage behind the wheel.</summary>
        Driving = 23,

        /// <summary>Hotwiring parked cars only; power stays under Mechanics.</summary>
        Electrician = 24,

        /// <summary>Car armour only; no effect is trained yet.</summary>
        Smithing = 25,

        // ── Combat specialities. Each levels on its base and reads through SpecialityRules. ───

        /// <summary>Pistols and SMGs: accuracy, recoil and reload.</summary>
        Pistols = 26,

        /// <summary>Rifles, machine guns and the rocket rifle: accuracy, recoil and reload.</summary>
        Rifles = 27,

        /// <summary>Shotguns: accuracy, recoil and reload.</summary>
        Shotguns = 28,

        /// <summary>Blades: accuracy, blocking, swing speed and swing stamina.</summary>
        Blades = 29,

        /// <summary>Blunt weapons: accuracy, blocking, swing speed and swing stamina.</summary>
        Blunt = 30,

        // 31 is reserved for Polearms. The other values up to 36 are claimed in the skill id registry and
        // enter this enum only when their gameplay lands. Riding claims 37.

        /// <summary>Handling, gallop speed and crash safety on horseback.</summary>
        Riding = 37,

        // 38-46 are claimed by the skill id registry.

        /// <summary>Crop yield from a farm plot.</summary>
        Farming = 47
    }

    /// <summary>
    ///     Tier 1 — innate capability. Slow-changing, trained by <i>living</i> (carrying, sprinting,
    ///     taking damage, eating), and never assigned to a job.
    /// </summary>
    /// <remarks>
    ///     In a squad game the job of an attribute is to answer "who should I assign where", not
    ///     "how good is this pawn right now". That question belongs to <see cref="UnitSkillType" />.
    /// </remarks>
    public enum UnitAttributeType
    {
        Strength = 0,
        Agility = 1,
        Constitution = 2,
        Endurance = 3,

        /// <summary>
        ///     Detection radius, aim and spotting. New tier-1 stat; had no representation at all
        ///     before the attribute split.
        /// </summary>
        Perception = 4
    }

    /// <summary>
    ///     Tier 2 — learned competence. Fast-changing, trained by being <i>assigned</i> to the
    ///     matching job, and every member maps to a <c>WorkJobType</c>.
    /// </summary>
    /// <remarks>
    ///     Every skill here should have a job that trains it. A skill with no job type is flavour
    ///     with no mechanical hook, and a job type with no skill cannot reward the pawn doing it.
    /// </remarks>
    public enum UnitSkillType
    {
        // ── Combat ───────────────────────────────────────────────────────────────────────────

        Shooting = 0,
        Melee = 1,

        // ── Medical ──────────────────────────────────────────────────────────────────────────

        Medical = 2,

        // ── Production ───────────────────────────────────────────────────────────────────────

        /// <summary>Structures: build speed, repair, and unlocking what can be raised.</summary>
        Engineering = 3,

        /// <summary>Items at a station. Split out of Engineering, which was doing both jobs.</summary>
        Crafting = 6,

        /// <summary>Food: yield, quality and food-poisoning risk. Trains <c>WorkJobType.Cooking</c>.</summary>
        Cooking = 7,

        /// <summary>Vehicles, generators, turrets and power. The apocalypse staple.</summary>
        Mechanics = 10,

        // ── Survival ─────────────────────────────────────────────────────────────────────────

        /// <summary>Loot yield and quality. Trains <c>WorkJobType.Looting</c>.</summary>
        Scavenging = 4,

        /// <summary>Noise, detection radius and posture. The quiet option to Shooting.</summary>
        Stealth = 5,

        /// <summary>Watch duty: how early a threat is spotted. Trains <c>WorkJobType.Guarding</c>.</summary>
        Vigilance = 8,

        /// <summary>Faction dealings: standing gained and trade prices. Fits the faction systems.</summary>
        Negotiation = 9,

        /// <summary>Squad-level: how many members follow, and how well they hold together.</summary>
        Leadership = 11,

        // ── Appended with the perception / stealth feature. ─────────────────────────────────

        /// <summary>Stealing: pickpocketing, container theft and burglary.</summary>
        Thieving = 12,

        // Values 13 and 14 are RESERVED for NPC Dialogue's Charm (13) and Intimidation (14).
        // Do not add them here: they are reserved so that feature can append them without
        // renumbering Thieving or Takedown. Values are append-only.

        /// <summary>Silent kills and knockouts from behind.</summary>
        Takedown = 15,

        // 16 reserved: Landscaping

        /// <summary>
        ///     Handling, top speed and crash damage behind the wheel. Player-trained from the vehicle
        ///     host rather than a <c>WorkJobType</c> — a deliberate exception to "every skill maps to a job".
        /// </summary>
        Driving = 17,

        /// <summary>
        ///     Hotwiring parked cars: time and alarm risk. Covers hotwiring only — power stays under
        ///     <see cref="Mechanics" />. Player-trained from the vehicle host.
        /// </summary>
        Electrician = 18,

        /// <summary>
        ///     Car armour only. No effect is trained yet; player-trained when forging exists.
        /// </summary>
        Smithing = 19,

        // ── Combat specialities. The skill value is always the key minus 6. ────────────────

        /// <summary>Pistols and SMGs.</summary>
        Pistols = 20,

        /// <summary>Rifles, machine guns and the rocket rifle.</summary>
        Rifles = 21,

        /// <summary>Shotguns.</summary>
        Shotguns = 22,

        /// <summary>Blades.</summary>
        Blades = 23,

        /// <summary>Blunt weapons.</summary>
        Blunt = 24,

        /// <summary>Riding: gallop speed, stamina drain, crash safety and mount time on horseback.</summary>
        Riding = 31,

        /// <summary>Crop yield. Trains the farm jobs.</summary>
        Farming = 41
    }
}
