// Reads the REAL assets and enums: every shipped weapon must land on the intended speciality.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;

namespace Zombera.Specialities.Tests
{
    public sealed class AssetMappingTests
    {
        private const string WeaponSystemPath = "Assets/01_Game/05_Combat/Weapons_System/WeaponSystem.cs";
        private const string MeleeClassPath = "Assets/01_Game/05_Combat/Core/Melee/MeleeClass.cs";

        private static readonly Dictionary<string, UnitStatKey> Expected = new(StringComparer.Ordinal)
        {
            { "Glock_WeaponData", UnitStatKey.Pistols },
            { "Revolver_WeaponData", UnitStatKey.Pistols },
            { "Uzi_WeaponData", UnitStatKey.Pistols },
            { "M14_WeaponData", UnitStatKey.Rifles },
            { "LMG_WeaponData", UnitStatKey.Rifles },
            { "50_Cal_WeaponData", UnitStatKey.Rifles },
            { "Rocket_Propelled_Rifl_WeaponData", UnitStatKey.Rifles },
            { "Shotgun_WeaponData", UnitStatKey.Shotguns },
            { "CrossBow_WeaponData", UnitStatKey.Shooting },
            { "Katana_WeaponData", UnitStatKey.Blades },
            { "Fire_Axe_WeaponData", UnitStatKey.Blades },
            { "SledgeHammer_WeaponData", UnitStatKey.Blunt },
            { "Machete_WeaponData", UnitStatKey.Blades },
            { "SpikedBat_WeaponData", UnitStatKey.Blunt },
            // Authored as a Blade (b91be5e61), so it pays Blades. Decided 2026-11-03: it stays on Blades until Polearms (key 31) is built, then moves to it - follow-up F1 in the specialities plan (artifacts/combat-specialities/PLAN.md).
            { "Spear_WeaponData", UnitStatKey.Blades },
            { "FryingPan_WeaponData", UnitStatKey.Melee },
            { "Pool_cue_WeaponData", UnitStatKey.Melee }
        };

        [Test]
        public void EveryShippedWeapon_MapsToItsPlanSpeciality()
        {
            var rows = AssetTable.ReadWeaponAssets();
            Assert.That(rows.Count, Is.EqualTo(Expected.Count), "WeaponData asset count");

            foreach (var row in rows)
            {
                Assert.That(Expected.ContainsKey(row.Name), Is.True, "unexpected weapon asset " + row.Name);
                Assert.That(AssetTable.SpecialityFor(row), Is.EqualTo(Expected[row.Name]),
                    row.Name + " (category " + row.Category + ", melee " + row.MeleeClass + ")");
            }
        }

        [Test]
        public void MeleeWeaponAssets_ResolveTheirClassThroughTheNestedMeleeData()
        {
            var rows = AssetTable.ReadWeaponAssets();
            foreach (var row in rows)
            {
                if (row.Category != (int)WeaponCategory.Melee)
                {
                    Assert.That(row.HasMeleeData, Is.False, row.Name + " is not melee but carries melee data");
                    continue;
                }

                Assert.That(row.HasMeleeData, Is.True, row.Name + " is melee without melee data");
            }

            Assert.That(Find(rows, "Katana_WeaponData").MeleeClass, Is.EqualTo((int)MeleeClass.Blade));
            Assert.That(Find(rows, "Fire_Axe_WeaponData").MeleeClass, Is.EqualTo((int)MeleeClass.Blade));
            Assert.That(Find(rows, "SledgeHammer_WeaponData").MeleeClass, Is.EqualTo((int)MeleeClass.Blunt));
            Assert.That(Find(rows, "FryingPan_WeaponData").MeleeClass, Is.EqualTo((int)MeleeClass.Improvised));
            Assert.That(Find(rows, "Pool_cue_WeaponData").MeleeClass, Is.EqualTo((int)MeleeClass.Improvised));
        }

        [Test]
        public void WeaponCategoryEnum_NumbersMatchTheParserAssumption()
        {
            var real = AssetTable.ReadEnumValues(WeaponSystemPath, "WeaponCategory");
            Assert.That(real["Pistol"], Is.EqualTo(0));
            Assert.That(real["Rifle"], Is.EqualTo(1));
            Assert.That(real["Shotgun"], Is.EqualTo(2));
            Assert.That(real["Melee"], Is.EqualTo(3));
            Assert.That(real["Throwable"], Is.EqualTo(4));
            Assert.That(real["Bow"], Is.EqualTo(5));

            var shim = (WeaponCategory[])Enum.GetValues(typeof(WeaponCategory));
            Assert.That(shim.Length, Is.EqualTo(real.Count), "shim WeaponCategory member count");
            foreach (var value in shim)
            {
                Assert.That(real[value.ToString()], Is.EqualTo((int)value), "shim " + value);
            }
        }

        [Test]
        public void MeleeClassEnum_NumbersMatchTheParserAssumption()
        {
            var real = AssetTable.ReadEnumValues(MeleeClassPath, "MeleeClass");
            Assert.That(real["Blade"], Is.EqualTo(0));
            Assert.That(real["Blunt"], Is.EqualTo(1));
            Assert.That(real["Improvised"], Is.EqualTo(2));
            Assert.That(real["Unarmed"], Is.EqualTo(3));

            var declared = (MeleeClass[])Enum.GetValues(typeof(MeleeClass));
            Assert.That(declared.Length, Is.EqualTo(real.Count), "MeleeClass member count");
            foreach (var value in declared)
            {
                Assert.That(real[value.ToString()], Is.EqualTo((int)value), "MeleeClass " + value);
            }
        }

        private static WeaponAssetRow Find(List<WeaponAssetRow> rows, string name)
        {
            var row = rows.Find(candidate => candidate.Name == name);
            Assert.That(row, Is.Not.Null, "missing asset " + name);
            return row;
        }
    }
}
