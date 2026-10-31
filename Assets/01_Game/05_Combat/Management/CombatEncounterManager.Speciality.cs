// Scope: combat-speciality reads for melee (skill key, effective Melee level, swing stamina, swing speed).
using Zombera.Characters;
using Zombera.Data;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        private static UnitStatKey MeleeSkillKey(Unit unit)
        {
            var data = ResolveMeleeWeaponData(unit);
            if (data == null)
            {
                return UnitStatKey.Melee;
            }

            return CombatSpecialityMap.MeleeSkillKey(data.ResolveProfile().Class);
        }

        private static float EffectiveMeleeLevel(Unit unit)
        {
            var stats = ResolveStats(unit);
            if (stats == null)
            {
                return MinStatLevel;
            }

            return stats.GetEffectiveLevel(MeleeSkillKey(unit));
        }

        private static float SwingStaminaSpecialityMultiplier(Unit unit)
        {
            var stats = ResolveStats(unit);
            if (stats == null)
            {
                return 1f;
            }

            var level = CombatSpecialityStats.SpecialityLevelOf(stats, MeleeSkillKey(unit));
            return CombatSpecialityTuning.SwingStaminaMultiplier(level);
        }

        /// <summary>
        ///     The resolved swing scaled by the melee speciality. The clock and the clip must move together:
        ///     the profile is only scaled when this attacker's animator actually exposes the SwingSpeed float,
        ///     so an unscaled clock can never land a hit before an unscaled clip's contact frame. Zombies and
        ///     animators without the parameter keep the authored speed.
        /// </summary>
        private CombatSwingProfile ResolveScaledSwingProfile(Unit attacker)
        {
            var profile = ResolveSwingProfile(attacker);

            if (attacker.Faction == UnitFaction.Zombie || attacker.Role == UnitRole.Zombie) return profile;

            var stats = ResolveStats(attacker);
            if (stats == null) return profile;

            var level = CombatSpecialityStats.SpecialityLevelOf(stats, MeleeSkillKey(attacker));
            var multiplier = CombatSpecialityTuning.SwingSpeedMultiplier(level);
            if (multiplier == 1f) return profile;

            var animator = attacker.GetComponentInChildren<CombatSwingAnimator>();
            if (animator == null || !animator.SupportsSwingSpeed) return profile;

            return profile.WithSpeed(multiplier);
        }
    }
}
