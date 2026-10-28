using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxAmbientControllerTests
    {
        [Test]
        public void ResolveBedClip_NullCue_ReturnsNull()
        {
            Assert.That(SfxAmbientController.ResolveBedClip(null), Is.Null);
        }

        [Test]
        public void ResolveBedClip_NullCue_Repeated_StaysNull()
        {
            for (var i = 0; i < 3; i++)
                Assert.That(SfxAmbientController.ResolveBedClip(null), Is.Null, "call " + i);
        }

        [Test]
        public void ResolveBedVolume_NullCue_ReturnsZero()
        {
            Assert.That(SfxAmbientController.ResolveBedVolume(null, 0.7f, 1f), Is.EqualTo(0f));
        }

        [Test]
        public void ResolveBedVolume_NullCue_IgnoresControllerVolume()
        {
            Assert.That(SfxAmbientController.ResolveBedVolume(null, 0f, 1f), Is.EqualTo(0f));
            Assert.That(SfxAmbientController.ResolveBedVolume(null, 1f, 0f), Is.EqualTo(0f));
        }

        [TestCase(0.8f, 0.5f, 1f, 0.4f)]
        [TestCase(1f, 1f, 1f, 1f)]
        [TestCase(0.5f, 0.5f, 0f, 0f)]
        [TestCase(2f, 2f, 1f, 1f)]
        public void MixVolume_IsCueTimesControllerTimesEqualPower(float cueVolume, float controllerVolume,
            float equalPowerGain, float expected)
        {
            var actual = SfxAmbientController.MixVolume(cueVolume, controllerVolume, equalPowerGain);
            Assert.That(actual, Is.EqualTo(expected).Within(0.0001f));
        }
    }
}
