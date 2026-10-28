using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Enviro;

namespace Zombera.Tests.EditMode.Environment
{
    /// <summary>
    /// W3 fog tuning checks: density from visibility, the time-of-day curve, layer split and the
    /// "clone, never the source asset" contract.
    /// </summary>
    public sealed class WeatherFogTuningTests
    {
        private const float Tolerance = 1e-4f;

        [TestCase(300f, 1.107f)]
        [TestCase(60f, 5.537f)]
        public void DensitySumForVisibilityMeters_MatchesEnviroGroundModel(
            float visibilityMeters, float expected)
        {
            var densitySum = EnviroFogMath.DensitySumForVisibilityMeters(visibilityMeters);
            Assert.AreEqual(expected, densitySum, 0.002f);
        }

        [Test]
        public void VisibilityRoundTrip_IsStable()
        {
            var density = EnviroFogMath.DensitySumForVisibilityMeters(180f);
            var visibility = EnviroFogMath.VisibilityMetersForDensitySum(density);
            Assert.AreEqual(180f, visibility, 0.01f);
        }

        [Test]
        public void DefaultRows_UseTheAgreedVisibility()
        {
            var rows = WeatherTuningDefaults.Create();
            var expected = new[] { 300f, 250f, 180f, 120f, 60f, 200f };
            Assert.AreEqual(expected.Length, rows.Length);
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.IsNotNull(rows[i].Fog, $"row {i} has no fog tuning");
                Assert.AreEqual(expected[i], rows[i].Fog.VisibilityMeters, Tolerance);
                Assert.AreEqual(1f, rows[i].Fog.ColorBlend, Tolerance);
                Assert.AreEqual(0.7f, rows[i].Fog.Layer1Fraction, Tolerance);
            }
        }

        [Test]
        public void DensityMultiplier_SamplesTheAuthoredCurve()
        {
            var tuning = WeatherTuningDefaults.Create()[0].Fog;
            var expected = new[]
            {
                new object[] { 0f, 0.9f },
                new object[] { 5f, 1f },
                new object[] { 6.5f, 1.3f },
                new object[] { 9f, 1f },
                new object[] { 18f, 1f },
                new object[] { 19.5f, 1.1f },
                new object[] { 21f, 0.9f },
                new object[] { 24f, 0.9f }
            };

            for (var i = 0; i < expected.Length; i++)
            {
                var hour = (float)expected[i][0];
                var value = (float)expected[i][1];
                Assert.AreEqual(value, tuning.EvaluateDensityMultiplier(hour), Tolerance, $"hour {hour}");
            }

            // Linear between 06.5 and 09.0: 1.3 -> 1.0 at 07.75 is 1.15.
            Assert.AreEqual(1.15f, tuning.EvaluateDensityMultiplier(7.75f), Tolerance);
        }

        [Test]
        public void ResolveForHour_AppliesSplitAndMultiplier()
        {
            var tuning = WeatherTuningDefaults.Create()[4].Fog; // Foggy, 60 m
            EnviroFogMath.ResolveForHour(
                tuning, 6.5f, out var density1, out var density2, out var sum, out var visibility);

            var baseSum = EnviroFogMath.DensitySumForVisibilityMeters(60f);
            Assert.AreEqual(baseSum * 1.3f, sum, 0.001f);
            Assert.AreEqual(sum * 0.7f, density1, Tolerance);
            Assert.AreEqual(sum * 0.3f, density2, Tolerance);
            Assert.AreEqual(60f / 1.3f, visibility, 0.01f);
        }

        [Test]
        public void CloneApplication_NeverTouchesTheSource()
        {
            var source = ScriptableObject.CreateInstance<StandInWeatherType>();
            source.fogOverride.fogDensity = 0.123f;
            source.fogOverride.fogDensity2 = 0.456f;

            var clone = EnviroFogClone.Instantiate(source);
            var tuning = WeatherTuningDefaults.Create()[0].Fog;

            EnviroFogClone.ApplyFogOverride(clone, tuning, 1.1f, 0.3f);

            Assert.AreEqual(0.123f, source.fogOverride.fogDensity, Tolerance);
            Assert.AreEqual(0.456f, source.fogOverride.fogDensity2, Tolerance);
            Assert.AreEqual(1.1f, ((StandInWeatherType)clone).fogOverride.fogDensity, Tolerance);
            Assert.AreEqual(0.3f, ((StandInWeatherType)clone).fogOverride.fogDensity2, Tolerance);
            Assert.IsTrue((clone.hideFlags & HideFlags.DontSave) != 0);

            UnityEngine.Object.DestroyImmediate(clone);
            UnityEngine.Object.DestroyImmediate(source);
        }
    }

    [Serializable]
    public sealed class StandInFogOverride
    {
        public float fogDensity;
        public float fogDensity2;
        public float fogHeight;
        public float fogHeight2;
        public float fogHeightFalloff;
        public float fogHeightFalloff2;
        public float fogColorBlend;
    }

    public sealed class StandInWeatherType : ScriptableObject
    {
        public StandInFogOverride fogOverride = new();
    }
}
