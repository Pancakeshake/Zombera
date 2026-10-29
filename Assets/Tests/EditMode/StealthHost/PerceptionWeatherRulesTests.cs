// Pure weather rules added by P2D: fog caps sight range and visibility, rain masks footsteps only.
using NUnit.Framework;
using Zombera.AI.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class PerceptionWeatherRulesTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void ClearAirLeavesSightUnchanged()
        {
            // Clear publishes ~300 m, far beyond both the fog reference and any observer range.
            Assert.That(PerceptionWeatherRules.FogFactor(300f, true), Is.EqualTo(1f));
            Assert.That(PerceptionWeatherRules.ClampSightRange(20f, 300f, true), Is.EqualTo(20f));
        }

        [Test]
        public void FoggyVisibilityCostsSixtyPercentAndCapsTheRange()
        {
            // Foggy publishes ~60 m: 60 / 150 = 0.4, the floor of the fog factor.
            Assert.That(PerceptionWeatherRules.FogFactor(60f, true),
                Is.EqualTo(PerceptionWeatherRules.MinFogFactor).Within(Tolerance));
            Assert.That(PerceptionWeatherRules.ClampSightRange(20f, 60f, true), Is.LessThanOrEqualTo(60f));
            Assert.That(PerceptionWeatherRules.ClampSightRange(80f, 60f, true), Is.EqualTo(60f));
        }

        [Test]
        public void StormVisibilityLandsAtZeroPointEight()
        {
            // The PLAN's measured Storm profile is ~120 m: 120 / 150 = 0.8.
            Assert.That(PerceptionWeatherRules.FogFactor(120f, true), Is.EqualTo(0.8f).Within(Tolerance));
        }

        [Test]
        public void FogFactorNeverDropsBelowTheFloor()
        {
            Assert.That(PerceptionWeatherRules.FogFactor(10f, true),
                Is.EqualTo(PerceptionWeatherRules.MinFogFactor).Within(Tolerance));
        }

        [Test]
        public void UnpublishedWeatherIgnoresTheDefaultVisibility()
        {
            Assert.That(PerceptionWeatherRules.FogFactor(60f, false), Is.EqualTo(1f));
            Assert.That(PerceptionWeatherRules.ClampSightRange(20f, 60f, false), Is.EqualTo(20f));
        }

        [Test]
        public void RainScalesFootstepsFromOneToZeroPointSeven()
        {
            Assert.That(PerceptionWeatherRules.RainFootstepScale(0f), Is.EqualTo(1f));
            Assert.That(PerceptionWeatherRules.RainFootstepScale(1f),
                Is.EqualTo(PerceptionWeatherRules.MinRainFootstepScale).Within(Tolerance));
            Assert.That(PerceptionWeatherRules.RainFootstepScale(0.5f), Is.EqualTo(0.85f).Within(Tolerance));
        }

        [Test]
        public void RainOutsideItsRangeIsClamped()
        {
            Assert.That(PerceptionWeatherRules.RainFootstepScale(-1f), Is.EqualTo(1f));
            Assert.That(PerceptionWeatherRules.RainFootstepScale(2f),
                Is.EqualTo(PerceptionWeatherRules.MinRainFootstepScale).Within(Tolerance));
        }
    }
}
