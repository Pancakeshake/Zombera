// One table from a weapon's category or melee class to the skill key that trains it.
using Zombera.Characters;
using Zombera.Combat.Melee;

namespace Zombera.Combat
{
    public static class CombatSpecialityMap
    {
        /// <summary>The speciality a firearm trains; a weapon with none trains Shooting itself.</summary>
        public static UnitStatKey GunSkillKey(WeaponCategory c)
        {
            switch (c)
            {
                case WeaponCategory.Pistol:
                    return UnitStatKey.Pistols;
                case WeaponCategory.Rifle:
                    return UnitStatKey.Rifles;
                case WeaponCategory.Shotgun:
                    return UnitStatKey.Shotguns;
                default:
                    return UnitStatKey.Shooting;
            }
        }

        /// <summary>The speciality a melee class trains; a class with none trains Melee itself.</summary>
        public static UnitStatKey MeleeSkillKey(MeleeClass c)
        {
            switch (c)
            {
                case MeleeClass.Blade:
                    return UnitStatKey.Blades;
                case MeleeClass.Blunt:
                    return UnitStatKey.Blunt;
                default:
                    return UnitStatKey.Melee;
            }
        }

        /// <summary>True for the five combat speciality keys only. No allocation.</summary>
        public static bool IsSpeciality(UnitStatKey key)
        {
            return key is UnitStatKey.Pistols
                or UnitStatKey.Rifles
                or UnitStatKey.Shotguns
                or UnitStatKey.Blades
                or UnitStatKey.Blunt;
        }
    }
}
