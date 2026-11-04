// The pure body-choice helpers added with the Unity side: activity band, food candidates,
// the meal-quality seam and the DNA healthy weight.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class BodyChoiceTests
    {
        [Test]
        public void AJobIsWorkEvenWhileMoving()
        {
            Assert.That(BodyActivityRules.Choose(true, true), Is.EqualTo(BodyActivity.Work));
            Assert.That(BodyActivityRules.Choose(true, false), Is.EqualTo(BodyActivity.Work));
        }

        [Test]
        public void NoJobIsAverageWhileMovingAndRestOtherwise()
        {
            Assert.That(BodyActivityRules.Choose(false, true), Is.EqualTo(BodyActivity.Average));
            Assert.That(BodyActivityRules.Choose(false, false), Is.EqualTo(BodyActivity.Rest));
        }

        [Test]
        public void AShippedFoodBecomesACandidateWithItsTableValues()
        {
            var foods = NeedsTestSupport.Foods();

            Assert.That(FoodCandidateRules.TryCreate(foods, "food_canned", true, out var canned), Is.True);
            Assert.That(canned.ItemId, Is.EqualTo("food_canned"));
            Assert.That(canned.Kcal, Is.EqualTo(400f).Within(0.001f));
            Assert.That(canned.WaterL, Is.EqualTo(0.1f).Within(0.001f));
            Assert.That(canned.Dirty, Is.False);
            Assert.That(canned.InBag, Is.True);
        }

        [Test]
        public void DirtyWaterKeepsItsFlagAndIsNeverInTheBagByDefault()
        {
            var foods = NeedsTestSupport.Foods();

            Assert.That(FoodCandidateRules.TryCreate(foods, "mat_dirty_water", false, out var water), Is.True);
            Assert.That(water.Dirty, Is.True);
            Assert.That(water.WaterL, Is.EqualTo(1f).Within(0.001f));
            Assert.That(water.InBag, Is.False);
        }

        [Test]
        public void AnUnknownIdIsNotACandidate()
        {
            var foods = NeedsTestSupport.Foods();

            Assert.That(FoodCandidateRules.TryCreate(foods, "tool_knife", true, out var candidate), Is.False);
            Assert.That(candidate.ItemId, Is.Null);
            Assert.That(FoodCandidateRules.TryCreate(null, "food_canned", true, out _), Is.False);
        }

        [Test]
        public void EveryShippedFoodRowCanBecomeACandidate()
        {
            var foods = NeedsTestSupport.Foods();
            Assert.That(foods.Count, Is.GreaterThan(0));

            for (var i = 0; i < foods.All.Count; i++)
            {
                var id = foods.All[i].Id;
                Assert.That(FoodCandidateRules.TryCreate(foods, id, false, out var candidate), Is.True, id);
                Assert.That(candidate.Kcal, Is.EqualTo(foods.All[i].Kcal).Within(0.001f), id);
            }
        }

        [Test]
        public void CandidateSelectionStillPrefersTheBagAndAvoidsDirtyWaterAbove25()
        {
            var foods = NeedsTestSupport.Foods();
            var candidates = new List<FoodCandidate>();
            Assert.That(FoodCandidateRules.TryCreate(foods, "food_canned", false, out var stored), Is.True);
            Assert.That(FoodCandidateRules.TryCreate(foods, "food_crackers", true, out var bagged), Is.True);
            candidates.Add(stored);
            candidates.Add(bagged);

            Assert.That(AutoEatRules.PickFood(candidates), Is.EqualTo(1), "bag food wins even with fewer kcal");

            Assert.That(FoodCandidateRules.TryCreate(foods, "mat_dirty_water", false, out var dirty), Is.True);
            var dirtyOnly = new List<FoodCandidate> { dirty };
            Assert.That(AutoEatRules.PickWater(dirtyOnly, 80f), Is.EqualTo(-1), "dirty water is refused while hydrated");
            Assert.That(AutoEatRules.PickWater(dirtyOnly, 10f), Is.EqualTo(0), "and taken when desperate");
        }

        [Test]
        public void MealQualityIsOneForEveryTierWhileCoreCraftingIsAbsent()
        {
            for (var tier = 0; tier <= 5; tier++)
            {
                Assert.That(FoodCandidateRules.MealQualityMultiplier(tier), Is.EqualTo(1f).Within(0.0001f));
            }
        }

        [Test]
        public void NoDnaMeansTheFlatSeventyFiveKilos()
        {
            Assert.That(DerivedBody.HealthyKg(false, 0.9f, 0.9f, 0.9f),
                Is.EqualTo(DerivedBody.DefaultHealthyKg).Within(0.001f));
        }

        [Test]
        public void DnaWeightMatchesTheDerivedFormula()
        {
            var expected = DerivedBody.HealthyKgFromDna(0.6f, 0.7f, 0.4f);

            Assert.That(DerivedBody.HealthyKg(true, 0.6f, 0.7f, 0.4f), Is.EqualTo(expected).Within(0.001f));
        }

        [Test]
        public void DnaWeightClampsOutOfRangeValues()
        {
            var clamped = DerivedBody.HealthyKgFromDna(1f, 1f, 1f);

            Assert.That(DerivedBody.HealthyKg(true, 4f, 4f, 4f), Is.EqualTo(clamped).Within(0.001f));
            Assert.That(DerivedBody.HealthyKg(true, -2f, -2f, -2f),
                Is.EqualTo(DerivedBody.HealthyKgFromDna(0f, 0f, 0f)).Within(0.001f));
        }

        [Test]
        public void DnaWeightStaysInsideTheDocumentedRange()
        {
            Assert.That(DerivedBody.HealthyKg(true, 0f, 0f, 0f), Is.EqualTo(55f).Within(0.001f));
            Assert.That(DerivedBody.HealthyKg(true, 1f, 1f, 1f), Is.EqualTo(100f).Within(0.001f));
        }
    }
}
