using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Tests.Skills
{
    [TestFixture]
    public sealed class SkillXpScaleTests
    {
        [TestCase((int)UnitStatKey.Negotiation, 5.0)]
        [TestCase((int)UnitStatKey.Melee, 339.0)]
        [TestCase((int)UnitStatKey.Shooting, 339.0)]
        [TestCase((int)UnitStatKey.Strength, 339.0)]
        [TestCase((int)UnitStatKey.Driving, 339.0)]
        [TestCase((int)UnitStatKey.Medical, 339.0)]
        [TestCase((int)UnitStatKey.Cooking, 339.0)]
        [TestCase((int)UnitStatKey.Agility, 339.0)]
        [TestCase(999, 339.0)]
        public void ScaleForReturnsThePerKeyScale(int statKey, double expected)
        {
            Assert.AreEqual(expected, SkillXpScales.ScaleFor(statKey));
        }

        [TestCase(UnitStatKey.Negotiation, 1, 5)]
        [TestCase(UnitStatKey.Medical, 1, 339)]
        [TestCase(UnitStatKey.Agility, 1, 339)]
        [TestCase(UnitStatKey.Shooting, 1, 339)]
        [TestCase(UnitStatKey.Shooting, 10, 634)]
        public void XpToNextThroughUnitStatsUsesTheKeyScale(UnitStatKey key, int level, int expected)
        {
            var stats = NewStats();
            stats.SetStat(key, level);

            Assert.AreEqual(expected, stats.GetStatExperienceRequiredForNextLevel(key), 0.0001f);
        }

        [Test]
        public void NegotiationLevelTenUsesTheNegotiationScale()
        {
            var stats = NewStats();
            stats.SetStat(UnitStatKey.Negotiation, 10);

            var expected = (int)Math.Round(
                5.0 * Math.Pow(SkillXpCost.XpCostGrowth, 9), MidpointRounding.AwayFromZero);
            Assert.AreEqual(expected, stats.GetStatExperienceRequiredForNextLevel(UnitStatKey.Negotiation),
                0.0001f);
        }

        private static UnitStats NewStats()
        {
            return new GameObject("SkillXpScaleTests").AddComponent<UnitStats>();
        }
    }
}
