// Scope: the pure SfxIndoorGain rule. The service hook that calls it lives in SfxIndoorGainHookTests.

using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxIndoorGainTests
    {
        private const float Outside = 0.5f;

        [TestCase(0, 7, true, 1f)]
        [TestCase(-1, 7, true, 1f)]
        [TestCase(7, 7, true, 1f)]
        [TestCase(7, 0, true, 0.5f)]
        [TestCase(7, 9, true, 0.5f)]
        [TestCase(7, 0, false, 1f)]
        [TestCase(7, 7, false, 1f)]
        public void For_ResolvesIndoorGain(int listenerHouseId, int sourceHouseId, bool is3D, float expected)
        {
            Assert.That(SfxIndoorGain.For(listenerHouseId, sourceHouseId, is3D, Outside),
                Is.EqualTo(expected).Within(0.0001f));
        }

        [TestCase(2f, 1f)]
        [TestCase(-1f, 0f)]
        public void For_ClampsOutsideGain(float requested, float expected)
        {
            Assert.That(SfxIndoorGain.For(7, 0, true, requested), Is.EqualTo(expected).Within(0.0001f));
        }
    }
}
