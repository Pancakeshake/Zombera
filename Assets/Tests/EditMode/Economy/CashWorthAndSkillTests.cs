// W(c) table, cash acceptance threshold, and the E skill curve.
using System.Globalization;
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class CashWorthAndSkillTests
    {
        [TestCase(0.00, "1.000")]
        [TestCase(0.25, "1.000")]
        [TestCase(0.40, "0.872")]
        [TestCase(0.55, "0.580")]
        [TestCase(0.70, "0.264")]
        [TestCase(0.77, "0.149")]
        [TestCase(0.85, "0.066")]
        [TestCase(0.90, "0.050")]
        [TestCase(1.00, "0.050")]
        public void W_MatchesPlanTable(double collapse, string expected)
        {
            var actual = CashWorth.W(collapse).ToString("F3", CultureInfo.InvariantCulture);
            Assert.That(actual, Is.EqualTo(expected));
        }

        [TestCase(0.00, true)]
        [TestCase(0.70, true)]
        [TestCase(0.75, true)]
        [TestCase(0.77, false)]
        [TestCase(0.90, false)]
        public void AcceptsCash_UsesFifteenPercentThreshold(double collapse, bool expected)
        {
            Assert.That(CashWorth.AcceptsCash(collapse), Is.EqualTo(expected));
        }

        [TestCase(1.0, 0.0, 1e-9)]
        [TestCase(50.0, 0.6613, 1e-4)]
        [TestCase(100.0, 1.0, 1e-9)]
        public void E_MatchesSkillCurve(double level, double expected, double tolerance)
        {
            Assert.That(TradeSkill.E(level), Is.EqualTo(expected).Within(tolerance));
        }

        [Test]
        public void EffectiveSkill_IsWeightedCurveSum()
        {
            var expected = 0.75 * TradeSkill.E(50) + 0.25 * TradeSkill.E(1);
            Assert.That(TradeSkill.EffectiveSkill(50, 1), Is.EqualTo(expected).Within(1e-12));
        }

        [Test]
        public void Spread_IsClampedAndGreedyRaisesIt()
        {
            var normal = TradeSkill.Spread(0.30, false, 1, 1, 1, 0, 0);
            var greedy = TradeSkill.Spread(0.30, true, 1, 1, 1, 0, 0);
            var floor = TradeSkill.Spread(0.01, false, 100, 100, 100, 100, 100);
            var ceiling = TradeSkill.Spread(10.0, true, 1, 1, 1, -100, -100);
            Assert.That(greedy, Is.GreaterThan(normal));
            Assert.That(floor, Is.EqualTo(0.05).Within(1e-12));
            Assert.That(ceiling, Is.EqualTo(0.90).Within(1e-12));
        }

        [Test]
        public void Attitude_MovesOneTenthPerTrustAndOneTwentiethPerMood()
        {
            Assert.That(TradeSkill.Attitude(0, 0), Is.EqualTo(1.0).Within(1e-12));
            Assert.That(TradeSkill.Attitude(100, 0), Is.EqualTo(0.90).Within(1e-12));
            Assert.That(TradeSkill.Attitude(0, 100), Is.EqualTo(0.95).Within(1e-12));
            Assert.That(TradeSkill.Attitude(-100, -100), Is.EqualTo(1.15).Within(1e-12));
        }
    }
}
