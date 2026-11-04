// Auto-eat triggers and the deterministic bag/storage food and water choice.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class AutoEatTests
    {
        [Test]
        public void NormalStartsEatingUnder800()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = NeedsTestSupport.State(75f, 75f, 799f, 100f, 100f);
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Normal, tuning), Is.True);

            state.FedKcal = 800f;
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Normal, tuning), Is.False);
        }

        [Test]
        public void UnderweightOnNormalEatsUntil2500()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = NeedsTestSupport.State(75f, 60f, 2000f, 100f, 3500f);
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Normal, tuning), Is.True);

            state.FedKcal = 2499f;
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Normal, tuning), Is.True);

            state.FedKcal = 2500f;
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Normal, tuning), Is.False);
        }

        [Test]
        public void PlentyEatsUntil2500()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = NeedsTestSupport.State(75f, 75f, 2000f, 100f, 3500f);
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Plenty, tuning), Is.True);

            state.FedKcal = 2500f;
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Plenty, tuning), Is.False);
        }

        [Test]
        public void HalfUsesThe800StartAndTheHalfBudget()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = NeedsTestSupport.State(75f, 60f, 799f, 100f, 100f);
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Half, tuning), Is.True);

            state.FedKcal = 2000f;
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Half, tuning), Is.False);

            state.FedKcal = 799f;
            state.IntakeBudgetKcal = 0f;
            Assert.That(AutoEatRules.WantsFood(state, RationPolicy.Half, tuning), Is.False);
        }

        [Test]
        public void WantsWaterUnder50()
        {
            var tuning = NeedsTestSupport.Tuning();
            var state = NeedsTestSupport.State(75f, 75f, 2000f, 49.9f);
            Assert.That(AutoEatRules.WantsWater(state, tuning), Is.True);

            state.Hydration = 50f;
            Assert.That(AutoEatRules.WantsWater(state, tuning), Is.False);
        }

        [Test]
        public void PickFoodPrefersBagThenKcalThenOrdinalId()
        {
            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "storage_high", Kcal = 1000f, InBag = false },
                new FoodCandidate { ItemId = "bag_low", Kcal = 100f, InBag = true }
            };

            Assert.That(AutoEatRules.PickFood(candidates), Is.EqualTo(1));

            candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "b", Kcal = 500f, InBag = true },
                new FoodCandidate { ItemId = "a", Kcal = 500f, InBag = true }
            };
            Assert.That(AutoEatRules.PickFood(candidates), Is.EqualTo(1));

            candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "low", Kcal = 100f, InBag = true },
                new FoodCandidate { ItemId = "high", Kcal = 900f, InBag = true }
            };
            Assert.That(AutoEatRules.PickFood(candidates), Is.EqualTo(1));
        }

        [Test]
        public void PickFoodSkipsNonFoodAndReturnsMinusOne()
        {
            Assert.That(AutoEatRules.PickFood(null), Is.EqualTo(-1));
            Assert.That(AutoEatRules.PickFood(new List<FoodCandidate>()), Is.EqualTo(-1));

            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "water", Kcal = 0f, WaterL = 1f },
                new FoodCandidate { ItemId = "negative", Kcal = -5f },
                new FoodCandidate { ItemId = "meal", Kcal = 250f }
            };
            Assert.That(AutoEatRules.PickFood(candidates), Is.EqualTo(2));
        }

        [Test]
        public void PickFoodIsDeterministic()
        {
            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "b", Kcal = 500f, InBag = true },
                new FoodCandidate { ItemId = "a", Kcal = 500f, InBag = true }
            };

            Assert.That(AutoEatRules.PickFood(candidates), Is.EqualTo(AutoEatRules.PickFood(candidates)));
        }

        [Test]
        public void PickWaterPrefersCleanThenBagThenLitresThenOrdinalId()
        {
            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "dirty", WaterL = 1f, Dirty = true },
                new FoodCandidate { ItemId = "clean", WaterL = 0.5f }
            };
            Assert.That(AutoEatRules.PickWater(candidates, 24f), Is.EqualTo(1));

            candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "bag_dirty", WaterL = 1f, Dirty = true, InBag = true },
                new FoodCandidate { ItemId = "storage_clean", WaterL = 1f }
            };
            Assert.That(AutoEatRules.PickWater(candidates, 20f), Is.EqualTo(1), "clean water outranks dirty water anywhere");

            candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "small", WaterL = 0.5f, InBag = true },
                new FoodCandidate { ItemId = "large", WaterL = 1f, InBag = true },
                new FoodCandidate { ItemId = "a", WaterL = 1f, InBag = true }
            };
            Assert.That(AutoEatRules.PickWater(candidates, 100f), Is.EqualTo(2));
        }

        [Test]
        public void PickWaterRejectsDirtyAtOrAbove25()
        {
            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "dirty", WaterL = 1f, Dirty = true }
            };

            Assert.That(AutoEatRules.PickWater(candidates, 25f), Is.EqualTo(-1));
            Assert.That(AutoEatRules.PickWater(candidates, 24.9f), Is.EqualTo(0));
        }

        [Test]
        public void PickWaterSkipsNonWaterAndReturnsMinusOne()
        {
            Assert.That(AutoEatRules.PickWater(null, 0f), Is.EqualTo(-1));
            Assert.That(AutoEatRules.PickWater(new List<FoodCandidate>(), 0f), Is.EqualTo(-1));

            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "crackers", Kcal = 450f },
                new FoodCandidate { ItemId = "water", WaterL = 1f }
            };
            Assert.That(AutoEatRules.PickWater(candidates, 100f), Is.EqualTo(1));
        }
    }
}
