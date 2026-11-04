// Death and thirst clocks: the shipped numbers reproduce the plan's survival times, and food or water stops the drain.
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class BodyDeathTests
    {
        [Test]
        public void AverageTimeToDeathIsAbout66Days()
        {
            var days = NeedsTestSupport.DaysToDeath(75f, BodyActivity.Average, true);
            Assert.That(days, Is.EqualTo(66f).Within(66f * 0.05f));
        }

        [Test]
        public void RestTimeToDeathIsAbout78Days()
        {
            var days = NeedsTestSupport.DaysToDeath(75f, BodyActivity.Rest, true);
            Assert.That(days, Is.EqualTo(78f).Within(78f * 0.05f));
        }

        [Test]
        public void WorkTimeToDeathIsAbout47Days()
        {
            var days = NeedsTestSupport.DaysToDeath(75f, BodyActivity.Work, true);
            Assert.That(days, Is.EqualTo(47f).Within(47f * 0.05f));
        }

        [Test]
        public void HeavierPersonLastsLongerThanLighterPerson()
        {
            var heavy = NeedsTestSupport.DaysToDeath(100f, BodyActivity.Average, true);
            var light = NeedsTestSupport.DaysToDeath(55f, BodyActivity.Average, true);

            Assert.That(heavy, Is.GreaterThan(light));
        }

        [Test]
        public void PercentThresholdsAreRelativeToOwnHealthyWeight()
        {
            var state = NeedsTestSupport.State(90f, 81f);

            Assert.That(BodyModel.PercentOfHealthy(state), Is.EqualTo(90f).Within(0.001f));
            Assert.That(BodyEffects.For(state).Band, Is.EqualTo(WeightBand.Healthy));

            state.BodyKg = 72f;
            Assert.That(BodyModel.PercentOfHealthy(state), Is.EqualTo(80f).Within(0.001f));
            Assert.That(BodyEffects.For(state).Band, Is.EqualTo(WeightBand.Thin));

            state.BodyKg = 63f;
            Assert.That(BodyModel.PercentOfHealthy(state), Is.EqualTo(70f).Within(0.001f));
            Assert.That(BodyEffects.For(state).Band, Is.EqualTo(WeightBand.Underweight));

            state.BodyKg = 54f;
            Assert.That(BodyModel.PercentOfHealthy(state), Is.EqualTo(60f).Within(0.001f));
            Assert.That(BodyEffects.For(state).Band, Is.EqualTo(WeightBand.Critical));
        }

        [Test]
        public void AverageThirstDeathIsAboutFourAndQuarterDays()
        {
            var days = NeedsTestSupport.DaysToThirstDeath(BodyActivity.Average);
            Assert.That(days, Is.EqualTo(4.25f).Within(4.25f * 0.05f));
        }

        [Test]
        public void RestThirstDeathIsAboutFiveAndQuarterDays()
        {
            var days = NeedsTestSupport.DaysToThirstDeath(BodyActivity.Rest);
            Assert.That(days, Is.EqualTo(5.25f).Within(5.25f * 0.05f));
        }

        [Test]
        public void WorkThirstDeathIsAboutThreePointOneDays()
        {
            var days = NeedsTestSupport.DaysToThirstDeath(BodyActivity.Work);
            Assert.That(days, Is.EqualTo(3.1f).Within(3.1f * 0.05f));
        }

        [Test]
        public void EatingAtDeathThresholdStopsStarvationDrain()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = new BodyState(75f, 45f, 0f, 100f, 3500f);
            var before = BodyModel.Advance(state, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning);
            Assert.That(before.HealthDrainFraction, Is.GreaterThan(0f));

            var food = new FoodValue("food_canned", 400f, 0.1f, false);
            BodyModel.Eat(state, in food, tuning);
            var after = BodyModel.Advance(state, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning);

            Assert.That(after.HealthDrainFraction, Is.EqualTo(0f));
        }

        [Test]
        public void DrinkingAtZeroStopsThirstDrain()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = new BodyState(75f, 75f, 2000f, 0f, 3500f);
            var before = BodyModel.Advance(state, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning);
            Assert.That(before.HealthDrainFraction, Is.GreaterThan(0f));

            var water = new FoodValue("food_water", 0f, 1f, false);
            BodyModel.Eat(state, in water, tuning);
            var after = BodyModel.Advance(state, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning);

            Assert.That(after.HealthDrainFraction, Is.EqualTo(0f));
        }
    }
}
