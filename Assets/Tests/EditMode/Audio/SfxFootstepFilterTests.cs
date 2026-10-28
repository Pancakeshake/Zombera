using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxFootstepFilterTests
    {
        [Test]
        public void Idle_RejectedEvenWhenSnapshotSpeedIsHigh()
        {
            Assert.That(SfxFootstepFilter.IsAudible(true, 3.4f, 0.3f), Is.False);
        }

        [Test]
        public void BelowMinimumSpeed_Rejected()
        {
            Assert.That(SfxFootstepFilter.IsAudible(false, 0.29f, 0.3f), Is.False);
        }

        [Test]
        public void AtMinimumSpeed_Accepted()
        {
            Assert.That(SfxFootstepFilter.IsAudible(false, 0.3f, 0.3f), Is.True);
        }

        [Test]
        public void WalkingCivilian_Accepted()
        {
            Assert.That(SfxFootstepFilter.IsAudible(false, 1.4f, 0.3f), Is.True);
        }

        [Test]
        public void ZeroSpeed_RejectedEvenWithZeroMinimum()
        {
            Assert.That(SfxFootstepFilter.IsAudible(false, 0f, 0f), Is.False);
        }
    }
}
