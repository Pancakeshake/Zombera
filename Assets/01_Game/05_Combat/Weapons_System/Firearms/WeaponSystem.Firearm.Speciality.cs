// Scope: combat-speciality reads for the equipped firearm (skill key, accuracy level, reload, recoil).
using Zombera.Characters;
using Zombera.Data;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        private static UnitStatKey GunSkillKey(WeaponData data)
        {
            return data != null ? CombatSpecialityMap.GunSkillKey(data.weaponCategory) : UnitStatKey.Shooting;
        }

        private static int GunEffectiveLevel(UnitStats stats, WeaponData data)
        {
            if (stats == null)
            {
                return UnitStats.MinSkillLevel;
            }

            return stats.GetEffectiveLevel(GunSkillKey(data));
        }

        private float SpecialityReloadSeconds(WeaponData data)
        {
            if (data == null)
            {
                return 0f;
            }

            if (OwnerStats == null)
            {
                return data.reloadTimeSeconds;
            }

            var level = CombatSpecialityStats.SpecialityLevelOf(OwnerStats, GunSkillKey(data));
            return data.reloadTimeSeconds * CombatSpecialityTuning.ReloadSecondsMultiplier(level);
        }

        private float SpecialityRecoilMultiplier(WeaponData data)
        {
            if (OwnerStats == null || data == null)
            {
                return 1f;
            }

            var level = CombatSpecialityStats.SpecialityLevelOf(OwnerStats, GunSkillKey(data));
            return CombatSpecialityTuning.RecoilMultiplier(level);
        }

        /// <summary>
        ///     The effective seconds the reload timer received: the base table scaled by the equipped gun's
        ///     speciality. The animator speed must use this, not data.reloadTimeSeconds, or its exit runs
        ///     early. Zero when no firearm is equipped.
        /// </summary>
        public float EquippedReloadSeconds =>
            HasFirearmEquipped ? SpecialityReloadSeconds(_firearm.Data) : 0f;

        /// <summary>The skill key the equipped firearm trains; Shooting when nothing is equipped.</summary>
        public UnitStatKey EquippedRangedSkillKey =>
            HasFirearmEquipped ? GunSkillKey(_firearm.Data) : UnitStatKey.Shooting;
    }
}
