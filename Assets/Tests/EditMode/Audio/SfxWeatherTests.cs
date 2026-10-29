// Scope: pure tests for the A2 weather mix, the thunder scheduler and the bed fade step.

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxWeatherMixTests
    {
        private static readonly float[] RainLevels = { 0f, 0.35f, 0.7f, 1f };

        [Test]
        public void QuietWeather_IsSilentAtEveryRainLevel()
        {
            foreach (var id in new[] { "Clear", "Cloudy", "Foggy", "Snow", null })
            {
                foreach (var rain in RainLevels)
                {
                    var targets = SfxWeatherMix.Targets(id, rain);
                    Assert.That(targets.Light, Is.EqualTo(0f), id + " light @ " + rain);
                    Assert.That(targets.Heavy, Is.EqualTo(0f), id + " heavy @ " + rain);
                    Assert.That(targets.StormWind, Is.EqualTo(0f), id + " wind @ " + rain);
                    Assert.That(targets.Strikes, Is.False, id + " strikes @ " + rain);
                    Assert.That(targets.Distant, Is.False, id + " distant @ " + rain);
                }
            }
        }

        [TestCase(0f, 0f)]
        [TestCase(0.35f, 0.5f)]
        [TestCase(0.7f, 1f)]
        [TestCase(1f, 1f)]
        public void Rain_ScalesTheLightBedOnly(float rain, float expectedLight)
        {
            var targets = SfxWeatherMix.Targets("Rain", rain);
            Assert.That(targets.Light, Is.EqualTo(expectedLight).Within(0.0001f));
            Assert.That(targets.Heavy, Is.EqualTo(0f));
            Assert.That(targets.StormWind, Is.EqualTo(0f));
            Assert.That(targets.Strikes, Is.False);
            Assert.That(targets.Distant, Is.True);
        }

        [TestCase(0f, 0.6f)]
        [TestCase(0.35f, 0.6f)]
        [TestCase(0.7f, 0.7f)]
        [TestCase(1f, 1f)]
        public void Storm_FloorsHeavyRainAndEnablesThunder(float rain, float expectedHeavy)
        {
            var targets = SfxWeatherMix.Targets("Storm", rain);
            Assert.That(targets.Light, Is.EqualTo(0.3f));
            Assert.That(targets.Heavy, Is.EqualTo(expectedHeavy).Within(0.0001f));
            Assert.That(targets.StormWind, Is.EqualTo(1f));
            Assert.That(targets.Strikes, Is.True);
            Assert.That(targets.Distant, Is.True);
        }

        [TestCase(0f, 0f)]
        [TestCase(0.35f, 0.5f)]
        [TestCase(0.7f, 1f)]
        [TestCase(1f, 1f)]
        public void UnknownWeather_BehavesLikeRainWithoutThunder(float rain, float expectedLight)
        {
            var targets = SfxWeatherMix.Targets("Hail", rain);
            Assert.That(targets.Light, Is.EqualTo(expectedLight).Within(0.0001f));
            Assert.That(targets.Heavy, Is.EqualTo(0f));
            Assert.That(targets.StormWind, Is.EqualTo(0f));
            Assert.That(targets.Strikes, Is.False);
            Assert.That(targets.Distant, Is.False);
        }

        [Test]
        public void RainOutsideUnitRange_IsClamped()
        {
            Assert.That(SfxWeatherMix.Targets("Rain", -2f).Light, Is.EqualTo(0f));
            Assert.That(SfxWeatherMix.Targets("Rain", 9f).Light, Is.EqualTo(1f));
            Assert.That(SfxWeatherMix.Targets("Storm", 9f).Heavy, Is.EqualTo(1f));
        }

        [Test]
        public void WeatherIdsAreComparedOrdinally()
        {
            var lowerRain = SfxWeatherMix.Targets("rain", 0.7f);
            Assert.That(lowerRain.Light, Is.EqualTo(1f), "unknown id keeps the rain-scaled light");
            Assert.That(lowerRain.Distant, Is.False, "lowercase ids are unknown, not Rain");
            var lowerStorm = SfxWeatherMix.Targets("storm", 1f);
            Assert.That(lowerStorm.Strikes, Is.False);
            Assert.That(lowerStorm.Heavy, Is.EqualTo(0f));
        }
    }

    public sealed class SfxThunderSchedulerTests
    {
        private const float Step = 0.05f;
        private const int TenMinuteTicks = 12000;
        private const float Tolerance = 0.0001f;

        [Test]
        public void Storm_TenMinutes_HonoursEveryTimingRule()
        {
            var scheduler = new SfxThunderScheduler(new Random(20261028));
            var strikes = new List<float>();
            var distants = new List<float>();
            var elapsed = 0f;
            for (var i = 0; i < TenMinuteTicks; i++)
            {
                var thunder = scheduler.Tick(Step, true, true);
                elapsed += Step;
                if (thunder == SfxThunderEvent.Strike) strikes.Add(elapsed);
                else if (thunder == SfxThunderEvent.Distant) distants.Add(elapsed);
            }

            Assert.That(strikes.Count, Is.InRange(17, 50), "strike count");
            Assert.That(distants.Count, Is.GreaterThan(0), "distant rumble count");
            for (var i = 1; i < strikes.Count; i++)
                Assert.That(strikes[i] - strikes[i - 1], Is.GreaterThanOrEqualTo(12f - Tolerance), "strike spacing");
            foreach (var strike in strikes)
                Assert.That(strike, Is.GreaterThanOrEqualTo(12f - Tolerance), "first strike delay");
            foreach (var distant in distants)
            {
                Assert.That(distant, Is.GreaterThanOrEqualTo(12f - Tolerance), "first distant delay");
                foreach (var strike in strikes)
                {
                    Assert.That(Math.Abs(distant - strike), Is.GreaterThanOrEqualTo(4f - Tolerance),
                        "distant " + distant + " vs strike " + strike);
                }
            }
        }

        [Test]
        public void Rain_HasDistantRumblesButNoStrikes()
        {
            var scheduler = new SfxThunderScheduler(new Random(7));
            var strikes = 0;
            var distants = 0;
            for (var i = 0; i < TenMinuteTicks; i++)
            {
                var thunder = scheduler.Tick(Step, false, true);
                if (thunder == SfxThunderEvent.Strike) strikes++;
                else if (thunder == SfxThunderEvent.Distant) distants++;
            }

            Assert.That(strikes, Is.EqualTo(0));
            Assert.That(distants, Is.GreaterThan(0));
        }

        [Test]
        public void QuietWeather_ProducesNothing()
        {
            var scheduler = new SfxThunderScheduler(new Random(3));
            for (var i = 0; i < TenMinuteTicks; i++)
                Assert.That(scheduler.Tick(Step, false, false), Is.EqualTo(SfxThunderEvent.None));
        }

        [Test]
        public void ReEnabling_AlwaysWaitsOutAFreshDelay()
        {
            var scheduler = new SfxThunderScheduler(new Random(11));
            var elapsed = 0f;
            for (var i = 0; i < 400; i++)
            {
                elapsed += Step;
                Assert.That(scheduler.Tick(Step, true, true), Is.EqualTo(SfxThunderEvent.None));
            }

            Assert.That(elapsed, Is.EqualTo(20f).Within(0.01f));
            for (var i = 0; i < 100; i++) scheduler.Tick(Step, false, false);

            elapsed = 0f;
            for (var i = 0; i < 200; i++)
            {
                elapsed += Step;
                Assert.That(scheduler.Tick(Step, true, true), Is.EqualTo(SfxThunderEvent.None));
            }

            Assert.That(elapsed, Is.EqualTo(10f).Within(0.01f));
        }
    }

    public sealed class SfxWeatherFadeTests
    {
        [Test]
        public void FullFade_TakesThreeSeconds()
        {
            var gain = 0f;
            for (var i = 0; i < 180; i++) gain = SfxWeatherLayer.FadeStep(gain, 1f, 1f / 60f);
            Assert.That(gain, Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void QuarterSecond_MovesOneTwelfth()
        {
            Assert.That(SfxWeatherLayer.FadeStep(0f, 1f, 0.25f), Is.EqualTo(1f / 12f).Within(0.0001f));
        }

        [Test]
        public void Step_NeverOvershoots()
        {
            Assert.That(SfxWeatherLayer.FadeStep(0.9f, 1f, 1f), Is.EqualTo(1f));
            Assert.That(SfxWeatherLayer.FadeStep(0.1f, 0f, 1f), Is.EqualTo(0f));
            Assert.That(SfxWeatherLayer.FadeStep(0.4f, 1f, -1f), Is.EqualTo(0.4f));
        }
    }
}
