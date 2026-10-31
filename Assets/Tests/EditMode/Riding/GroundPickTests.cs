// GroundPick tests: step-up ceiling, ignored roof, accepted kerb, all-above fallback and the empty buffer.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class GroundPickTests
    {
        private const float StepUp = 0.75f;

        [Test]
        public void SelfHeightAboveTheStep_IsExcluded()
        {
            var heights = new[] { 0f, 1.7f };

            var ok = GroundPick.Choose(heights, heights.Length, 0f, StepUp, out var chosen);

            Assert.That(ok, Is.True);
            Assert.That(chosen, Is.EqualTo(0f).Within(1e-5f));
        }

        [Test]
        public void RoofAboveTheStep_IsIgnored()
        {
            var heights = new[] { 0.2f, 4.5f };

            var ok = GroundPick.Choose(heights, heights.Length, 0f, StepUp, out var chosen);

            Assert.That(ok, Is.True);
            Assert.That(chosen, Is.EqualTo(0.2f).Within(1e-5f));
        }

        [Test]
        public void KerbWithinTheStep_IsAccepted()
        {
            var heights = new[] { 0.5f, 0f };

            var ok = GroundPick.Choose(heights, heights.Length, 0f, StepUp, out var chosen);

            Assert.That(ok, Is.True);
            Assert.That(chosen, Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void EveryHeightAboveTheStep_TakesTheLowest()
        {
            var heights = new[] { 3f, 1.5f, 2f };

            var ok = GroundPick.Choose(heights, heights.Length, 0f, StepUp, out var chosen);

            Assert.That(ok, Is.True);
            Assert.That(chosen, Is.EqualTo(1.5f).Within(1e-5f));
        }

        [Test]
        public void Empty_ReturnsFalse()
        {
            var heights = new[] { 0f };

            var ok = GroundPick.Choose(heights, 0, 0f, StepUp, out _);

            Assert.That(ok, Is.False);
        }
    }
}
