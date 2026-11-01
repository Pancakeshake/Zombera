using NUnit.Framework;
using Zombera.Editor.Audio;

namespace Zombera.Audio.Tests
{
    public sealed class SfxPriorityTests
    {
        [TestCase(128, 128)]
        [TestCase(64, 192)]
        [TestCase(0, 255)]
        [TestCase(300, 0)]
        public void UnityPriority_MapsInverseAndClamps(int cuePriority, int expected)
        {
            Assert.That(SfxService.UnityPriority(cuePriority), Is.EqualTo(expected));
        }

        [Test]
        public void UnityPriority_LeavesTheLegacy128Unchanged()
        {
            Assert.That(SfxService.UnityPriority(128), Is.EqualTo(128));
        }

        [TestCase(0, 128)]
        [TestCase(-1, 128)]
        [TestCase(64, 64)]
        [TestCase(128, 128)]
        [TestCase(300, 255)]
        public void EffectivePriority_AbsentOrNonPositiveIs128(int manifestPriority, int expected)
        {
            Assert.That(SfxContentBuilder.EffectivePriority(manifestPriority), Is.EqualTo(expected));
        }
    }
}
