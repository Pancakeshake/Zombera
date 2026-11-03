namespace Zombera.Characters
{
    /// <summary>
    ///     One production row for a stat whose storage is the table-and-array path, keys from
    ///     <see cref="UnitStatCatalog.FirstExtendedKey" /> up. Named stats up to 25 keep their
    ///     serialized fields and switches.
    /// </summary>
    public readonly struct UnitStatDefinition
    {
        public UnitStatDefinition(
            UnitStatKey key,
            string name,
            string category,
            string blurb,
            string howToLevel,
            UnitStatKey? baseKey = null,
            UnitStatKey? seedFrom = null,
            bool sharedXpCurve = false)
        {
            Key = key;
            Name = name;
            Category = category;
            Blurb = blurb;
            HowToLevel = howToLevel;
            BaseKey = baseKey;
            SeedSource = seedFrom;
            UsesSharedXpCurve = sharedXpCurve;
        }

        public UnitStatKey Key { get; }
        public string Name { get; }
        public string Category { get; }
        public string Blurb { get; }
        public string HowToLevel { get; }
        public bool HasBase => BaseKey.HasValue;
        public UnitStatKey? BaseKey { get; }
        public bool HasSeedSource => SeedSource.HasValue;
        public UnitStatKey? SeedSource { get; }

        /// <summary>Kept for source compatibility; every key now uses the shared curve shape (PLAN §10), so this flag no longer changes cost.</summary>
        public bool UsesSharedXpCurve { get; }

        /// <summary>UnitSkillType is always the key minus 6; rows follow the same mapping.</summary>
        public UnitSkillType Skill => (UnitSkillType)((int)Key - 6);
    }
}
