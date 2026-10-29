// Sun curve, moon floor, indoor damping and point-light sampling.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class LightModelTests
    {
        [Test]
        public void NoonIsFullDaylight()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(LightModel.SunAtHour(12f, tuning), Is.EqualTo(1f).Within(PerceptionTestKit.Epsilon));
            Assert.That(LightModel.AmbientAt(12f, false, tuning), Is.EqualTo(1f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void LateNightSitsOnMoonlightFloor()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(LightModel.SunAtHour(23f, tuning), Is.EqualTo(0f).Within(PerceptionTestKit.Epsilon));
            Assert.That(LightModel.AmbientAt(23f, false, tuning), Is.EqualTo(tuning.MoonlightFloor).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void SixInTheMorningIsBetweenMoonAndNoon()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            float ambient = LightModel.AmbientAt(6f, false, tuning);

            Assert.That(ambient, Is.GreaterThan(tuning.MoonlightFloor));
            Assert.That(ambient, Is.LessThan(1f));
        }

        [Test]
        public void HourWrapsModuloTwentyFour()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(LightModel.SunAtHour(36f, tuning), Is.EqualTo(LightModel.SunAtHour(12f, tuning)).Within(PerceptionTestKit.Epsilon));
            Assert.That(LightModel.SunAtHour(-12f, tuning), Is.EqualTo(LightModel.SunAtHour(12f, tuning)).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void IndoorsIsDampedButNeverBlack()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            float noonOutdoor = LightModel.AmbientAt(12f, false, tuning);
            float noonIndoor = LightModel.AmbientAt(12f, true, tuning);
            float nightIndoor = LightModel.AmbientAt(23f, true, tuning);

            Assert.That(noonIndoor, Is.EqualTo(noonOutdoor * tuning.IndoorAmbientFactor).Within(PerceptionTestKit.Epsilon));
            Assert.That(noonIndoor, Is.LessThan(noonOutdoor));
            Assert.That(nightIndoor, Is.EqualTo(tuning.MoonlightFloor * 0.5f).Within(PerceptionTestKit.Epsilon));
            Assert.That(nightIndoor, Is.GreaterThan(0f));
        }

        [Test]
        public void PointLightContributionFallsWithDistanceAndHighestLightWins()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var lights = new[]
            {
                new PointLight { Position = new PVec2(5f, 0f), Radius = 10f, Intensity01 = 1f },
                new PointLight { Position = new PVec2(9f, 0f), Radius = 10f, Intensity01 = 0.8f },
                new PointLight { Position = new PVec2(0f, 30f), Radius = 10f, Intensity01 = 1f }
            };

            float atOrigin = LightModel.LightAt(new PVec2(0f, 0f), 0.1f, lights);
            float farAway = LightModel.LightAt(new PVec2(30f, 0f), 0.1f, lights);

            Assert.That(atOrigin, Is.EqualTo(0.5f).Within(PerceptionTestKit.Epsilon));
            Assert.That(farAway, Is.EqualTo(0.1f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void AmbientWinsWhenItIsStrongerThanNearbyLights()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var lights = new[] { new PointLight { Position = new PVec2(9f, 0f), Radius = 10f, Intensity01 = 0.5f } };

            float light = LightModel.LightAt(new PVec2(0f, 0f), 0.9f, lights);

            Assert.That(light, Is.EqualTo(0.9f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void ZeroRadiusAndZeroIntensityLightsAreIgnored()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var lights = new[]
            {
                new PointLight { Position = new PVec2(0f, 0f), Radius = 0f, Intensity01 = 1f },
                new PointLight { Position = new PVec2(0f, 0f), Radius = 10f, Intensity01 = 0f }
            };

            Assert.That(LightModel.LightAt(new PVec2(0f, 0f), 0.2f, lights), Is.EqualTo(0.2f).Within(PerceptionTestKit.Epsilon));
        }
    }
}
