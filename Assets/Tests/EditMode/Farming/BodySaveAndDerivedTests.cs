// Long-jump equivalence, allocation-free steps, save shape and the derived body helpers.
using NUnit.Framework;
using System;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class BodySaveAndDerivedTests
    {
        [Test]
        public void AdvanceManyOver500HoursMatches500OneHourSteps()
        {
            var tuning = NeedsTestSupport.Tuning();
            var jump = new BodyState(75f, 45.5f, 0f, 100f, 3500f);
            var step = new BodyState(75f, 45.5f, 0f, 100f, 3500f);

            var jumpDrain = BodyModel.AdvanceMany(jump, 500.0, BodyActivity.Average, RationPolicy.Normal, tuning);
            var stepDrain = 0f;
            for (var i = 0; i < 500; i++)
            {
                stepDrain += BodyModel.Advance(step, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning).HealthDrainFraction;
            }

            AssertClose(jumpDrain, stepDrain, 0.005f);
            AssertClose(jump.BodyKg, step.BodyKg, 0.005f);
            AssertClose(jump.FedKcal, step.FedKcal, 0.005f);
            AssertClose(jump.Hydration, step.Hydration, 0.005f);
            AssertClose(jump.IntakeBudgetKcal, step.IntakeBudgetKcal, 0.005f);
        }

#if !UNITY_5_3_OR_NEWER
        [Test]
        public void AdvanceAllocatesNoManagedBytes()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = NeedsTestSupport.State(75f, 75f);
            var result = BodyModel.Advance(state, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning);

            GC.GetAllocatedBytesForCurrentThread();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 256; i++)
            {
                result = BodyModel.Advance(state, 1.0, BodyActivity.Average, RationPolicy.Normal, tuning);
            }

            var after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0L));
            Assert.That(result.HealthDrainFraction, Is.GreaterThanOrEqualTo(0f));
        }

        [Test]
        public void EffectsLookupAllocatesNoManagedBytes()
        {
            var state = NeedsTestSupport.State(75f, 60f, 0f, 40f);
            var effects = BodyEffects.For(state);

            GC.GetAllocatedBytesForCurrentThread();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 256; i++)
            {
                effects = BodyEffects.For(state);
            }

            var after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0L));
            Assert.That(effects.WorkMul, Is.GreaterThan(0f));
        }
#endif

        [Test]
        public void SaveRoundTripPreservesEveryValue()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = new BodyState(70f, 66f, 1234f, 42f, 987f);

            var save = new BodySaveData().ToSave(state);
            var restored = BodySaveData.FromSave(save, 80f, tuning);

            Assert.That(save.hasBody, Is.True);
            Assert.That(restored.HealthyKg, Is.EqualTo(70f));
            Assert.That(restored.BodyKg, Is.EqualTo(66f));
            Assert.That(restored.FedKcal, Is.EqualTo(1234f));
            Assert.That(restored.Hydration, Is.EqualTo(42f));
            Assert.That(restored.IntakeBudgetKcal, Is.EqualTo(987f));
        }

        [Test]
        public void OldSaveUsesFallbackHealthyWeightAnd75Hydration()
        {
            var tuning = NeedsTestSupport.Tuning();
            var fromNull = BodySaveData.FromSave(null, 82f, tuning);

            Assert.That(fromNull.HealthyKg, Is.EqualTo(82f));
            Assert.That(fromNull.BodyKg, Is.EqualTo(82f));
            Assert.That(fromNull.FedKcal, Is.EqualTo(1250f));
            Assert.That(fromNull.Hydration, Is.EqualTo(75f));
            Assert.That(fromNull.IntakeBudgetKcal, Is.EqualTo(3500f));

            var old = new BodySaveData
            {
                hasBody = false,
                healthyKg = 1f,
                bodyKg = 1f,
                fedKcal = 1f,
                hydration = 1f,
                intakeBudgetKcal = 1f
            };
            var fromOld = BodySaveData.FromSave(old, 82f, tuning);
            Assert.That(fromOld.HealthyKg, Is.EqualTo(82f));
            Assert.That(fromOld.BodyKg, Is.EqualTo(82f));
            Assert.That(fromOld.FedKcal, Is.EqualTo(1250f));
            Assert.That(fromOld.Hydration, Is.EqualTo(75f));
        }

        [TestCase(0, 1f)]
        [TestCase(50, 0.875f)]
        [TestCase(100, 0.75f)]
        [TestCase(-5, 1f)]
        [TestCase(200, 0.75f)]
        public void DialogueHungerMapsToHealthyPercent(int hunger, float expected)
        {
            Assert.That(DerivedBody.PercentFromDialogueHunger(hunger), Is.EqualTo(expected).Within(0.0001f));
        }

        [TestCase(0f, 0f, 0f, 55f)]
        [TestCase(1f, 1f, 1f, 100f)]
        [TestCase(0.5f, 0.5f, 0.5f, 77.5f)]
        [TestCase(2f, 2f, 2f, 100f)]
        [TestCase(-1f, -1f, -1f, 55f)]
        public void HealthyWeightFromDnaIsClamped(float height, float upper, float lower, float expected)
        {
            Assert.That(DerivedBody.HealthyKgFromDna(height, upper, lower), Is.EqualTo(expected).Within(0.0001f));
        }

        [Test]
        public void RecruitStartsFromDialogueWeightWithHalfFedAnd50Hydration()
        {
            var tuning = NeedsTestSupport.Tuning();
            var recruit = DerivedBody.ForRecruit(80f, 100, tuning);

            Assert.That(recruit.HealthyKg, Is.EqualTo(80f));
            Assert.That(recruit.BodyKg, Is.EqualTo(60f).Within(0.0001f));
            Assert.That(recruit.FedKcal, Is.EqualTo(1250f));
            Assert.That(recruit.Hydration, Is.EqualTo(50f));
            Assert.That(recruit.IntakeBudgetKcal, Is.EqualTo(3500f));

            Assert.That(DerivedBody.ForRecruit(80f, 0, tuning).BodyKg, Is.EqualTo(80f).Within(0.0001f));
        }

        [Test]
        public void EatClampsToFedCapBudgetAndHydrationCap()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = new BodyState(75f, 75f, 2400f, 95f, 100f);
            var food = new FoodValue("test", 400f, 0.5f, false);

            BodyModel.Eat(state, in food, tuning);

            Assert.That(state.FedKcal, Is.EqualTo(2500f));
            Assert.That(state.IntakeBudgetKcal, Is.EqualTo(0f));
            Assert.That(state.Hydration, Is.EqualTo(100f));

            var spend = new BodyState(75f, 75f, 1000f, 50f, 100f);
            BodyModel.Eat(spend, in food, tuning);
            Assert.That(spend.FedKcal, Is.EqualTo(1100f));
            Assert.That(spend.IntakeBudgetKcal, Is.EqualTo(0f));
        }

        [Test]
        public void DrinksWithNoKcalNeverSpendBudget()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = new BodyState(75f, 75f, 2000f, 50f, 0f);
            var water = new FoodValue("food_water", 0f, 1f, false);

            BodyModel.Eat(state, in water, tuning);

            Assert.That(state.FedKcal, Is.EqualTo(2000f));
            Assert.That(state.IntakeBudgetKcal, Is.EqualTo(0f));
            Assert.That(state.Hydration, Is.EqualTo(60f));
        }

        private static void AssertClose(float actual, float expected, float relative)
        {
            var tolerance = Math.Abs(expected) * relative + 0.0001f;
            Assert.That(actual, Is.EqualTo(expected).Within(tolerance));
        }
    }
}
