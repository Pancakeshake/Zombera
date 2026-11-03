using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core.Population;
using Zombera.Social;

namespace Zombera.Tests.Skills
{
    /// <summary>
    ///     RecruitStats turns a profile into a §9 person roll: attributes 1-10, level-1 skills, and a Medic
    ///     specialist at 10-50 when the trade gate or the veteran draw fires.
    /// </summary>
    [TestFixture]
    public sealed class RecruitStatsTests
    {
        private const int Seed = 7;

        private readonly List<GameObject> _spawned = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null)
                    UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        [Test]
        public void NullAndAnonymousProfilesChangeNothing()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Strength, 5);

            Assert.IsFalse(RecruitStats.ApplyRoll(stats, null, Seed));
            Assert.AreEqual(5, stats.GetStatLevel(UnitStatKey.Strength), "a null profile must not roll");

            var anonymous = Profile(-1, "nurse", 30);
            Assert.IsFalse(RecruitStats.ApplyRoll(stats, anonymous, Seed));
            Assert.AreEqual(5, stats.GetStatLevel(UnitStatKey.Strength), "person -1 must not roll");

            Assert.IsFalse(RecruitStats.ApplyRoll(null, anonymous, Seed), "null stats must not throw");
        }

        [Test]
        public void NurseAtThirtyRollsAttributesAndMedicalSpecialists()
        {
            for (var person = 0; person < 300; person++)
            {
                var stats = NewStats();
                Assert.IsTrue(RecruitStats.ApplyRoll(stats, Profile(person, "nurse", 30), Seed),
                    "person " + person);

                AssertAttributes(stats, person);
                var medical = stats.GetStatLevel(UnitStatKey.Medical);
                if (medical > PersonSkills.MinSkillLevel)
                {
                    Assert.That(medical, Is.InRange(PersonSkills.MinSpecialistPrimaryLevel,
                        PersonSkills.MaxSpecialtyLevel), "person " + person + " Medical");
                }

                var isVeteran = stats.GetStatLevel(UnitStatKey.Shooting) > PersonSkills.MinSkillLevel &&
                                stats.GetStatLevel(UnitStatKey.Melee) > PersonSkills.MinSkillLevel;
                if (!isVeteran) AssertNoSkillAboveOneExceptMedical(stats, person);
            }
        }

        private static void AssertAttributes(UnitStats stats, int person)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (spec.Tier != PersonStatTier.Attribute) continue;

                Assert.That(stats.GetStatLevel((UnitStatKey)spec.Key),
                    Is.InRange(PersonSkills.MinAttributeLevel, PersonSkills.MaxAttributeLevel),
                    "person " + person + " " + spec.Name);
            }
        }

        private static void AssertNoSkillAboveOneExceptMedical(UnitStats stats, int person)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (spec.Tier != PersonStatTier.Skill || spec.Key == PersonStatKeys.Medical) continue;

                var key = (UnitStatKey)spec.Key;
                if (!UnitStatCatalog.IsTrainable(key)) continue;

                Assert.That(stats.GetStatLevel(key),
                    Is.LessThanOrEqualTo(PersonSkills.MinSkillLevel), "person " + person + " " + spec.Name);
            }
        }

        private static NpcProfile Profile(int personId, string occupation, int age)
        {
            return new NpcProfile { PersonId = personId, Occupation = occupation, Age = age };
        }

        private UnitStats NewStats()
        {
            var gameObject = new GameObject("RecruitStatsTests");
            _spawned.Add(gameObject);
            return gameObject.AddComponent<UnitStats>();
        }
    }
}
