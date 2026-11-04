// XP award tests: PLAN.md §3 melee/Strength/Endurance table and the takedown awards.
using NUnit.Framework;
using Zombera.Combat.Melee;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class XpAwardsTests
    {
        [Test]
        public void MeleeXp_IsThreeHitOneGrazeZeroMiss_PlusFiveOnKill()
        {
            Assert.That(MeleeXpAwards.MeleeXp(MeleeOutcome.Hit, false), Is.EqualTo(3f));
            Assert.That(MeleeXpAwards.MeleeXp(MeleeOutcome.Graze, false), Is.EqualTo(1f));
            Assert.That(MeleeXpAwards.MeleeXp(MeleeOutcome.Miss, false), Is.EqualTo(0f));
            Assert.That(MeleeXpAwards.MeleeXp(MeleeOutcome.Hit, true), Is.EqualTo(8f));
            Assert.That(MeleeXpAwards.MeleeXp(MeleeOutcome.Miss, true), Is.EqualTo(5f), "kill XP still applies if the blow was lethal");
        }

        [TestCase(0f, 0.75f)]
        [TestCase(1f, 0.875f)]
        [TestCase(4f, 1.25f)]
        [TestCase(10f, 1.25f)]
        public void StrengthHitXp_ScalesWithWeightAndCapsAtOnePointTwoFive(float weightKg, float expected)
        {
            Assert.That(MeleeXpAwards.StrengthHitXp(weightKg), Is.EqualTo(expected).Within(1e-5f));
        }

        [Test]
        public void StrengthXp_GrazePaysHalf_AndKillAddsTwo()
        {
            Assert.That(MeleeXpAwards.StrengthXp(MeleeOutcome.Hit, 4f, false), Is.EqualTo(1.25f).Within(1e-5f));
            Assert.That(MeleeXpAwards.StrengthXp(MeleeOutcome.Graze, 4f, false), Is.EqualTo(0.625f).Within(1e-5f));
            Assert.That(MeleeXpAwards.StrengthXp(MeleeOutcome.Hit, 4f, true), Is.EqualTo(3.25f).Within(1e-5f));
            Assert.That(MeleeXpAwards.StrengthXp(MeleeOutcome.Miss, 4f, false), Is.EqualTo(0f));
        }

        [Test]
        public void TakedownXp_IsTenAssassinate_SixKnockout_ZeroNone()
        {
            Assert.That(MeleeXpAwards.TakedownMeleeXp(TakedownKind.Assassinate), Is.EqualTo(10f));
            Assert.That(MeleeXpAwards.TakedownMeleeXp(TakedownKind.Knockout), Is.EqualTo(6f));
            Assert.That(MeleeXpAwards.TakedownMeleeXp(TakedownKind.None), Is.EqualTo(0f));
        }

        [Test]
        public void EnduranceXp_IsPointZeroTwoPerStaminaSpentOnBlock()
        {
            Assert.That(MeleeXpAwards.EnduranceXpFromBlock(8f), Is.EqualTo(0.16f).Within(1e-5f));
            Assert.That(MeleeXpAwards.EnduranceXpFromBlock(-5f), Is.EqualTo(0f));
        }
    }
}
