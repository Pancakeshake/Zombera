// Long-run feeding: stable weight, recovery, and the Half and Plenty ration behaviours.
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class BodyStabilityTests
    {
        [Test]
        public void NormalWithUnlimitedFoodStaysWithinOnePercentFor200Days()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = NeedsTestSupport.State(75f, 75f, 2000f);
            var food = new FoodValue("meal", 100f, 0f, false);
            var eats = 0;
            for (var hour = 0; hour < 200 * 24; hour++)
            {
                state.Hydration = 100f;
                BodyModel.Advance(state, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning);
                while (AutoEatRules.WantsFood(state, RationPolicy.Normal, tuning))
                {
                    BodyModel.Eat(state, in food, tuning);
                    eats++;
                }
            }

            Assert.That(eats, Is.GreaterThan(100));
            Assert.That(state.BodyKg, Is.EqualTo(75f).Within(0.75f));
        }

        [Test]
        public void RecoveryFrom60To75Takes30To50Days()
        {
            var state = NeedsTestSupport.State(75f, 60f, 1250f);
            var days = NeedsTestSupport.DaysToReachWeight(state, RationPolicy.Normal, 75f, 500f, 200);

            Assert.That(days, Is.InRange(30f, 50f));
            Assert.That(state.BodyKg, Is.EqualTo(75f).Within(2f));
        }

        [Test]
        public void RecoveryStopsNearHealthyAndDoesNotOvershoot()
        {
            var state = NeedsTestSupport.State(75f, 60f, 1250f);
            var days = NeedsTestSupport.DaysToReachWeight(state, RationPolicy.Normal, 75f, 500f, 200);
            Assert.That(days, Is.GreaterThan(0f));

            var atRecovery = state.BodyKg;
            NeedsTestSupport.Feed(state, RationPolicy.Normal, 100f, 500f);

            Assert.That(state.BodyKg, Is.LessThanOrEqualTo(75f + 2f));
            Assert.That(state.BodyKg, Is.EqualTo(atRecovery).Within(0.1f));
        }

        [Test]
        public void HalfRationLosesWeightWithUnlimitedFood()
        {
            var state = NeedsTestSupport.State(75f, 75f, 2500f, 100f, 1000f);
            NeedsTestSupport.Feed(state, RationPolicy.Half, 60f, 500f);

            Assert.That(state.BodyKg, Is.LessThan(74f));
        }

        [Test]
        public void PlentyGainsAboveHealthySlowerThanRecovery()
        {
            var recovery = NeedsTestSupport.State(75f, 60f, 1250f);
            var recoveryDays = NeedsTestSupport.DaysToReachWeight(recovery, RationPolicy.Normal, 75f, 500f, 200);
            Assert.That(recoveryDays, Is.GreaterThan(0f));

            var plenty = NeedsTestSupport.State(75f, 75f, 2000f);
            NeedsTestSupport.Feed(plenty, RationPolicy.Plenty, 60f, 500f);

            var plentyRate = (plenty.BodyKg - 75f) / 60f;
            var recoveryRate = 15f / recoveryDays;
            Assert.That(plenty.BodyKg, Is.GreaterThan(80f));
            Assert.That(plentyRate, Is.LessThan(recoveryRate));
        }
    }
}
