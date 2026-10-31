// PLAN.md §5: repeat-craft falloff schedule, reset on a different recipe, and no idle timer.
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class RepeatCraftFalloffTests
    {
        [Test]
        public void FirstCompletionOfARecipeIsFullXp()
        {
            var falloff = new RepeatCraftFalloff();
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void ConsecutiveCompletionsUseTargetScheduleAndFloor()
        {
            var falloff = new RepeatCraftFalloff();
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(0.3f).Within(1e-5f));
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(0.1f).Within(1e-5f));
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(0.1f).Within(1e-5f));
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(0.1f).Within(1e-5f));
        }

        [Test]
        public void DifferentRecipeResetsTheRing()
        {
            var falloff = new RepeatCraftFalloff();
            falloff.NextMultiplier("recipe_a");
            falloff.NextMultiplier("recipe_a");
            Assert.That(falloff.NextMultiplier("recipe_b"), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(falloff.NextMultiplier("recipe_b"), Is.EqualTo(0.6f).Within(1e-5f));
        }

        [Test]
        public void ReturningToTheOriginalRecipeAlsoResets()
        {
            var falloff = new RepeatCraftFalloff();
            falloff.NextMultiplier("recipe_a");
            falloff.NextMultiplier("recipe_a");
            falloff.NextMultiplier("recipe_b");
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void NoIdleTimerResetsTheRingAndLongBillsKeepTheFloor()
        {
            var falloff = new RepeatCraftFalloff();
            for (var i = 0; i < 5; i++)
            {
                falloff.NextMultiplier("recipe_a");
            }

            // There is deliberately no clock parameter: repeated calls can never regain the bonus,
            // and the 10% floor means a long Count bill still trains slowly instead of awarding 0.
            for (var i = 0; i < 20; i++)
            {
                Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(0.1f).Within(1e-5f));
            }
        }

        [Test]
        public void CurrentRecipeAndCountAreObservable()
        {
            var falloff = new RepeatCraftFalloff();
            falloff.NextMultiplier("recipe_a");
            falloff.NextMultiplier("recipe_a");
            Assert.That(falloff.CurrentRecipeId, Is.EqualTo("recipe_a"));
            Assert.That(falloff.CurrentCount, Is.EqualTo(2));
        }

        [Test]
        public void ResetForgetsTheRing()
        {
            var falloff = new RepeatCraftFalloff();
            falloff.NextMultiplier("recipe_a");
            falloff.Reset();
            Assert.That(falloff.NextMultiplier("recipe_a"), Is.EqualTo(1f).Within(1e-5f));
        }

        [TestCase(1, 1f)]
        [TestCase(2, 0.6f)]
        [TestCase(3, 0.3f)]
        [TestCase(4, 0.1f)]
        [TestCase(5, 0.1f)]
        [TestCase(9, 0.1f)]
        [TestCase(100, 0.1f)]
        public void StaticScheduleMatchesTargetFalloffAndFloors(int repeat, float expected)
        {
            Assert.That(RepeatCraftFalloff.MultiplierForRepeat(repeat), Is.EqualTo(expected).Within(1e-5f));
        }
    }
}
