// Shared XP curve tests: the decision-1 formula, monotonicity, and the PLAN §3 milestone table.
using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class XpCostTests
    {
        [Test]
        public void XpToNext_LevelOne_IsSix()
        {
            Assert.That(SkillXpCost.XpToNext(1), Is.EqualTo(6));
        }

        [Test]
        public void XpToNext_IsNonDecreasingOverLevelsOneToNinetyNine()
        {
            var previous = SkillXpCost.XpToNext(1);
            for (var level = 2; level <= 99; level++)
            {
                var cost = SkillXpCost.XpToNext(level);
                Assert.That(cost, Is.GreaterThanOrEqualTo(previous), "cost dropped at level " + level);
                previous = cost;
            }
        }

        [TestCase(100)]
        [TestCase(101)]
        [TestCase(200)]
        public void XpToNext_AtOrAboveLevel100_IsZero(int level)
        {
            Assert.That(SkillXpCost.XpToNext(level), Is.EqualTo(0));
        }

        [Test]
        public void CumulativeXp_LevelOne_IsZero()
        {
            Assert.That(SkillXpCost.CumulativeXp(1), Is.EqualTo(0));
        }

        [Test]
        public void CumulativeXp_AndHitsAt3Xp_UseComputedValues()
        {
            // COMPUTED from XpToNext(1..level-1). These disagree with PLAN §3's L10/25/50/75
            // cells, which add the target level's own next-level cost (an off-by-one sum);
            // L100 agrees. We assert the computed values and report the mismatch instead of
            // fudging either side.
            AssertMilestone(10, 111, 37);
            AssertMilestone(25, 565, 188);
            AssertMilestone(50, 1987, 662);
            AssertMilestone(75, 4076, 1359);
            AssertMilestone(100, 6609, 2203);
        }

        [Test]
        public void HitsToReach_ZeroOrNegativeXpPerHit_IsZero()
        {
            Assert.That(SkillXpCost.HitsToReach(100, 0f), Is.EqualTo(0));
            Assert.That(SkillXpCost.HitsToReach(100, -1f), Is.EqualTo(0));
        }

        private static void AssertMilestone(int level, int expectedXp, int expectedHits)
        {
            Assert.That(SkillXpCost.CumulativeXp(level), Is.EqualTo(expectedXp), "cumulative XP at L" + level);
            Assert.That(SkillXpCost.HitsToReach(level, 3f), Is.EqualTo(expectedHits), "hits at 3 XP to L" + level);
        }
    }
}
