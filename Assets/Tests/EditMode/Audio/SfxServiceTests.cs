// Scope: the volume multiplier SfxService.Play applies on top of a cue's picked volume (graze = 0.5).

using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxServiceTests
    {
        [TestCase(-1f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(0.5f, 0.5f)]
        [TestCase(1f, 1f)]
        [TestCase(2f, 1f)]
        public void ClampVolumeScale_ClampsToUnitRange(float requested, float expected)
        {
            Assert.That(SfxService.ClampVolumeScale(requested), Is.EqualTo(expected));
        }
    }
}
