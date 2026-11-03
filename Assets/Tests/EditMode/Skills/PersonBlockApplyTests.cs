using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core.Population;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     UnitStats.ApplyPersonBlock copies a roll at 0 XP, caps skill levels at 50, ignores keys with no
    ///     trainable row, and guards the PersonBackgrounds fallback table against a key landing unnoticed.
    /// </summary>
    [TestFixture]
    public sealed class PersonBlockApplyTests
    {
        private readonly List<GameObject> _spawned = new();

        [SetUp]
        public void SetUp()
        {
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
        public void AppliesLevelsAtZeroXpAndLeavesAZeroSlotAlone()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Melee, 7);

            var block = default(PersonSkillBlock)
                .WithLevel(PersonStatKeys.Shooting, 30)
                .WithLevel(PersonStatKeys.Strength, 55);
            stats.ApplyPersonBlock(block);

            Assert.AreEqual(30, stats.GetStatLevel(UnitStatKey.Shooting));
            Assert.AreEqual(55, stats.GetStatLevel(UnitStatKey.Strength));
            Assert.AreEqual(7, stats.GetStatLevel(UnitStatKey.Melee), "a 0 slot must be left untouched");
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Shooting), 0.0001f);
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Strength), 0.0001f);
            Assert.AreEqual(0f, stats.GetStatExperience(UnitStatKey.Melee), 0.0001f);
        }

        [Test]
        public void ASkillLevelAboveFiftyIsClamped()
        {
            var stats = NewStats();
            var block = default(PersonSkillBlock).WithLevel(PersonStatKeys.Shooting, 60);
            stats.ApplyPersonBlock(block);

            Assert.AreEqual(PersonSkills.MaxSpecialtyLevel, stats.GetStatLevel(UnitStatKey.Shooting));
        }

        [Test]
        public void AKeyWithNoTrainableRowIsIgnoredWithoutThrowing()
        {
            var stats = NewStats();
            var block = default(PersonSkillBlock)
                .WithLevel(46, 50)
                .WithLevel(PersonStatKeys.Shooting, 20);

            Assert.IsFalse(UnitStatCatalog.IsTrainable((UnitStatKey)46));
            Assert.DoesNotThrow(() => stats.ApplyPersonBlock(block));
            Assert.AreEqual(20, stats.GetStatLevel(UnitStatKey.Shooting),
                "the guard must skip only the unknown key");
        }

        [Test]
        public void EveryUnlandedBackgroundKeyStillHasNoTrainableRow()
        {
            for (var i = 0; i < PersonBackgrounds.NotYetLandedKeys.Count; i++)
            {
                var key = PersonBackgrounds.NotYetLandedKeys[i];
                Assert.IsFalse(UnitStatCatalog.IsTrainable((UnitStatKey)key),
                    $"key {key} is now trainable; update PersonBackgrounds rows and the fallback table");
            }
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("PersonBlockApplyTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }
    }
}
