// Real-store behaviour for the five combat specialities: rows, effective levels, hit/kill pay,
// ring sharing, leveling, allocation, base-key reads and squad-card text.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

namespace Zombera.Specialities.Tests
{
    public sealed class SpecialityStoreTests
    {
        private readonly List<GameObject> _spawned = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null) UnityEngine.Object.DestroyImmediate(_spawned[i]);
            }

            _spawned.Clear();
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("SpecialityStoreTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }

        [Test]
        public void FiveRowsExistWithTheirBases_AndIsSpecialityMatchesHasBase()
        {
            var keys = new[]
            {
                UnitStatKey.Pistols, UnitStatKey.Rifles, UnitStatKey.Shotguns, UnitStatKey.Blades,
                UnitStatKey.Blunt
            };
            var bases = new[]
            {
                UnitStatKey.Shooting, UnitStatKey.Shooting, UnitStatKey.Shooting, UnitStatKey.Melee,
                UnitStatKey.Melee
            };

            for (var i = 0; i < keys.Length; i++)
            {
                Assert.That(UnitStatCatalog.TryGetDefinition(keys[i], out var row), Is.True,
                    keys[i] + " must have a production row");
                Assert.That(row.HasBase, Is.True, keys[i] + " must have a base");
                Assert.That(row.BaseKey.Value, Is.EqualTo(bases[i]), keys[i] + " base");
                Assert.That(row.UsesSharedXpCurve, Is.True, keys[i] + " shared curve");
                Assert.That(CombatSpecialityMap.IsSpeciality(keys[i]), Is.True, keys[i] + " speciality");
                Assert.That(UnitStatCatalog.HasBase(keys[i]), Is.True, keys[i] + " HasBase");
            }

            for (var numericKey = 0; numericKey <= 31; numericKey++)
            {
                var key = (UnitStatKey)numericKey;
                Assert.That(CombatSpecialityMap.IsSpeciality(key), Is.EqualTo(UnitStatCatalog.HasBase(key)),
                    "IsSpeciality must match HasBase for key " + numericKey);
            }
        }

        [Test]
        public void DayOne_ShootingSpecialitiesReadTheBase_WithAndWithoutAnEquipmentBonus()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Shooting, 60);

            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Rifles), Is.EqualTo(60));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Rifles), Is.EqualTo(stats.GetStatValue(UnitStatKey.Shooting)));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Shooting), Is.EqualTo(stats.GetStatValue(UnitStatKey.Shooting)));

            stats.AddEquipmentBonus(UnitStatKey.Shooting, 5);
            Assert.That(stats.GetStatValue(UnitStatKey.Shooting), Is.EqualTo(65));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Rifles), Is.EqualTo(65));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Shooting), Is.EqualTo(65));
        }

        [Test]
        public void DayOne_MeleeSpecialitiesReadTheBase_WithAndWithoutAnEquipmentBonus()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Melee, 60);

            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Blades), Is.EqualTo(60));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Blades), Is.EqualTo(stats.GetStatValue(UnitStatKey.Melee)));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Melee), Is.EqualTo(stats.GetStatValue(UnitStatKey.Melee)));

            stats.AddEquipmentBonus(UnitStatKey.Melee, 5);
            Assert.That(stats.GetStatValue(UnitStatKey.Melee), Is.EqualTo(65));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Blades), Is.EqualTo(65));
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Melee), Is.EqualTo(65));
        }

        [Test]
        public void EffectiveLevels_EndAtEightyFourAndCapAtOneHundred()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Shooting, 60);
            stats.SetStat(UnitStatKey.Rifles, 100);
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Rifles), Is.EqualTo(84));

            stats.SetStat(UnitStatKey.Shooting, 90);
            Assert.That(stats.GetEffectiveLevel(UnitStatKey.Rifles), Is.EqualTo(100));
        }

        [Test]
        public void ConfirmedHit_PaysBaseAndSpecialityOnce_ThenTheSameReducedAmount()
        {
            var stats = NewStats();

            var first = stats.RecordConfirmedHit(UnitStatKey.Rifles, 101, true, 3f, 10f);
            Assert.That(first, Is.EqualTo(3f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Shooting), Is.EqualTo(3f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Rifles), Is.EqualTo(3f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Pistols), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Shotguns), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Melee), Is.EqualTo(0f).Within(1e-5f));

            var shootingBefore = stats.GetStatExperience(UnitStatKey.Shooting);
            var riflesBefore = stats.GetStatExperience(UnitStatKey.Rifles);

            var second = stats.RecordConfirmedHit(UnitStatKey.Rifles, 101, true, 3f, 11f);
            Assert.That(second, Is.EqualTo(1.8f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Shooting) - shootingBefore,
                Is.EqualTo(second).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Rifles) - riflesBefore,
                Is.EqualTo(second).Within(1e-5f));
        }

        [Test]
        public void TwoRangedSpecialitiesOnOneTarget_ShareShootingsRing()
        {
            var stats = NewStats();

            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Rifles, 202, true, 3f, 0f),
                Is.EqualTo(3f).Within(1e-5f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Pistols, 202, true, 3f, 1f),
                Is.EqualTo(1.8f).Within(1e-5f));

            Assert.That(stats.GetStatExperience(UnitStatKey.Shooting), Is.EqualTo(4.8f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Rifles), Is.EqualTo(3f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Pistols), Is.EqualTo(1.8f).Within(1e-5f));
        }

        [Test]
        public void Kill_PaysBladesAndMeleeFlat_AndLeavesStrengthAlone()
        {
            var stats = NewStats();

            var awarded = stats.RecordKill(UnitStatKey.Blades, 303, true, 7f, 0f);
            Assert.That(awarded, Is.EqualTo(7f).Within(1e-5f));
            Assert.That(stats.GetTotalStatExperienceEarned(UnitStatKey.Blades), Is.EqualTo(7f).Within(1e-5f));
            Assert.That(stats.GetTotalStatExperienceEarned(UnitStatKey.Melee), Is.EqualTo(7f).Within(1e-5f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Strength), Is.EqualTo(0f).Within(1e-5f));
        }

        [Test]
        public void ThirtySevenDistinctTargetHits_TakeRiflesAndShootingFromOneToTen()
        {
            Assert.That(SkillXpCost.CumulativeXp(10), Is.EqualTo(4095), "L10 total XP");

            var stats = NewStats();
            var hits = 0;
            while (stats.GetStatLevel(UnitStatKey.Rifles) < 10 && hits < 2000)
            {
                var awarded = stats.RecordConfirmedHit(UnitStatKey.Rifles, 1000 + hits, true, 3f, hits);
                Assert.That(awarded, Is.EqualTo(3f).Within(1e-5f), "distinct-target hit " + hits);
                hits++;
            }

            Assert.That(hits, Is.EqualTo(SkillXpCost.HitsToReach(10, 3f)));
            Assert.That(stats.GetStatLevel(UnitStatKey.Rifles), Is.EqualTo(10));
            Assert.That(stats.GetStatLevel(UnitStatKey.Shooting), Is.EqualTo(10));
            Assert.That(stats.GetTotalStatExperienceEarned(UnitStatKey.Rifles),
                Is.EqualTo(4095f).Within(1e-3f));
        }

        [Test]
        public void FreshStoreReadsAllocateNothing_AndNeverBuildTheExtendedStore()
        {
            var stats = NewStats();
            stats.GetEffectiveLevel(UnitStatKey.Rifles);
            CombatSpecialityStats.SpecialityLevelOf(stats, UnitStatKey.Rifles);

            var before = GC.GetAllocatedBytesForCurrentThread();
            var effective = stats.GetEffectiveLevel(UnitStatKey.Rifles);
            var level = CombatSpecialityStats.SpecialityLevelOf(stats, UnitStatKey.Rifles);
            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(effective, Is.EqualTo(1));
            Assert.That(level, Is.EqualTo(1));
            Assert.That(after - before, Is.EqualTo(0), "speciality reads must not allocate");
            Assert.That(stats.HasExtendedStore, Is.False, "reading must not build the store");
        }

        [Test]
        public void BaseKeysAreNotSpecialities_SoTheirFourMultipliersStayOne()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Melee, 80);

            Assert.That(CombatSpecialityStats.SpecialityLevelOf(stats, UnitStatKey.Melee), Is.EqualTo(1));
            Assert.That(CombatSpecialityStats.SpecialityLevelOf(stats, UnitStatKey.Shooting), Is.EqualTo(1));

            var level = CombatSpecialityStats.SpecialityLevelOf(stats, UnitStatKey.Melee);
            Assert.That(CombatSpecialityTuning.ReloadSecondsMultiplier(level), Is.EqualTo(1f));
            Assert.That(CombatSpecialityTuning.RecoilMultiplier(level), Is.EqualTo(1f));
            Assert.That(CombatSpecialityTuning.SwingStaminaMultiplier(level), Is.EqualTo(1f));
            Assert.That(CombatSpecialityTuning.SwingSpeedMultiplier(level), Is.EqualTo(1f));
        }

        [Test]
        public void TextOnRealStats_IsExactAtLevelOneAndForRiflesTwelve()
        {
            var stats = NewStats();
            Assert.That(CombatSpecialityText.ForShooting(stats),
                Is.EqualTo("Specialities: Pistols 1, Rifles 1, Shotguns 1."));
            Assert.That(CombatSpecialityText.ForMelee(stats),
                Is.EqualTo("Specialities: Blades 1, Blunt 1."));

            stats.SetStat(UnitStatKey.Shooting, 60);
            stats.SetStat(UnitStatKey.Rifles, 12);
            Assert.That(CombatSpecialityText.ForShooting(stats),
                Is.EqualTo("Specialities: Pistols 1, Rifles 12 (reads 62), Shotguns 1."));
        }
    }
}
