// MountedBowDraw: a Shooting-scaled draw that completes and consumes once without a controller stop.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class MountedBowDrawTests
    {
        [Test]
        public void Begin_SetsTheReleaseTime()
        {
            var draw = new MountedBowDraw();

            Assert.That(draw.Begin(10f, 2f), Is.True);
            Assert.That(draw.IsCharging, Is.True);
            Assert.That(draw.ReleaseAt, Is.EqualTo(12f).Within(1e-5f));
            Assert.That(draw.DurationSeconds, Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void Begin_NonPositiveDuration_IsRefused()
        {
            var draw = new MountedBowDraw();

            Assert.That(draw.Begin(10f, 0f), Is.False);
            Assert.That(draw.Begin(10f, -1f), Is.False);
            Assert.That(draw.IsCharging, Is.False);
        }

        [Test]
        public void IsComplete_OnlyAtTheReleaseTime()
        {
            var draw = new MountedBowDraw();
            draw.Begin(10f, 2f);

            Assert.That(draw.IsComplete(11.9f), Is.False);
            Assert.That(draw.IsComplete(12f), Is.True);
        }

        [Test]
        public void TryConsume_ReturnsTrueOnceAndCancels()
        {
            var draw = new MountedBowDraw();
            draw.Begin(10f, 2f);

            Assert.That(draw.TryConsume(12f), Is.True);
            Assert.That(draw.IsCharging, Is.False);
            Assert.That(draw.TryConsume(13f), Is.False);
        }

        [Test]
        public void TryConsume_BeforeRelease_LeavesTheDrawOpen()
        {
            var draw = new MountedBowDraw();
            draw.Begin(10f, 2f);

            Assert.That(draw.TryConsume(11f), Is.False);
            Assert.That(draw.IsCharging, Is.True);
            Assert.That(draw.ReleaseAt, Is.EqualTo(12f).Within(1e-5f));
        }

        [Test]
        public void Cancel_DropsTheDraw()
        {
            var draw = new MountedBowDraw();
            draw.Begin(10f, 2f);

            draw.Cancel();

            Assert.That(draw.IsCharging, Is.False);
            Assert.That(draw.ReleaseAt, Is.EqualTo(0f));
            Assert.That(draw.DurationSeconds, Is.EqualTo(0f));
        }
    }
}
