// Shared effective-level rule for a speciality and its base. Unity-free so the offline labs link it.
using System;

namespace Zombera.Characters
{
    /// <summary>
    ///     A speciality's effective level is its base level plus a quarter-level for every speciality
    ///     level above 1, capped at <see cref="MaxLevel" />. At speciality 1 the result is exactly the
    ///     base, so a character who has never used the speciality is no worse than before the split.
    /// </summary>
    public static class SpecialityRules
    {
        public const float BonusPerSpecialityLevel = 0.25f;
        public const int MaxLevel = 100;

        /// <summary>
        ///     floor(min(100, base + (speciality - 1) * 0.25)). A speciality below 1 counts as 1.
        /// </summary>
        public static int EffectiveLevel(int baseLevel, int specialityLevel)
        {
            var clampedSpeciality = specialityLevel < 1 ? 1 : specialityLevel;
            var effective = baseLevel + (clampedSpeciality - 1) * BonusPerSpecialityLevel;
            var floored = (int)Math.Floor(effective);
            return floored > MaxLevel ? MaxLevel : floored;
        }
    }
}
