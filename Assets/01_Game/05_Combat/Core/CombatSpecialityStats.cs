// Null-safe speciality reads over the real skill store. No Unity types and no allocation.
using Zombera.Characters;

namespace Zombera.Combat
{
    public static class CombatSpecialityStats
    {
        /// <summary>
        ///     The stored level of a combat speciality; level 1 when there are no stats or the key is not
        ///     one of the five specialities.
        /// </summary>
        public static int SpecialityLevelOf(UnitStats stats, UnitStatKey key)
        {
            if (stats == null || !CombatSpecialityMap.IsSpeciality(key))
            {
                return UnitStats.MinSkillLevel;
            }

            return stats.GetStatValue(key);
        }
    }
}
