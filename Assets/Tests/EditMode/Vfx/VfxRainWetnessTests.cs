using NUnit.Framework;
using Zombera.Core.Environment;
using Zombera.Vfx.Runtime;

namespace Zombera.Tests.Vfx
{
    /// <summary>V4 rain: the live rain readback and the surface wetness it drives.</summary>
    public sealed class VfxRainWetnessTests
    {
        [TearDown]
        public void TearDown()
        {
            GameEnvironment.ResetForTests();
        }

        [Test]
        public void WetnessTarget_HalfRainSoaksFully()
        {
            Assert.AreEqual(0f, VfxRippleRules.WetnessTarget(0f), 1e-5f);
            Assert.AreEqual(0.5f, VfxRippleRules.WetnessTarget(0.25f), 1e-5f);
            Assert.AreEqual(1f, VfxRippleRules.WetnessTarget(0.5f), 1e-5f);
            Assert.AreEqual(1f, VfxRippleRules.WetnessTarget(1f), 1e-5f);
        }

        [Test]
        public void WetnessStep_SoaksFastDriesSlowAndNeverOvershoots()
        {
            var soak = VfxRippleRules.WetSoakSeconds;
            var dry = VfxRippleRules.WetDrySeconds;
            Assert.AreEqual(0.5f, VfxRippleRules.WetnessStep(0f, 1f, soak * 0.5f), 1e-4f, "half the soak time");
            Assert.AreEqual(1f, VfxRippleRules.WetnessStep(0.9f, 1f, soak), 1e-5f, "stops at the target");
            Assert.AreEqual(0.5f, VfxRippleRules.WetnessStep(1f, 0f, dry * 0.5f), 1e-4f, "half the dry time");
            Assert.AreEqual(0.6f, VfxRippleRules.WetnessStep(1f, 0.3f, dry), 1e-5f, "dries only to light rain's level");
            Assert.AreEqual(0.4f, VfxRippleRules.WetnessStep(0.4f, 1f, 0f), 1e-5f, "zero step is a no-op");
            Assert.Greater(dry, soak, "a road dries slower than it soaks");
        }

        [Test]
        public void PublishRain_ClampsAndKeepsTheWeather()
        {
            GameEnvironment.PublishWeather("HeavyRain", 1f, 0.5f);
            GameEnvironment.PublishRain(0.3f);
            Assert.AreEqual(0.3f, GameEnvironment.Rain01, 1e-5f);
            Assert.AreEqual("HeavyRain", GameEnvironment.WeatherId);
            Assert.AreEqual(0.5f, GameEnvironment.LightDim01, 1e-5f);

            GameEnvironment.PublishRain(2f);
            Assert.AreEqual(1f, GameEnvironment.Rain01, 1e-5f);
            GameEnvironment.PublishRain(-1f);
            Assert.AreEqual(0f, GameEnvironment.Rain01, 1e-5f);
        }
    }
}
