// HorseShotBox tests: the footprint size, the body-height top and the muzzle-above-the-body invariant.
using NUnit.Framework;
using Zombera.World.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseShotBoxTests
    {
        [Test]
        public void BodyBox_UsesTheFullFootprintAndBodyHeight()
        {
            var box = new HorseShotBox(0.45f, 1.1f, 1.7f);

            Assert.That(box.Width, Is.EqualTo(0.9f).Within(1e-5f));
            Assert.That(box.Length, Is.EqualTo(2.2f).Within(1e-5f));
            Assert.That(box.Height, Is.EqualTo(1.7f).Within(1e-5f));
            Assert.That(box.CenterY, Is.EqualTo(0.85f).Within(1e-5f));
        }

        [Test]
        public void BodyBox_TopIsTheBodyHeightAboveTheRoot()
        {
            var box = new HorseShotBox(0.45f, 1.1f);

            Assert.That(box.Top, Is.EqualTo(HorseShotBox.DefaultBodyHeight).Within(1e-5f));
        }

        [Test]
        public void MuzzleAboveTheTop_DoesNotStartInsideTheBody()
        {
            var box = new HorseShotBox(0.45f, 1.1f);

            Assert.That(box.MuzzleStartsAbove(1.9f), Is.True);
            Assert.That(box.MuzzleStartsAbove(box.Top), Is.False);
        }
    }
}
