// Pure hearing rule: through-wall sound competes with the NavMesh detour ratio (diffraction).
using NUnit.Framework;
using Zombera.AI.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class PerceptionHearingRulesTests
    {
        [Test]
        public void ClearLineStaysClear()
        {
            Assert.That(PerceptionHearingRules.Combine(1f, 10f, 0f), Is.EqualTo(1f));
            Assert.That(PerceptionHearingRules.Combine(1f, 10f, 50f), Is.EqualTo(1f));
        }

        [Test]
        public void UnusablePathKeepsTheWallValue()
        {
            Assert.That(PerceptionHearingRules.Combine(0.35f, 10f, 0f), Is.EqualTo(0.35f).Within(0.0001f));
            Assert.That(PerceptionHearingRules.Combine(0.35f, 10f, -4f), Is.EqualTo(0.35f).Within(0.0001f));
        }

        [Test]
        public void DetourAroundAWallLetsSoundThrough()
        {
            // A 40 m path for a 10 m straight line reads as a quarter-strength leak around the corner.
            Assert.That(PerceptionHearingRules.Combine(0f, 10f, 40f), Is.EqualTo(0.25f).Within(0.0001f));
        }

        [Test]
        public void PathShorterThanTheLineNeverExceedsOne()
        {
            Assert.That(PerceptionHearingRules.Combine(0f, 10f, 5f), Is.EqualTo(1f));
        }

        [Test]
        public void BestOfWallAndDetourWins()
        {
            Assert.That(PerceptionHearingRules.Combine(0.5f, 10f, 100f), Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(PerceptionHearingRules.Combine(0.1f, 10f, 20f), Is.EqualTo(0.5f).Within(0.0001f));
        }

        [Test]
        public void DegenerateDistanceFallsBackToTheWallValue()
        {
            Assert.That(PerceptionHearingRules.Combine(0.2f, 0f, 30f), Is.EqualTo(0.2f).Within(0.0001f));
            Assert.That(PerceptionHearingRules.Combine(0.2f, -5f, 30f), Is.EqualTo(0.2f).Within(0.0001f));
        }
    }
}
