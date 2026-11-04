using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     Table-backed storage, XP, speciality maths, save round-trip and the old-save seed rules.
    ///     Most tests use cast-from-int fake rows and swap the table; the production table itself now
    ///     carries Farming (47), which <see cref="ProductionTableAddsItsRowsAfterTheNamedListsAndKeepsNamedSaveValues" /> pins.
    /// </summary>
    [TestFixture]
    public sealed class ExtendedStatStoreTests
    {
        private const UnitStatKey Pistols = (UnitStatKey)26;
        private const UnitStatKey Blades = (UnitStatKey)29;
        private const UnitStatKey Unarmed = (UnitStatKey)32;
        private const UnitStatKey Farming = (UnitStatKey)47;

        private static readonly UnitStatDefinition[] _fakeRows =
        {
            new(Pistols, "PistolsTest", UnitStatCatalog.CombatCategory, "Pistol blurb.", "Pistol how-to.",
                baseKey: UnitStatKey.Shooting, sharedXpCurve: true),
            new(Blades, "BladesTest", UnitStatCatalog.CombatCategory, "Blade blurb.", "Blade how-to.",
                baseKey: UnitStatKey.Melee),
            new(Unarmed, "UnarmedTest", UnitStatCatalog.CombatCategory, "Unarmed blurb.", "Unarmed how-to.",
                seedFrom: UnitStatKey.Melee),
            new(Farming, "FarmingTest", UnitStatCatalog.FieldCategory, "Farming blurb.", "Farming how-to.")
        };

        private const string OldSaveJson =
            "{\"hasSkillProgressionData\":true,\"stamina\":88.5,\"strength\":3,\"strengthXp\":1.5," +
            "\"melee\":60,\"meleeXp\":2.5,\"shooting\":60,\"shootingXp\":3.5}";

        private readonly List<GameObject> _spawned = new();

        [SetUp]
        public void SetUp()
        {
            UnitStatCatalog.SetDefinitionsForTests(_fakeRows);
        }

        [TearDown]
        public void TearDown()
        {
            UnitStatCatalog.SetDefinitionsForTests(null);
            for (var i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null)
                    UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        [Test]
        public void FreshUnitReadsLevelOneAndNeverAllocatesTheStore()
        {
            var stats = NewStats();

            Assert.IsFalse(stats.HasExtendedStore);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.GetStatLevel(Pistols));
            Assert.AreEqual(0f, stats.GetStatExperience(Pistols), 0.0001f);
            Assert.AreEqual(UnitStats.MinSkillLevel, stats.GetStatLevel(Unarmed));
            Assert.AreEqual(stats.GetStatValue(UnitStatKey.Shooting), stats.GetEffectiveLevel(Pistols));

            stats.SetStat(Pistols, UnitStats.MinSkillLevel);
            var saved = new List<ExtendedStatSaveEntry>();
            stats.WriteExtendedStats(saved);

            Assert.IsFalse(stats.HasExtendedStore, "reads, clamps and a level-1 write must not allocate");
            Assert.AreEqual(_fakeRows.Length, saved.Count);
            CollectionAssert.AreEqual(new[] { 26, 29, 32, 47 }, saved.ConvertAll(entry => entry.key));
        }

        [Test]
        public void WritingAllocatesAndPersistsLevels()
        {
            var stats = NewStats();
            stats.SetStat(Pistols, 5);
            stats.SetStatProgress(Unarmed, 7, 3f);

            Assert.IsTrue(stats.HasExtendedStore);
            Assert.AreEqual(5, stats.GetStatLevel(Pistols));
            Assert.AreEqual(7, stats.GetStatLevel(Unarmed));
            Assert.AreEqual(3f, stats.GetStatExperience(Unarmed), 0.0001f);
        }

        [Test]
        public void UnknownAndReservedKeysStillThrow()
        {
            var stats = NewStats();
            Assert.Throws<ArgumentOutOfRangeException>(() => stats.GetStatLevel((UnitStatKey)57));
            Assert.Throws<ArgumentOutOfRangeException>(() => stats.GetStatLevel((UnitStatKey)19));
        }

        [Test]
        public void ConfirmedHitPaysTheSpecialityAndTheBaseFromOneRing()
        {
            var speciality = NewStats();
            var baseStats = NewStats();
            speciality.SetStat(UnitStatKey.Shooting, 60);
            speciality.SetStat(Pistols, 50);
            baseStats.SetStat(UnitStatKey.Shooting, 60);

            var first = speciality.RecordConfirmedHit(Pistols, 7, true, 10f, 0f);
            var baseFirst = baseStats.RecordConfirmedHit(UnitStatKey.Shooting, 7, true, 10f, 0f);
            Assert.AreEqual(baseFirst, first, 0.0001f);
            Assert.AreEqual(10f, first, 0.0001f);

            var second = speciality.RecordConfirmedHit(Pistols, 7, true, 10f, 1f);
            var baseSecond = baseStats.RecordConfirmedHit(UnitStatKey.Shooting, 7, true, 10f, 1f);
            Assert.AreEqual(baseSecond, second, 0.0001f);
            Assert.AreEqual(6f, second, 0.0001f);
            Assert.AreEqual(16f, speciality.GetStatExperience(UnitStatKey.Shooting), 0.0001f);
            Assert.AreEqual(16f, speciality.GetStatExperience(Pistols), 0.0001f);
        }

        [Test]
        public void ConfirmedHitOnANoBaseRowPaysOnlyItself()
        {
            var stats = NewStats();
            var awarded = stats.RecordConfirmedHit(Unarmed, 11, true, 10f, 0f);

            Assert.Greater(awarded, 0f);
            Assert.AreEqual(10f, stats.GetStatExperience(Unarmed), 0.0001f);
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Shooting), 0.0001f);
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Melee), 0.0001f);
        }

        [Test]
        public void KillPaysTheSpecialityAndTheBaseAndMedicalStillPaysNothing()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Shooting, 50);
            stats.SetStat(Pistols, 50);
            Assert.AreEqual(7f, stats.RecordKill(Pistols, 3, true, 7f, 0f), 0.0001f);
            Assert.AreEqual(7f, stats.GetStatExperience(UnitStatKey.Shooting), 0.0001f);
            Assert.AreEqual(7f, stats.GetStatExperience(Pistols), 0.0001f);

            var noStats = NewStats();
            Assert.AreEqual(0f, noStats.RecordConfirmedHit(UnitStatKey.Medical, 3, true, 10f, 0f));
            Assert.AreEqual(0f, noStats.RecordKill(UnitStatKey.Medical, 3, true, 10f, 0f));
        }

        [Test]
        public void RecordSkillUsePaysBothAndRecordStatExperiencePaysOnlyTheKey()
        {
            var both = NewStats();
            both.RecordSkillUse(Pistols, 5f);
            Assert.AreEqual(5f, both.GetStatExperience(Pistols), 0.0001f);
            Assert.AreEqual(5f, both.GetStatExperience(UnitStatKey.Shooting), 0.0001f);

            var one = NewStats();
            one.RecordStatExperience(Pistols, 5f);
            Assert.AreEqual(5f, one.GetStatExperience(Pistols), 0.0001f);
            Assert.AreEqual(0f, one.GetStatExperience(UnitStatKey.Shooting), 0.0001f);

            var noBase = NewStats();
            noBase.RecordSkillUse(Farming, 5f);
            Assert.AreEqual(5f, noBase.GetStatExperience(Farming), 0.0001f);
        }

        [Test]
        public void EveryTrainableKeyUsesTheScaledSharedCurve()
        {
            var shared = NewStats();
            var sharedRequirement = shared.GetStatExperienceRequiredForNextLevel(Pistols);
            Assert.AreEqual(SkillXpCost.XpToNext(1), sharedRequirement, 0.0001f);
            shared.RecordStatExperience(Pistols, sharedRequirement);
            Assert.AreEqual(2, shared.GetStatLevel(Pistols));

            var normal = NewStats();
            Assert.AreEqual(339f, normal.GetStatExperienceRequiredForNextLevel(Farming), 0.0001f);
            normal.RecordStatExperience(Farming, 339f);
            Assert.AreEqual(2, normal.GetStatLevel(Farming));
            Assert.AreEqual(SkillXpCost.XpToNext(2), normal.GetStatExperienceRequiredForNextLevel(Farming),
                0.0001f);
        }

        [Test]
        public void EffectiveLevelAddsAQuarterLevelPerSpecialityAndCapsAtOneHundred()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Shooting, 60);
            stats.SetStat(Pistols, 100);
            Assert.AreEqual(84, stats.GetEffectiveLevel(Pistols));

            stats.SetStat(Pistols, 1);
            Assert.AreEqual(60, stats.GetEffectiveLevel(Pistols));

            stats.SetStat(Pistols, 5);
            stats.AddEquipmentBonus(UnitStatKey.Shooting, 5);
            Assert.AreEqual(66, stats.GetEffectiveLevel(Pistols));

            stats.SetStat(UnitStatKey.Shooting, 100);
            stats.SetStat(Pistols, 100);
            Assert.AreEqual(100, stats.GetEffectiveLevel(Pistols));

            stats.SetStat(Unarmed, 7);
            Assert.AreEqual(7, stats.GetEffectiveLevel(Unarmed));
        }

        [Test]
        public void SaveRoundTripCarriesEveryRowThroughJson()
        {
            var source = NewStats();
            source.SetStatProgress(Pistols, 5, 2f);
            source.SetStatProgress(Unarmed, 7, 3f);
            source.SetStatProgress(Farming, 9, 1f);

            var built = Build(source);
            Assert.AreEqual(_fakeRows.Length, built.extendedStats.Count);
            var json = JsonUtility.ToJson(built);
            StringAssert.Contains("\"extendedStats\"", json);
            StringAssert.Contains("\"key\":26", json);

            var restored = NewStats();
            Apply(restored, JsonUtility.FromJson<UnitStatsSaveData>(json));

            Assert.AreEqual(5, restored.GetStatLevel(Pistols));
            Assert.AreEqual(2f, restored.GetStatExperience(Pistols), 0.0001f);
            Assert.AreEqual(7, restored.GetStatLevel(Unarmed));
            Assert.AreEqual(3f, restored.GetStatExperience(Unarmed), 0.0001f);
            Assert.AreEqual(9, restored.GetStatLevel(Farming));
        }

        [Test]
        public void OldSaveMissingNullAndEmptyListSeedRowsAndResetSpawnLevels()
        {
            var missing = JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson);
            AssertOldSave(missing);
            var forcedNull = JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson);
            forcedNull.extendedStats = null;
            AssertOldSave(forcedNull);
            var forcedEmpty = JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson);
            forcedEmpty.extendedStats = new List<ExtendedStatSaveEntry>();
            AssertOldSave(forcedEmpty);
        }

        [Test]
        public void AKeyPresentAtLevelOneIsNotReseeded()
        {
            var data = JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson);
            data.extendedStats = new List<ExtendedStatSaveEntry>
            {
                new() { key = (int)Unarmed, level = 1, xp = 0f }
            };

            var stats = NewStats();
            Apply(stats, data);

            Assert.AreEqual(1, stats.GetStatLevel(Unarmed), "an explicit level 1 must not be reseeded");
            Assert.AreEqual(0f, stats.GetStatExperience(Unarmed), 0.0001f);
        }

        [Test]
        public void UnknownKeysAreSkippedAndLaterDuplicatesWin()
        {
            var data = JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson);
            data.extendedStats = new List<ExtendedStatSaveEntry>
            {
                new() { key = 99, level = 50, xp = 1f },
                new() { key = (int)Pistols, level = 4, xp = 1f },
                null,
                new() { key = (int)Pistols, level = 8, xp = 2f }
            };

            var stats = NewStats();
            stats.SetStat(Pistols, 5);
            Apply(stats, data);

            Assert.AreEqual(8, stats.GetStatLevel(Pistols), "the later duplicate must win");
            Assert.AreEqual(60, stats.GetStatLevel(UnitStatKey.Melee));
            Assert.AreEqual(60, stats.GetStatLevel(Unarmed), "the missing seeded row still seeds");
        }

        [Test]
        public void ResetAllSkillsToLevelOneDropsTheExtendedStore()
        {
            var stats = NewStats();
            stats.SetStat(Pistols, 5);
            stats.SetStat(Unarmed, 7);

            stats.ResetAllSkillsToLevelOne();

            Assert.IsFalse(stats.HasExtendedStore);
            Assert.AreEqual(1, stats.GetStatLevel(Pistols));
            Assert.AreEqual(1, stats.GetStatLevel(Unarmed));
            Assert.AreEqual(0f, stats.GetStatExperience(Unarmed), 0.0001f);
        }

        [Test]
        public void BadRowsThrowAndLeaveThePreviousTableIntact()
        {
            Assert.Throws<ArgumentException>(() => UnitStatCatalog.SetDefinitionsForTests(
                new[] { Row((UnitStatKey)25, "TooLow") }));
            Assert.Throws<ArgumentException>(() => UnitStatCatalog.SetDefinitionsForTests(
                new[] { Row((UnitStatKey)27, "High"), Row((UnitStatKey)26, "Low") }));
            Assert.Throws<ArgumentException>(() => UnitStatCatalog.SetDefinitionsForTests(
                new[] { Row(Pistols, "SelfBase", baseKey: Pistols) }));
            Assert.Throws<ArgumentException>(() => UnitStatCatalog.SetDefinitionsForTests(
                new[] { Row(Pistols, "SelfSeed", seedFrom: Pistols) }));
            Assert.Throws<ArgumentException>(() => UnitStatCatalog.SetDefinitionsForTests(
                new[] { Row(Pistols, "BadBase", baseKey: (UnitStatKey)57) }));
            Assert.Throws<ArgumentException>(() => UnitStatCatalog.SetDefinitionsForTests(
                new[] { Row(Pistols, "Base", baseKey: UnitStatKey.Shooting), Row(Blades, "Chained", baseKey: Pistols) }));

            Assert.IsTrue(UnitStatCatalog.TryGetDefinition(Pistols, out _), "a rejected swap must not stick");
        }

        [Test]
        public void ProductionTableAddsItsRowsAfterTheNamedListsAndKeepsNamedSaveValues()
        {
            UnitStatCatalog.SetDefinitionsForTests(null);

            var rows = UnitStatCatalog.ExtendedDefinitions;
            var namedKeys = UnitStatCatalog.NamedTrainableStatKeys;
            var expectedKeys = new UnitStatKey[namedKeys.Length + rows.Length];
            Array.Copy(namedKeys, expectedKeys, namedKeys.Length);
            for (var i = 0; i < rows.Length; i++) expectedKeys[namedKeys.Length + i] = rows[i].Key;

            var namedSkills = UnitStatCatalog.NamedSkillTypes;
            var expectedSkills = new UnitSkillType[namedSkills.Length + rows.Length];
            Array.Copy(namedSkills, expectedSkills, namedSkills.Length);
            for (var i = 0; i < rows.Length; i++) expectedSkills[namedSkills.Length + i] = rows[i].Skill;

            CollectionAssert.AreEqual(expectedKeys, UnitStatCatalog.TrainableStatKeys,
                "TrainableStatKeys must be the named keys plus every production row, in order");
            CollectionAssert.AreEqual(expectedSkills, UnitStatCatalog.AllSkillTypes,
                "AllSkillTypes must be the named skills plus every production row, in order");

            var stats = NewStats();
            Apply(stats, JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson));
            Assert.AreEqual(3, stats.GetStatLevel(UnitStatKey.Strength));
            Assert.AreEqual(60, stats.GetStatLevel(UnitStatKey.Melee));
            Assert.AreEqual(60, stats.GetStatLevel(UnitStatKey.Shooting));
            Assert.AreEqual(88.5f, stats.Stamina, 0.001f);
        }

        [Test]
        public void OldSaveReadsEveryBasedRowAtLevelOneAndItsBaseValue()
        {
            UnitStatCatalog.SetDefinitionsForTests(null);
            var rows = UnitStatCatalog.ExtendedDefinitions;

            var stats = NewStats();
            Apply(stats, JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson));

            var checkedRows = AssertBasedRows(stats, rows);
            Assert.Greater(checkedRows, 1, "the production table must have more than one based row");

            var baseKeys = new HashSet<UnitStatKey>();
            for (var i = 0; i < rows.Length; i++)
                if (rows[i].HasBase)
                    baseKeys.Add(rows[i].BaseKey.Value);
            Assert.Greater(baseKeys.Count, 1, "the production table must have more than one base stat");

            // A second pass at the cap proves the equality is not just the loaded base value.
            foreach (var baseKey in baseKeys) stats.SetStat(baseKey, UnitStats.MaxSkillLevel);
            AssertBasedRows(stats, rows);
        }

        private static int AssertBasedRows(UnitStats stats, UnitStatDefinition[] rows)
        {
            var checkedRows = 0;
            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (!row.HasBase) continue;

                var baseKey = row.BaseKey.Value;
                var baseValue = stats.GetStatValue(baseKey);
                Assert.AreEqual(UnitStats.MinSkillLevel, stats.GetStatLevel(row.Key),
                    $"{row.Key} must load at level 1 on an old save");
                Assert.AreEqual(0f, stats.GetStatExperience(row.Key), 0.0001f,
                    $"{row.Key} must load at 0 XP on an old save");
                Assert.AreEqual(baseValue, stats.GetEffectiveLevel(row.Key),
                    $"{row.Key} effective level must equal {baseKey} value {baseValue}");
                checkedRows++;
            }

            return checkedRows;
        }

        [Test]
        public void ApplyUniformSkillTierSkipsBasedRows()
        {
            var spawnerType = typeof(UnitStats).Assembly.GetType("Zombera.Characters.StartupSquadSpawner");
            if (spawnerType == null) Assert.Ignore("StartupSquadSpawner is not linked in the offline lab.");

            var method = spawnerType.GetMethod("ApplyUniformSkillTier", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method, "ApplyUniformSkillTier was renamed.");

            var gameObject = new GameObject("ExtendedStatStoreTests.Tier");
            _spawned.Add(gameObject);
            var stats = gameObject.AddComponent<UnitStats>();
            var unit = gameObject.AddComponent<Unit>();
            Assert.AreSame(stats, unit.Stats);

            method.Invoke(null, new object[] { unit, 40 });

            Assert.AreEqual(1, stats.GetStatLevel(Pistols), "a based row must not start at tier 40");
            Assert.AreEqual(1, stats.GetStatLevel(Blades), "a based row must not start at tier 40");
            Assert.AreEqual(40, stats.GetStatLevel(Unarmed));
            Assert.AreEqual(40, stats.GetStatLevel(Farming));
        }

        private void AssertOldSave(UnitStatsSaveData data)
        {
            var stats = NewStats();
            stats.SetStat(Pistols, 5);
            Apply(stats, data);

            Assert.AreEqual(3, stats.GetStatLevel(UnitStatKey.Strength));
            Assert.AreEqual(60, stats.GetStatLevel(UnitStatKey.Melee));
            Assert.AreEqual(60, stats.GetStatLevel(UnitStatKey.Shooting));
            Assert.AreEqual(1, stats.GetStatLevel(Pistols), "a spawned level must not survive an old save");
            Assert.AreEqual(60, stats.GetStatLevel(Unarmed), "Unarmed seeds from Melee at XP 0");
            Assert.AreEqual(0f, stats.GetStatExperience(Unarmed), 0.0001f);
            Assert.AreEqual(1, stats.GetStatLevel(Farming));
        }

        private static UnitStatDefinition Row(
            UnitStatKey key, string name, UnitStatKey? baseKey = null, UnitStatKey? seedFrom = null)
        {
            return new UnitStatDefinition(
                key, name, UnitStatCatalog.FieldCategory, "blurb", "how-to", baseKey, seedFrom);
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("ExtendedStatStoreTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }

        private static UnitStatsSaveData Build(UnitStats stats)
        {
            return (UnitStatsSaveData)FindMappingMethod("BuildUnitStatsSaveData")
                .Invoke(null, new object[] { stats });
        }

        private static void Apply(UnitStats stats, UnitStatsSaveData data)
        {
            FindMappingMethod("ApplyUnitStatsSaveData").Invoke(null, new object[] { stats, data });
        }

        private static MethodInfo FindMappingMethod(string name)
        {
            var method = typeof(PlayerSaveProvider).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method, $"PlayerSaveProvider.{name} was not found.");
            return method;
        }
    }
}

