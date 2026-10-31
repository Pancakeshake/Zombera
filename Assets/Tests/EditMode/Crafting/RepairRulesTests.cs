// PLAN.md §10 repair maths: restore, ceiling decay, 0.3 floor and re-clamp.
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class RepairRulesTests
    {
        [Test]
        public void LevelOneRestoresAQuarterAndLowersTheCeilingToNinetyTwoPercent()
        {
            var result = RepairRules.Apply(0.5f, 1f, 1f);
            Assert.That(result.Condition, Is.EqualTo(0.75f).Within(1e-5f));
            Assert.That(result.MaxCondition, Is.EqualTo(0.92f).Within(1e-5f));
        }

        [Test]
        public void LevelHundredRestoresThreeQuartersWithoutDecay()
        {
            var result = RepairRules.Apply(0.5f, 1f, 100f);
            Assert.That(result.Condition, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(result.MaxCondition, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void CeilingNeverFallsBelowTheFloor()
        {
            var result = RepairRules.Apply(0.2f, 0.32f, 1f);
            Assert.That(result.MaxCondition, Is.EqualTo(0.3f).Within(1e-5f));
        }

        [Test]
        public void ConditionIsReclampedAfterTheCeilingDrops()
        {
            var result = RepairRules.Apply(0.95f, 1f, 1f);
            Assert.That(result.Condition, Is.EqualTo(0.92f).Within(1e-5f));
            Assert.That(result.MaxCondition, Is.EqualTo(0.92f).Within(1e-5f));
        }

        [Test]
        public void LoweredCeilingCanClampAnUnrepairedItem()
        {
            var result = RepairRules.Apply(0.1f, 1f, 1f);
            Assert.That(result.Condition, Is.EqualTo(0.35f).Within(1e-5f));
            Assert.That(result.MaxCondition, Is.EqualTo(0.92f).Within(1e-5f));
        }

        [Test]
        public void BrokenItemAtFloorStaysAtFloorCeiling()
        {
            var result = RepairRules.Apply(0f, 0.3f, 1f);
            Assert.That(result.Condition, Is.EqualTo(0.075f).Within(1e-5f));
            Assert.That(result.MaxCondition, Is.EqualTo(0.3f).Within(1e-5f));
        }

        [Test]
        public void InputsAreClampedToOne()
        {
            var result = RepairRules.Apply(5f, 2f, 100f);
            Assert.That(result.Condition, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(result.MaxCondition, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void NegativeLevelUsesTheUntrainedCurve()
        {
            var result = RepairRules.Apply(0.5f, 1f, -10f);
            Assert.That(result.Condition, Is.EqualTo(0.75f).Within(1e-5f));
            Assert.That(result.MaxCondition, Is.EqualTo(0.92f).Within(1e-5f));
        }

        [Test]
        public void ConditionNeverExceedsTheCeiling()
        {
            var result = RepairRules.Apply(0.99f, 0.4f, 50f);
            Assert.That(result.Condition, Is.LessThanOrEqualTo(result.MaxCondition));
        }

        [Test]
        public void RepairXpIsHalfTheCraftXp()
        {
            var recipe = new RecipeDef { Id = "repair_blade", WorkMinutes = 0f, MinLevel = 0, XpBase = 10f };
            Assert.That(RepairRules.RepairXp(recipe, 20f, 1f), Is.EqualTo(5f).Within(1e-5f));
        }
    }
}
