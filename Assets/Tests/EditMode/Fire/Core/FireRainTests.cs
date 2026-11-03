// Scope: offline tests for rain exposure, dousing, dry decay and rain dimming.
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireRainTests
    {
        private const float Epsilon = 1e-4f;

        private static FireTickInput Input(float dt, double gameHoursDelta, float rain01)
        {
            return new FireTickInput(0.0, dt, gameHoursDelta, rain01);
        }

        private static FireState Burning(FireTuning tuning)
        {
            var state = new FireState();
            FireRules.Ignite(ref state, tuning, 0.0, 100f);
            FireRules.Tick(ref state, tuning, Input(tuning.IgniteSeconds, 0.0, 0f));
            return state;
        }

        private static double Minutes(int minutes)
        {
            return minutes / 60.0;
        }

        [Test]
        public void Rain_DousesAfterTenGameMinutes()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(10), 1f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Dying));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.Rain));
        }

        [Test]
        public void Rain_HalfWay_DoesNotDouse()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(5), 1f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
            Assert.That(state.RainExposure01, Is.EqualTo(0.5f).Within(Epsilon));
        }

        [Test]
        public void Rain_ExposureAccumulates()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(2), 1f));
            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(3), 1f));

            Assert.That(state.RainExposure01, Is.EqualTo(0.5f).Within(Epsilon));
        }

        [Test]
        public void Dry_DecaysAtFourTimesRate()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);
            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(8), 1f));

            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(1), 0f));

            Assert.That(state.RainExposure01, Is.EqualTo(0.4f).Within(Epsilon));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void Dry_DecayClampsAtZero()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);
            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(2), 1f));

            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(10), 0f));

            Assert.That(state.RainExposure01, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void Sheltered_IgnoresRain()
        {
            var tuning = FireTuning.Fireplace;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(10), 1f));

            Assert.That(state.RainExposure01, Is.EqualTo(0f).Within(Epsilon));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void Rain_DimsUnshelteredIntensity()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, 0.0, 1f));

            Assert.That(state.Intensity01, Is.EqualTo(0.5f).Within(Epsilon));
        }

        [Test]
        public void Rain_ShelteredKeepsFullIntensity()
        {
            var tuning = FireTuning.Fireplace;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, 0.0, 1f));

            Assert.That(state.Intensity01, Is.EqualTo(1f).Within(Epsilon));
        }

        [Test]
        public void Wreck_DimsInRain()
        {
            var tuning = FireTuning.WreckBig;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, 0.0, 1f));

            Assert.That(state.Intensity01, Is.EqualTo(0.5f).Within(Epsilon));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void Wreck_RainNeverDouses()
        {
            var tuning = FireTuning.WreckBig;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(10), 1f));

            Assert.That(state.RainExposure01, Is.EqualTo(1f).Within(Epsilon));
            Assert.That(state.Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void Rain_NoGameHoursDelta_NoExposure()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);

            FireRules.Tick(ref state, tuning, Input(1f, 0.0, 1f));

            Assert.That(state.RainExposure01, Is.EqualTo(0f).Within(Epsilon));
        }

        [Test]
        public void Rain_DousedFireStillFadesToOut()
        {
            var tuning = FireTuning.Campfire;
            var state = Burning(tuning);
            FireRules.Tick(ref state, tuning, Input(0.25f, Minutes(10), 1f));

            FireRules.Tick(ref state, tuning, Input(3f, 0.0, 1f));

            Assert.That(state.Phase, Is.EqualTo(FirePhase.Out));
            Assert.That(state.OutReason, Is.EqualTo(FireOutReason.Rain));
        }
    }
}
