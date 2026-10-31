// Squad-card speciality line on a REAL UnitStats: exact strings, level 1 with no bracket, floored read.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

namespace Zombera.Specialities.Tests
{
    public sealed class SpecialityTextTests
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
            var gameObject = new GameObject("SpecialityTextTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }

        [Test]
        public void ShootingAtLevelOne_ListsEachNameAndLevelWithNoBracket()
        {
            const string expected = "Specialities: Pistols 1, Rifles 1, Shotguns 1.";

            Assert.That(CombatSpecialityText.ForShooting(NewStats()), Is.EqualTo(expected));
            Assert.That(expected.Contains("("), Is.False);
        }

        [Test]
        public void MeleeAtLevelOne_ListsBladesAndBluntOnlyWithNoBracket()
        {
            const string expected = "Specialities: Blades 1, Blunt 1.";

            Assert.That(CombatSpecialityText.ForMelee(NewStats()), Is.EqualTo(expected));
            Assert.That(expected.Contains("("), Is.False);
            Assert.That(expected.Contains("Pistols"), Is.False);
        }

        [Test]
        public void RiflesTwelve_AtBaseSixty_ReadsSixtyTwo()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Shooting, 60);
            stats.SetStat(UnitStatKey.Rifles, 12);

            Assert.That(CombatSpecialityText.ForShooting(stats),
                Is.EqualTo("Specialities: Pistols 1, Rifles 12 (reads 62), Shotguns 1."));
        }

        [Test]
        public void BladesHundred_AtBaseHundred_ReadsHundred()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Melee, 100);
            stats.SetStat(UnitStatKey.Blades, 100);

            Assert.That(CombatSpecialityText.ForMelee(stats),
                Is.EqualTo("Specialities: Blades 100 (reads 100), Blunt 1."));
        }
    }
}
