// Weight bands, thirst steps and the combined hunger/thirst multipliers.
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class BodyEffectsTests
    {
        [TestCase(64.99f, WeightBand.Critical)]
        [TestCase(65f, WeightBand.Starving)]
        [TestCase(69.99f, WeightBand.Starving)]
        [TestCase(70f, WeightBand.Underweight)]
        [TestCase(79.99f, WeightBand.Underweight)]
        [TestCase(80f, WeightBand.Thin)]
        [TestCase(89.99f, WeightBand.Thin)]
        [TestCase(90f, WeightBand.Healthy)]
        [TestCase(114.99f, WeightBand.Healthy)]
        [TestCase(115f, WeightBand.Overweight)]
        [TestCase(129.99f, WeightBand.Overweight)]
        [TestCase(130f, WeightBand.Obese)]
        public void EachBandBoundaryUsesTheExpectedBand(float percent, WeightBand expected)
        {
            Assert.That(EffectsAt(percent).Band, Is.EqualTo(expected));
        }

        [TestCase(75f, 0.75f, 0.7f, 0.85f, 1f)]
        [TestCase(85f, 0.9f, 0.9f, 0.95f, 1f)]
        [TestCase(100f, 1f, 1f, 1f, 1f)]
        [TestCase(120f, 1.05f, 0.9f, 0.95f, 1f)]
        [TestCase(140f, 1f, 0.75f, 0.85f, 1f)]
        [TestCase(67f, 0.55f, 0.5f, 0.6f, 1f)]
        [TestCase(60f, 0.35f, 0.3f, 0.4f, 0.5f)]
        public void BandMultipliersMatchTheTable(float percent, float strength, float stamina, float workMove, float maxHealth)
        {
            var effects = EffectsAt(percent);

            Assert.That(effects.StrengthMul, Is.EqualTo(strength).Within(0.0001f));
            Assert.That(effects.StaminaMul, Is.EqualTo(stamina).Within(0.0001f));
            Assert.That(effects.WorkMul, Is.EqualTo(workMove).Within(0.0001f));
            Assert.That(effects.MoveMul, Is.EqualTo(workMove).Within(0.0001f));
            Assert.That(effects.MaxHealthMul, Is.EqualTo(maxHealth).Within(0.0001f));
        }

        [TestCase(76f, false, 1f, 1f, true)]
        [TestCase(75f, true, 1f, 1f, true)]
        [TestCase(50f, true, 1f, 1f, true)]
        [TestCase(49f, true, 0.8f, 1f, true)]
        [TestCase(25f, true, 0.8f, 1f, true)]
        [TestCase(24f, true, 0.5f, 0.5f, false)]
        public void ThirstStepsReplaceEachOther(float hydration, bool warning, float work, float move, bool sprint)
        {
            var effects = EffectsAt(100f, hydration);

            Assert.That(effects.ThirstWarning, Is.EqualTo(warning));
            Assert.That(effects.WorkMul, Is.EqualTo(work).Within(0.0001f));
            Assert.That(effects.MoveMul, Is.EqualTo(move).Within(0.0001f));
            Assert.That(effects.AllowSprint, Is.EqualTo(sprint));
        }

        [Test]
        public void HungryAndThirstMultiplyWithTheWeightBand()
        {
            var effects = BodyEffects.For(new BodyState(75f, 56.25f, 0f, 49f, 3500f));

            Assert.That(effects.Hungry, Is.True);
            Assert.That(effects.ThirstWarning, Is.True);
            Assert.That(effects.WorkMul, Is.EqualTo(0.85f * 0.9f * 0.8f).Within(0.0001f));
            Assert.That(effects.MoveMul, Is.EqualTo(0.85f).Within(0.0001f));
        }

        [Test]
        public void SevereThirstReplacesTheWorkPenaltyAndDisablesSprint()
        {
            var effects = BodyEffects.For(new BodyState(75f, 56.25f, 0f, 24f, 3500f));

            Assert.That(effects.WorkMul, Is.EqualTo(0.85f * 0.9f * 0.5f).Within(0.0001f));
            Assert.That(effects.MoveMul, Is.EqualTo(0.85f * 0.5f).Within(0.0001f));
            Assert.That(effects.AllowSprint, Is.False);
        }

        [Test]
        public void SprintAndHealingFlagsFollowTheBand()
        {
            var healthy = EffectsAt(100f);
            Assert.That(healthy.AllowSprint, Is.True);
            Assert.That(healthy.AllowHealing, Is.True);

            var starving = EffectsAt(67f);
            Assert.That(starving.AllowSprint, Is.False);
            Assert.That(starving.AllowHealing, Is.False);

            var critical = EffectsAt(60f);
            Assert.That(critical.AllowSprint, Is.False);
            Assert.That(critical.AllowHealing, Is.False);
            Assert.That(critical.MaxHealthMul, Is.EqualTo(0.5f).Within(0.0001f));
        }

        [Test]
        public void ObeseLosesSprintOnlyOver150Percent()
        {
            var atLimit = EffectsAt(150f);
            var overLimit = EffectsAt(150.01f);

            Assert.That(atLimit.AllowSprint, Is.True);
            Assert.That(overLimit.AllowSprint, Is.False);
            Assert.That(overLimit.AllowHealing, Is.True);
        }

        [Test]
        public void UnderweightLosesSprintAtSevereThirst()
        {
            Assert.That(EffectsAt(75f, 25f).AllowSprint, Is.True);
            Assert.That(EffectsAt(75f, 24f).AllowSprint, Is.False);
        }

        private static BodyEffects EffectsAt(float percent, float hydration = 100f, float fed = 2000f)
        {
            return BodyEffects.For(new BodyState(75f, 75f * percent / 100f, fed, hydration, 3500f));
        }
    }
}
