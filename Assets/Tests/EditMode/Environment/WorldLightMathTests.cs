// WorldLightMathTests.cs
// EditMode coverage for the Unity-free light model. No scene, no Editor state.

using NUnit.Framework;
using Zombera.Core.Environment;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class WorldLightMathTests
    {
        private const float Tolerance = 1e-4f;

        [TestCase(0f, 0f)]
        [TestCase(5.28f, 0f)]
        [TestCase(6.48f, 0.30f)]
        [TestCase(12f, 1f)]
        [TestCase(17.52f, 0.30f)]
        [TestCase(18.72f, 0f)]
        [TestCase(24f, 0f)]
        public void Sun01_MatchesShippedKeyframes(float hour, float expected)
        {
            Assert.AreEqual(expected, WorldLightMath.Sun01(hour), Tolerance);
        }

        [Test]
        public void Sun01_InterpolatesLinearlyBetweenKeys()
        {
            var midpointHour = (0.22f + 0.27f) * 0.5f * 24f;

            Assert.AreEqual(0.15f, WorldLightMath.Sun01(midpointHour), Tolerance);
        }

        [TestCase(24f, 0f)]
        [TestCase(48f, 0f)]
        [TestCase(-1f, 23f)]
        [TestCase(25f, 1f)]
        [TestCase(36f, 12f)]
        public void Sun01_WrapsAt24Hours(float hour, float canonicalHour)
        {
            Assert.AreEqual(WorldLightMath.Sun01(canonicalHour), WorldLightMath.Sun01(hour), Tolerance);
        }

        [Test]
        public void Ambient01_NoonClear_IsOne()
        {
            Assert.AreEqual(1f, WorldLightMath.Ambient01(12f, 0f), Tolerance);
        }

        [Test]
        public void Ambient01_MidnightClear_IsMoonlightFloor()
        {
            Assert.AreEqual(WorldLightMath.MoonlightFloor, WorldLightMath.Ambient01(0f, 0f), Tolerance);
            Assert.AreEqual(WorldLightMath.MoonlightFloor, WorldLightMath.Ambient01(24f, 0f), Tolerance);
        }

        [Test]
        public void Ambient01_StormDim_HalvesTheFloor()
        {
            Assert.AreEqual(WorldLightMath.MoonlightFloor * 0.5f, WorldLightMath.Ambient01(0f, 1f), Tolerance);
        }

        [Test]
        public void Ambient01_PartialDim_AtNoon_UsesTheDimmedSun()
        {
            Assert.AreEqual(0.5f, WorldLightMath.Ambient01(12f, 0.5f), Tolerance);
        }

        [Test]
        public void Ambient01_ClampsWeatherDim()
        {
            Assert.AreEqual(WorldLightMath.Ambient01(0f, 1f), WorldLightMath.Ambient01(0f, 2f), Tolerance);
            Assert.AreEqual(WorldLightMath.Ambient01(0f, 0f), WorldLightMath.Ambient01(0f, -1f), Tolerance);
        }

        [Test]
        public void Ambient01_NaNHour_IsTreatedAsNoon()
        {
            Assert.AreEqual(WorldLightMath.Ambient01(12f, 0f), WorldLightMath.Ambient01(float.NaN, 0f), Tolerance);
        }

        [Test]
        public void Ambient01_NaNDim_IsTreatedAsClear()
        {
            Assert.AreEqual(WorldLightMath.Ambient01(0f, 0f), WorldLightMath.Ambient01(0f, float.NaN), Tolerance);
        }

        [Test]
        public void VisibilityMetersFromDensity_MatchesEnviroGroundModel()
        {
            Assert.AreEqual(493.6f, WorldLightMath.VisibilityMetersFromDensity(0.673f), 1f);
        }

        [TestCase(0f)]
        [TestCase(-0.5f)]
        public void VisibilityMetersFromDensity_NonPositiveDensity_IsInfinite(float density)
        {
            Assert.IsTrue(float.IsPositiveInfinity(WorldLightMath.VisibilityMetersFromDensity(density)));
        }

        [TestCase(1500f, 1f)]
        [TestCase(3000f, 1f)]
        [TestCase(750f, 0.5f)]
        [TestCase(0f, 0.05f)]
        [TestCase(-100f, 0.05f)]
        public void Visibility01_Clamps(float meters, float expected)
        {
            Assert.AreEqual(expected, WorldLightMath.Visibility01(meters), Tolerance);
        }

        [Test]
        public void Visibility01_Infinity_IsOne()
        {
            Assert.AreEqual(1f, WorldLightMath.Visibility01(float.PositiveInfinity), Tolerance);
        }
    }
}
