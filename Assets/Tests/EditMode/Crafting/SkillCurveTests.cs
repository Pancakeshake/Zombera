// PLAN.md §5 skill table: Eased, xpToNext and hand-craft preview speed.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class SkillCurveTests
    {
        [TestCase(1f, 0f)]
        [TestCase(10f, 0.1402f)]
        [TestCase(25f, 0.3560f)]
        [TestCase(50f, 0.6613f)]
        [TestCase(99f, 0.9993f)]
        public void EasedMatchesPlanTable(float level, float expected)
        {
            Assert.That(SkillProgressionCurve.Eased(level), Is.EqualTo(expected).Within(1e-3f));
        }

        [TestCase(1, 339)]
        [TestCase(10, 634)]
        [TestCase(25, 1798)]
        [TestCase(50, 10227)]
        [TestCase(99, 308524)]
        public void XpToNextMatchesPlanTable(int level, int expected)
        {
            Assert.That(SkillXpCost.XpToNext(level), Is.EqualTo(expected));
        }

        [TestCase(1, 5.0, 5)]
        [TestCase(10, 5.0, 9)]
        [TestCase(1, 339.0, 339)]
        [TestCase(10, 339.0, 634)]
        public void XpToNextAtAScaleMatchesThePlanTable(int level, double scale, int expected)
        {
            Assert.That(SkillXpCost.XpToNext(level, scale), Is.EqualTo(expected));
        }

        [Test]
        public void CumulativeXpToHundredIsAboutFourPointSixMillion()
        {
            Assert.That(SkillXpCost.CumulativeXp(100), Is.EqualTo(4588871));
        }

        [Test]
        public void CumulativeXpMatchesTheOneArgumentOverloadAtTheDefaultScale()
        {
            Assert.That(SkillXpCost.CumulativeXp(100, SkillXpCost.XpCostScale),
                Is.EqualTo(SkillXpCost.CumulativeXp(100)));
        }

        [Test]
        public void CumulativeXpAtAScaleSumsTheScaledCosts()
        {
            var total = 0;
            for (var level = 1; level < 100; level++)
            {
                total += SkillXpCost.XpToNext(level, 5.0);
            }

            Assert.That(SkillXpCost.CumulativeXp(100, 5.0), Is.EqualTo(total));
        }

        [Test]
        public void XpToNextWithTheDefaultScaleMatchesTheOneArgumentOverload()
        {
            for (var level = 1; level <= 100; level++)
            {
                Assert.That(SkillXpCost.XpToNext(level, 339),
                    Is.EqualTo(SkillXpCost.XpToNext(level)), "level " + level);
            }
        }

        [TestCase(10)]
        [TestCase(50)]
        [TestCase(98)]
        public void XpToNextGrowsByTheGrowthFactor(int level)
        {
            var ratio = SkillXpCost.XpToNext(level + 1) / (double)SkillXpCost.XpToNext(level);
            Assert.That(ratio, Is.EqualTo(SkillXpCost.XpCostGrowth).Within(0.002));
        }

        [Test]
        public void XpToNextAtMaxLevelIsZero()
        {
            Assert.That(SkillXpCost.XpToNext(100), Is.EqualTo(0));
        }

        [Test]
        public void HandCraftSpeedIsOneAtLevelOne()
        {
            Assert.That(CraftRules.HandCraftSpeed(1f), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void HandCraftSpeedIsTwoAtLevelHundred()
        {
            Assert.That(CraftRules.HandCraftSpeed(100f), Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void HandCraftSpeedClampsBelowLevelOne()
        {
            Assert.That(CraftRules.HandCraftSpeed(0f), Is.EqualTo(1f).Within(1e-5f));
        }
    }
}
