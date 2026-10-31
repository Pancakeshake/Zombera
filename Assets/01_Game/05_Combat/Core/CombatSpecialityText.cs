// Squad-card text for the combat specialities. No Unity types, so the offline lab can test it directly.
using System.Text;
using Zombera.Characters;

namespace Zombera.Combat
{
    /// <summary>
    ///     One readable line per weapon family: the speciality's level, plus the effective level it reads
    ///     once that level is above 1. Level 1 is the day-one value, so it shows only the name and level.
    /// </summary>
    public static class CombatSpecialityText
    {
        public static string ForShooting(UnitStats stats)
        {
            var builder = new StringBuilder("Specialities: ");
            AppendEntry(builder, "Pistols", stats, UnitStatKey.Pistols);
            builder.Append(", ");
            AppendEntry(builder, "Rifles", stats, UnitStatKey.Rifles);
            builder.Append(", ");
            AppendEntry(builder, "Shotguns", stats, UnitStatKey.Shotguns);
            builder.Append('.');
            return builder.ToString();
        }

        public static string ForMelee(UnitStats stats)
        {
            var builder = new StringBuilder("Specialities: ");
            AppendEntry(builder, "Blades", stats, UnitStatKey.Blades);
            builder.Append(", ");
            AppendEntry(builder, "Blunt", stats, UnitStatKey.Blunt);
            builder.Append('.');
            return builder.ToString();
        }

        private static void AppendEntry(StringBuilder builder, string name, UnitStats stats, UnitStatKey key)
        {
            var level = CombatSpecialityStats.SpecialityLevelOf(stats, key);
            builder.Append(name).Append(' ').Append(level);

            if (level <= UnitStats.MinSkillLevel) return;

            builder.Append(" (reads ").Append(stats.GetEffectiveLevel(key)).Append(')');
        }
    }
}
