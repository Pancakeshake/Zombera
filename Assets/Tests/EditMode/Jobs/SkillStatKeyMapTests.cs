// The cached lowercase skill-key lookup: today's six keys are exact, every trainable enum member is
// included automatically, and an unknown or retired key resolves to false (level 0, no XP).
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Characters.Work;

namespace Zombera.Tests.Jobs
{
    public sealed class SkillStatKeyMapTests
    {
        [Test]
        public void TodaysSixKeysMapToTheSameStats()
        {
            AssertKey("vigilance", UnitStatKey.Vigilance);
            AssertKey("medical", UnitStatKey.Medical);
            AssertKey("engineering", UnitStatKey.Engineering);
            AssertKey("crafting", UnitStatKey.Crafting);
            AssertKey("scavenging", UnitStatKey.Scavenging);
            AssertKey("strength", UnitStatKey.Strength);
        }

        [Test]
        public void CookingAndMechanicsResolveWithoutKeySpecificCode()
        {
            AssertKey("cooking", UnitStatKey.Cooking);
            AssertKey("mechanics", UnitStatKey.Mechanics);
        }

        [Test]
        public void FarmingResolvesWithoutKeySpecificCode()
        {
            AssertKey("farming", UnitStatKey.Farming);
        }

        [Test]
        public void EveryTrainableEnumMemberIsInTheMap()
        {
            foreach (UnitStatKey key in System.Enum.GetValues(typeof(UnitStatKey)))
            {
                if (!UnitStatCatalog.IsTrainable(key))
                {
                    continue;
                }

                AssertKey(key.ToString().ToLowerInvariant(), key);
            }
        }

        [Test]
        public void UnknownAndRetiredKeysDoNotResolve()
        {
            Assert.IsFalse(SkillStatKeyMap.TryGetKey(null, out _));
            Assert.IsFalse(SkillStatKeyMap.TryGetKey(string.Empty, out _));
            Assert.IsFalse(SkillStatKeyMap.TryGetKey("not-a-stat", out _));
            Assert.IsFalse(SkillStatKeyMap.TryGetKey("toughness", out _), "retired slot holds no level");
        }

        private static void AssertKey(string skillKey, UnitStatKey expected)
        {
            Assert.IsTrue(SkillStatKeyMap.TryGetKey(skillKey, out var actual), skillKey);
            Assert.AreEqual(expected, actual, skillKey);
        }
    }
}
