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
    [TestFixture]
    public sealed class SkillLeveledEventTests
    {
        private const string OldSaveJson =
            "{\"hasSkillProgressionData\":true,\"stamina\":88.5,\"strength\":3,\"strengthXp\":1.5," +
            "\"melee\":60,\"meleeXp\":2.5,\"shooting\":60,\"shootingXp\":3.5}";

        private readonly List<GameObject> _spawned = new();
        private readonly List<(UnitStatKey Key, int PreviousLevel, int NewLevel)> _records = new();

        [SetUp]
        public void SetUp()
        {
            _records.Clear();
            UnitStatCatalog.SetDefinitionsForTests(null);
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
        public void AwardThatCrossesOneLevelRaisesOnce()
        {
            var stats = NewStats();
            Track(stats);

            stats.RecordStatExperience(UnitStatKey.Shooting,
                stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Shooting));

            Assert.AreEqual(1, _records.Count);
            Assert.AreEqual((UnitStatKey.Shooting, 1, 2), _records[0]);
        }

        [Test]
        public void AwardThatCrossesSeveralLevelsRaisesOnce()
        {
            var scratch = NewStats();
            var total = 0f;
            for (var level = 1; level < 4; level++)
            {
                scratch.SetStat(UnitStatKey.Shooting, level);
                total += scratch.GetStatExperienceRequiredForNextLevel(UnitStatKey.Shooting);
            }

            var stats = NewStats();
            Track(stats);

            stats.RecordStatExperience(UnitStatKey.Shooting, total);

            Assert.AreEqual(1, _records.Count);
            Assert.AreEqual((UnitStatKey.Shooting, 1, 4), _records[0]);
            Assert.AreEqual(4, stats.GetStatLevel(UnitStatKey.Shooting));
        }

        [Test]
        public void AwardBelowTheNextLevelRaisesNothing()
        {
            var stats = NewStats();
            Track(stats);

            stats.RecordStatExperience(UnitStatKey.Shooting,
                stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Shooting) * 0.5f);

            Assert.AreEqual(0, _records.Count);
        }

        [Test]
        public void AwardAtMaxLevelRaisesNothing()
        {
            var stats = NewStats();
            Track(stats);
            stats.SetStat(UnitStatKey.Shooting, UnitStats.MaxSkillLevel);

            stats.RecordStatExperience(UnitStatKey.Shooting, 1000f);

            Assert.AreEqual(0, _records.Count);
        }

        [Test]
        public void SetStatSetStatProgressAndSaveLoadRaiseNothing()
        {
            var stats = NewStats();
            Track(stats);

            stats.SetStat(UnitStatKey.Shooting, 40);
            stats.SetStatProgress(UnitStatKey.Melee, 30, 5f);
            Apply(stats, JsonUtility.FromJson<UnitStatsSaveData>(OldSaveJson));

            Assert.AreEqual(0, _records.Count);
        }

        [Test]
        public void SpecialityUseRaisesForTheRowAndItsBase()
        {
            var stats = NewStats();
            Track(stats);
            var amount = Mathf.Max(
                stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Pistols),
                stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Shooting));

            stats.RecordSkillUse(UnitStatKey.Pistols, amount);

            Assert.AreEqual(2, _records.Count);
            AssertSingleLevelUp(_records.FindAll(record => record.Key == UnitStatKey.Pistols));
            AssertSingleLevelUp(_records.FindAll(record => record.Key == UnitStatKey.Shooting));
        }

        [Test]
        public void BusEventCarriesUnitIdPositionAndLevels()
        {
            var field = typeof(CoreEventBus).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null) Assert.Ignore("CoreEventBus is a shim in the offline lab.");

            var busObject = new GameObject("SkillLeveledEventTests.Bus");
            _spawned.Add(busObject);
            var bus = busObject.AddComponent<CoreEventBus>();

            var received = default(SkillLeveledEvent);
            var receivedCount = 0;
            Action<SkillLeveledEvent> handler = gameEvent =>
            {
                received = gameEvent;
                receivedCount++;
            };

            var previousInstance = field.GetValue(null);
            field.SetValue(null, bus);
            try
            {
                bus.Subscribe<SkillLeveledEvent>(handler);

                var stats = NewStats();
                stats.transform.position = new Vector3(1f, 2f, 3f);
                Track(stats);

                stats.RecordStatExperience(UnitStatKey.Shooting,
                    stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Shooting));

                Assert.AreEqual(1, receivedCount);
                Assert.AreEqual(stats.gameObject.name, received.UnitId);
                Assert.AreSame(stats.gameObject, received.UnitObject);
                Assert.AreEqual(UnitStatKey.Shooting, received.SkillKey);
                Assert.AreEqual(1, received.PreviousLevel);
                Assert.AreEqual(2, received.NewLevel);
                Assert.AreEqual(1f, received.Position.x, 0.0001f);
                Assert.AreEqual(2f, received.Position.y, 0.0001f);
                Assert.AreEqual(3f, received.Position.z, 0.0001f);
            }
            finally
            {
                try
                {
                    bus.Unsubscribe<SkillLeveledEvent>(handler);
                }
                finally
                {
                    field.SetValue(null, previousInstance);
                }
            }
        }

        private static void AssertSingleLevelUp(
            List<(UnitStatKey Key, int PreviousLevel, int NewLevel)> records)
        {
            Assert.AreEqual(1, records.Count);
            Assert.AreEqual(1, records[0].PreviousLevel);
            Assert.GreaterOrEqual(records[0].NewLevel, 2);
        }

        private void Track(UnitStats stats)
        {
            stats.SkillLeveled += (key, previousLevel, newLevel) =>
                _records.Add((key, previousLevel, newLevel));
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("SkillLeveledEventTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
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
