// PadRules tests: the PLAN §5.6 / R2 bands and their exact 0.3 m / 1.0 m boundaries.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class PadRulesTests
    {
        [Test]
        public void ThresholdsMatchThePlan()
        {
            PlacementTestAssert.Near(0.3f, PadRules.FlattenImmediateMaxMeters);
            PlacementTestAssert.Near(1.0f, PadRules.AbsorbedMaxMeters);
        }

        [Test]
        public void ZeroErrorFlattensImmediately()
        {
            Assert.That(PadRules.Decide(0f), Is.EqualTo(PadDecision.FlattenImmediate));
        }

        [Test]
        public void ExactlyPointThreeIsFlattenImmediate()
        {
            Assert.That(PadRules.Decide(0.3f), Is.EqualTo(PadDecision.FlattenImmediate));
        }

        [Test]
        public void JustAbovePointThreeIsAbsorbed()
        {
            Assert.That(PadRules.Decide(0.3001f), Is.EqualTo(PadDecision.Absorbed));
        }

        [Test]
        public void MidBandIsAbsorbed()
        {
            Assert.That(PadRules.Decide(0.65f), Is.EqualTo(PadDecision.Absorbed));
        }

        [Test]
        public void ExactlyOneMetreIsAbsorbed()
        {
            Assert.That(PadRules.Decide(1.0f), Is.EqualTo(PadDecision.Absorbed));
        }

        [Test]
        public void JustAboveOneMetreNeedsPad()
        {
            Assert.That(PadRules.Decide(1.0001f), Is.EqualTo(PadDecision.NeedsPad));
        }

        [Test]
        public void NegativeErrorUsesItsMagnitude()
        {
            Assert.That(PadRules.Decide(-0.2f), Is.EqualTo(PadDecision.FlattenImmediate));
            Assert.That(PadRules.Decide(-0.6f), Is.EqualTo(PadDecision.Absorbed));
            Assert.That(PadRules.Decide(-2f), Is.EqualTo(PadDecision.NeedsPad));
        }
    }
}
