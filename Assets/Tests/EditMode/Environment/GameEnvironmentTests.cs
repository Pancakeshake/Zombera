// GameEnvironmentTests.cs
// EditMode coverage for the read-only environment surface: publish/event semantics and reset.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core.Environment;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class GameEnvironmentTests
    {
        private const float Tolerance = 1e-4f;

        [SetUp]
        public void SetUp()
        {
            GameEnvironment.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            GameEnvironment.ResetForTests();
        }

        [Test]
        public void Defaults_BeforeAnyPublish()
        {
            Assert.AreEqual(0f, GameEnvironment.Hour, Tolerance);
            Assert.AreEqual(0, GameEnvironment.DayNumber);
            Assert.AreEqual("Clear", GameEnvironment.WeatherId);
            Assert.AreEqual(0f, GameEnvironment.Rain01, Tolerance);
            Assert.AreEqual(0f, GameEnvironment.FogDensity, Tolerance);
            Assert.AreEqual(0f, GameEnvironment.LightDim01, Tolerance);
            Assert.AreEqual(WorldLightMath.ReferenceVisibilityMeters, GameEnvironment.VisibilityMeters, Tolerance);
            Assert.AreEqual(1f, GameEnvironment.Visibility01, Tolerance);
            Assert.AreEqual(WorldLightMath.MoonlightFloor, GameEnvironment.AmbientLight01, Tolerance);
            Assert.IsFalse(GameEnvironment.HasClock);
            Assert.IsFalse(GameEnvironment.HasWeather);
        }

        [Test]
        public void PublishClock_SetsStateAndRaisesAdvance()
        {
            var deltas = new List<float>();
            GameEnvironment.GameHoursAdvanced += deltas.Add;

            GameEnvironment.PublishClock(7.5f, 3, 0.25f);

            Assert.AreEqual(7.5f, GameEnvironment.Hour, Tolerance);
            Assert.AreEqual(3, GameEnvironment.DayNumber);
            Assert.IsTrue(GameEnvironment.HasClock);
            Assert.AreEqual(WorldLightMath.Ambient01(7.5f, 0f), GameEnvironment.AmbientLight01, Tolerance);
            CollectionAssert.AreEqual(new[] { 0.25f }, deltas);
        }

        [Test]
        public void PublishClock_ZeroDelta_DoesNotRaiseAdvance()
        {
            var count = 0;
            GameEnvironment.GameHoursAdvanced += _ => count++;

            GameEnvironment.PublishClock(8f, 3, 0f);

            Assert.AreEqual(0, count);
        }

        [Test]
        public void PublishClock_NegativeDelta_DoesNotRaiseAdvance()
        {
            var count = 0;
            GameEnvironment.GameHoursAdvanced += _ => count++;

            GameEnvironment.PublishClock(8f, 3, -0.5f);

            Assert.AreEqual(0, count);
        }

        [Test]
        public void PublishClock_RecomputesAmbient()
        {
            GameEnvironment.PublishClock(12f, 1, 0f);
            Assert.AreEqual(1f, GameEnvironment.AmbientLight01, Tolerance);

            GameEnvironment.PublishClock(0f, 1, 0f);
            Assert.AreEqual(WorldLightMath.MoonlightFloor, GameEnvironment.AmbientLight01, Tolerance);
        }

        [Test]
        public void PublishClockJump_SetsStateAndRaisesJumpOnly()
        {
            var jumps = 0;
            var advances = 0;
            GameEnvironment.ClockJumped += () => jumps++;
            GameEnvironment.GameHoursAdvanced += _ => advances++;

            GameEnvironment.PublishClockJump(18f, 2);

            Assert.AreEqual(18f, GameEnvironment.Hour, Tolerance);
            Assert.AreEqual(2, GameEnvironment.DayNumber);
            Assert.IsTrue(GameEnvironment.HasClock);
            Assert.AreEqual(1, jumps);
            Assert.AreEqual(0, advances);
            Assert.AreEqual(WorldLightMath.Ambient01(18f, 0f), GameEnvironment.AmbientLight01, Tolerance);
        }

        [Test]
        public void RequestClockResync_RaisesSubscribersAndReportsOwner()
        {
            var count = 0;
            Action handler = () => count++;

            Assert.IsFalse(GameEnvironment.HasClockOwner);

            GameEnvironment.ClockResyncRequested += handler;
            Assert.IsTrue(GameEnvironment.HasClockOwner);

            GameEnvironment.RequestClockResync();
            GameEnvironment.RequestClockResync();
            Assert.AreEqual(2, count);

            GameEnvironment.ClockResyncRequested -= handler;
            Assert.IsFalse(GameEnvironment.HasClockOwner);

            GameEnvironment.RequestClockResync();
            Assert.AreEqual(2, count);
        }

        [Test]
        public void PublishWeather_RaisesOnlyOnChange()
        {
            var ids = new List<string>();
            GameEnvironment.WeatherChanged += ids.Add;

            GameEnvironment.PublishWeather("Storm", 1f, 1f);
            Assert.AreEqual(1, ids.Count);
            Assert.AreEqual("Storm", ids[0]);
            Assert.AreEqual("Storm", GameEnvironment.WeatherId);
            Assert.AreEqual(1f, GameEnvironment.Rain01, Tolerance);
            Assert.AreEqual(1f, GameEnvironment.LightDim01, Tolerance);
            Assert.IsTrue(GameEnvironment.HasWeather);

            GameEnvironment.PublishWeather("Storm", 0.2f, 0.2f);
            Assert.AreEqual(1, ids.Count);
            Assert.AreEqual(0.2f, GameEnvironment.Rain01, Tolerance);
            Assert.AreEqual(0.2f, GameEnvironment.LightDim01, Tolerance);

            GameEnvironment.PublishWeather("Clear", 0f, 0f);
            Assert.AreEqual(2, ids.Count);
            Assert.AreEqual("Clear", ids[1]);
        }

        [Test]
        public void PublishWeather_FirstClearPublish_DoesNotRaise()
        {
            var count = 0;
            GameEnvironment.WeatherChanged += _ => count++;

            GameEnvironment.PublishWeather("Clear", 0f, 0f);

            Assert.AreEqual(0, count);
            Assert.IsTrue(GameEnvironment.HasWeather);
        }

        [Test]
        public void PublishWeather_RecomputesAmbient()
        {
            GameEnvironment.PublishClock(12f, 1, 0f);
            GameEnvironment.PublishWeather("Storm", 0f, 0f);
            Assert.AreEqual(1f, GameEnvironment.AmbientLight01, Tolerance);

            GameEnvironment.PublishWeather("Storm", 0f, 1f);
            Assert.AreEqual(WorldLightMath.MoonlightFloor * 0.5f, GameEnvironment.AmbientLight01, Tolerance);
        }

        [Test]
        public void PublishFog_SetsValuesAndClampsVisibility01()
        {
            GameEnvironment.PublishFog(0.673f, 493.6f);

            Assert.AreEqual(0.673f, GameEnvironment.FogDensity, Tolerance);
            Assert.AreEqual(493.6f, GameEnvironment.VisibilityMeters, 0.1f);
            Assert.AreEqual(WorldLightMath.Visibility01(493.6f), GameEnvironment.Visibility01, Tolerance);

            GameEnvironment.PublishFog(0f, 10f);
            Assert.AreEqual(0.05f, GameEnvironment.Visibility01, Tolerance);

            GameEnvironment.PublishFog(0f, float.PositiveInfinity);
            Assert.AreEqual(1f, GameEnvironment.Visibility01, Tolerance);
        }

        [Test]
        public void SampleLight01_ReturnsGlobalAmbientRegardlessOfPosition()
        {
            Assert.AreEqual(WorldLightMath.MoonlightFloor, GameEnvironment.SampleLight01(0f, 0f, 0f), Tolerance);

            GameEnvironment.PublishClock(12f, 1, 0f);

            Assert.AreEqual(GameEnvironment.AmbientLight01, GameEnvironment.SampleLight01(250f, -40f, 900f), Tolerance);
            Assert.AreEqual(1f, GameEnvironment.SampleLight01(250f, -40f, 900f), Tolerance);
        }

        [Test]
        public void ResetForTests_RestoresDefaultsAndClearsSubscribers()
        {
            var advances = 0;
            var weathers = 0;
            var jumps = 0;
            var resyncs = 0;
            GameEnvironment.GameHoursAdvanced += _ => advances++;
            GameEnvironment.WeatherChanged += _ => weathers++;
            GameEnvironment.ClockJumped += () => jumps++;
            GameEnvironment.ClockResyncRequested += () => resyncs++;

            GameEnvironment.PublishClock(12f, 4, 1f);
            GameEnvironment.PublishWeather("Storm", 1f, 1f);
            GameEnvironment.PublishFog(0.5f, 100f);

            GameEnvironment.ResetForTests();

            advances = 0;
            weathers = 0;
            jumps = 0;
            resyncs = 0;

            Assert.AreEqual(0f, GameEnvironment.Hour, Tolerance);
            Assert.AreEqual(0, GameEnvironment.DayNumber);
            Assert.AreEqual("Clear", GameEnvironment.WeatherId);
            Assert.AreEqual(0f, GameEnvironment.Rain01, Tolerance);
            Assert.AreEqual(0f, GameEnvironment.FogDensity, Tolerance);
            Assert.AreEqual(0f, GameEnvironment.LightDim01, Tolerance);
            Assert.AreEqual(WorldLightMath.ReferenceVisibilityMeters, GameEnvironment.VisibilityMeters, Tolerance);
            Assert.AreEqual(1f, GameEnvironment.Visibility01, Tolerance);
            Assert.AreEqual(WorldLightMath.MoonlightFloor, GameEnvironment.AmbientLight01, Tolerance);
            Assert.IsFalse(GameEnvironment.HasClock);
            Assert.IsFalse(GameEnvironment.HasWeather);

            GameEnvironment.PublishClock(1f, 1, 1f);
            GameEnvironment.PublishWeather("Fog", 1f, 1f);
            GameEnvironment.PublishClockJump(2f, 1);
            GameEnvironment.RequestClockResync();

            Assert.AreEqual(0, advances);
            Assert.AreEqual(0, weathers);
            Assert.AreEqual(0, jumps);
            Assert.AreEqual(0, resyncs);
            Assert.IsFalse(GameEnvironment.HasClockOwner);
        }
    }
}
