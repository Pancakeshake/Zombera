// DrivingXpMeter tests: minimum speed, flush size, clean-run bonus and crash reset.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class DrivingXpMeterTests
    {
        private const float EffectiveTop = 28f;

        private readonly DrivingTuning _tuning = new DrivingTuning();

        [Test]
        public void BelowMinimumSpeed_CountsNothing()
        {
            var meter = new DrivingXpMeter(_tuning);

            meter.Advance(100f, 2.9f, EffectiveTop);

            Assert.That(meter.PendingMeters, Is.EqualTo(0f));
            Assert.That(meter.TryFlush(out _), Is.False);
        }

        [Test]
        public void TwentyFiveMetres_FlushesOneXpAndResetsTheCounter()
        {
            var meter = new DrivingXpMeter(_tuning);
            meter.Advance(25f, 10f, EffectiveTop);

            var flushed = meter.TryFlush(out var xp);

            Assert.That(flushed, Is.True);
            Assert.That(xp, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(meter.PendingMeters, Is.EqualTo(0f));
        }

        [Test]
        public void TwoHundredMetresAtCleanSpeed_AddsTheBonusExactlyOnce()
        {
            var meter = new DrivingXpMeter(_tuning);
            meter.Advance(200f, 20f, EffectiveTop);

            Assert.That(meter.TryFlush(out var xp), Is.True);
            Assert.That(xp, Is.EqualTo(9f).Within(1e-5f));

            meter.Advance(1f, 20f, EffectiveTop);
            Assert.That(meter.TryFlush(out _), Is.False);
        }

        [Test]
        public void Crash_ResetsTheCleanRunSoNoBonusIsBanked()
        {
            var meter = new DrivingXpMeter(_tuning);
            meter.Advance(150f, 20f, EffectiveTop);
            meter.NotifyCrash();
            meter.Advance(100f, 20f, EffectiveTop);

            Assert.That(meter.TryFlush(out var xp), Is.True);
            Assert.That(xp, Is.EqualTo(10f).Within(1e-5f));
        }

        [Test]
        public void DroppingBelowCleanSpeed_ResetsTheCleanRun()
        {
            var meter = new DrivingXpMeter(_tuning);
            meter.Advance(150f, 20f, EffectiveTop);
            meter.Advance(1f, 5f, EffectiveTop);
            meter.Advance(150f, 20f, EffectiveTop);

            Assert.That(meter.TryFlush(out var xp), Is.True);
            Assert.That(xp, Is.EqualTo(12.04f).Within(1e-4f));
        }
    }
}
