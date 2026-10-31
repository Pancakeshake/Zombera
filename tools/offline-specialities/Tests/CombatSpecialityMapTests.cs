// Map behaviour: every weapon resolves to a key, never None, so reads and pays always have a target.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;

namespace Zombera.Specialities.Tests
{
    public sealed class CombatSpecialityMapTests
    {
        [Test]
        public void GunSkillKey_GivesTheSpecialityOrShooting()
        {
            Assert.That(CombatSpecialityMap.GunSkillKey(WeaponCategory.Pistol), Is.EqualTo(UnitStatKey.Pistols));
            Assert.That(CombatSpecialityMap.GunSkillKey(WeaponCategory.Rifle), Is.EqualTo(UnitStatKey.Rifles));
            Assert.That(CombatSpecialityMap.GunSkillKey(WeaponCategory.Shotgun), Is.EqualTo(UnitStatKey.Shotguns));

            Assert.That(CombatSpecialityMap.GunSkillKey(WeaponCategory.Melee), Is.EqualTo(UnitStatKey.Shooting));
            Assert.That(CombatSpecialityMap.GunSkillKey(WeaponCategory.Throwable),
                Is.EqualTo(UnitStatKey.Shooting));
            Assert.That(CombatSpecialityMap.GunSkillKey(WeaponCategory.Bow), Is.EqualTo(UnitStatKey.Shooting));
        }

        [Test]
        public void MeleeSkillKey_GivesTheSpecialityOrMelee()
        {
            Assert.That(CombatSpecialityMap.MeleeSkillKey(MeleeClass.Blade), Is.EqualTo(UnitStatKey.Blades));
            Assert.That(CombatSpecialityMap.MeleeSkillKey(MeleeClass.Blunt), Is.EqualTo(UnitStatKey.Blunt));

            Assert.That(CombatSpecialityMap.MeleeSkillKey(MeleeClass.Improvised), Is.EqualTo(UnitStatKey.Melee));
            Assert.That(CombatSpecialityMap.MeleeSkillKey(MeleeClass.Unarmed), Is.EqualTo(UnitStatKey.Melee));
        }

        [Test]
        public void IsSpeciality_IsTrueForThoseFiveKeysOnly()
        {
            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Pistols), Is.True);
            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Rifles), Is.True);
            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Shotguns), Is.True);
            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Blades), Is.True);
            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Blunt), Is.True);

            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Shooting), Is.False);
            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Melee), Is.False);
            Assert.That(CombatSpecialityMap.IsSpeciality(UnitStatKey.Strength), Is.False);
            Assert.That(CombatSpecialityMap.IsSpeciality((UnitStatKey)31), Is.False, "Polearms stays reserved");
        }
    }
}
