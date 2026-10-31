// RidingXpMeter tests: 3.5 m/s minimum, 50 m per XP, no clean-run bonus.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class RidingXpMeterTests
    {
        [Test]
        public void BelowMinimumSpeed_BanksNothing()
        {
            var meter = new RidingXpMeter();

            meter.Advance(100f, 3.49f);

            Assert.That(meter.PendingMeters, Is.EqualTo(0f));
            Assert.That(meter.TryFlush(out _), Is.False);
        }

        [Test]
        public void ExactlyAtMinimumSpeed_BanksMetres()
        {
            var meter = new RidingXpMeter();

            meter.Advance(10f, 3.5f);

            Assert.That(meter.PendingMeters, Is.EqualTo(10f));
        }

        [Test]
        public void Walking_EarnsNothing()
        {
            var meter = new RidingXpMeter();

            meter.Advance(100f, 1.8f);

            Assert.That(meter.PendingMeters, Is.EqualTo(0f));
        }

        [Test]
        public void FiftyMetres_FlushesOneXpAndResetsTheCounter()
        {
            var meter = new RidingXpMeter();
            meter.Advance(50f, 7.5f);

            var flushed = meter.TryFlush(out var xp);

            Assert.That(flushed, Is.True);
            Assert.That(xp, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(meter.PendingMeters, Is.EqualTo(0f));
        }

        [Test]
        public void FortyNineMetres_DoesNotFlush()
        {
            var meter = new RidingXpMeter();
            meter.Advance(49f, 7.5f);

            Assert.That(meter.TryFlush(out _), Is.False);
            Assert.That(meter.PendingMeters, Is.EqualTo(49f));
        }

        [Test]
        public void OneHundredTwentyFiveMetres_FlushesTwoPointFiveXp()
        {
            var meter = new RidingXpMeter();
            meter.Advance(125f, 7.5f);

            Assert.That(meter.TryFlush(out var xp), Is.True);
            Assert.That(xp, Is.EqualTo(2.5f).Within(1e-5f));
        }

        [Test]
        public void NoCleanRunBonus_AppliesAtHighSpeed()
        {
            var meter = new RidingXpMeter();
            meter.Advance(500f, 13f);

            Assert.That(meter.TryFlush(out var xp), Is.True);
            Assert.That(xp, Is.EqualTo(10f).Within(1e-5f));
        }

        [Test]
        public void ZeroMeters_DoesNothing()
        {
            var meter = new RidingXpMeter();

            meter.Advance(0f, 10f);

            Assert.That(meter.PendingMeters, Is.EqualTo(0f));
        }

        [Test]
        public void NegativeMeters_DoesNothing()
        {
            var meter = new RidingXpMeter();

            meter.Advance(-50f, 10f);

            Assert.That(meter.PendingMeters, Is.EqualTo(0f));
        }

        [Test]
        public void NegativeSpeed_StillBanksAtTheAbsoluteSpeed()
        {
            var meter = new RidingXpMeter();

            meter.Advance(10f, -4f);

            Assert.That(meter.PendingMeters, Is.EqualTo(10f));
        }
    }
}
