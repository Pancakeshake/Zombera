namespace Zombera.Vfx.Bridges
{
    /// <summary>
    ///     Maps the persisted BloodAndGore setting onto <see cref="VfxQualityState.GoreLevel" />. Kept pure so the
    ///     clamp is testable without the settings menu or a running game.
    /// </summary>
    public static class VfxGoreSettingsRule
    {
        public const int MinLevel = 0;
        public const int MaxLevel = 2;

        /// <summary>Clamps the settings value, or the shipped default when no settings exist yet.</summary>
        public static int LevelFor(bool hasSettings, int bloodAndGore, int defaultLevel)
        {
            var level = hasSettings ? bloodAndGore : defaultLevel;
            if (level < MinLevel) return MinLevel;
            return level > MaxLevel ? MaxLevel : level;
        }
    }
}
