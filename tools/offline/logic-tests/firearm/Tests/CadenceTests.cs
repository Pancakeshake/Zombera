// Fire cadence, the frame-stream trigger latch and the gunshot noise window.
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class FireCadenceTests
    {
        private static FireCadence Cadence(FireMode mode, float rpm, int burst)
        {
            return new FireCadence(mode, rpm, burst);
        }

        [Test]
        public void IntervalSeconds_ClampsSlowAndFastRates()
        {
            Assert.That(Cadence(FireMode.Auto, 600f, 0).IntervalSeconds, Is.EqualTo(0.1).Within(1e-9));
            Assert.That(Cadence(FireMode.Auto, 60f, 0).IntervalSeconds, Is.EqualTo(1.0).Within(1e-9));
            Assert.That(Cadence(FireMode.Auto, 0f, 0).IntervalSeconds, Is.EqualTo(0.001).Within(1e-12));
            Assert.That(Cadence(FireMode.Auto, -50f, 0).IntervalSeconds, Is.EqualTo(0.001).Within(1e-12));
            Assert.That(Cadence(FireMode.Auto, 60000f, 0).IntervalSeconds, Is.EqualTo(0.001).Within(1e-9));
            Assert.That(Cadence(FireMode.Auto, 120000f, 0).IntervalSeconds, Is.EqualTo(0.001).Within(1e-12));
        }

        [Test]
        public void Semi_FiresOncePerPressAndNeverEarly()
        {
            var cadence = Cadence(FireMode.Semi, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1), "the first held call is a fresh press");
            Assert.That(cadence.ConsumeShots(0.05, true, true), Is.EqualTo(0), "a re-press inside the interval is early");
            Assert.That(cadence.ConsumeShots(0.124, true, true), Is.EqualTo(0));
            Assert.That(cadence.ConsumeShots(0.125, true, true), Is.EqualTo(1), "the shot fires exactly on the interval");
            Assert.That(cadence.ConsumeShots(0.15, true, true), Is.EqualTo(0));
            Assert.That(cadence.ConsumeShots(0.25, true, true), Is.EqualTo(1));
        }

        [Test]
        public void Semi_HeldTriggerDoesNotRepeat()
        {
            var cadence = Cadence(FireMode.Semi, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.5, true, false), Is.EqualTo(0), "semi needs a new press even after the interval");
            Assert.That(cadence.ConsumeShots(0.6, false, false), Is.EqualTo(0), "released");
            Assert.That(cadence.ConsumeShots(0.75, true, false), Is.EqualTo(1), "a release then a new hold is a new press");
        }

        [Test]
        public void Semi_ReleaseAndRepressCannotBypassTheInterval()
        {
            var cadence = Cadence(FireMode.Semi, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.05, false, false), Is.EqualTo(0));
            Assert.That(cadence.ConsumeShots(0.06, true, true), Is.EqualTo(0), "a new press inside the interval is still early");
            Assert.That(cadence.ConsumeShots(0.125, true, true), Is.EqualTo(1));
        }

        [Test]
        public void TriggerPressedWithoutHeld_FiresNothing()
        {
            var cadence = Cadence(FireMode.Auto, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, false, true), Is.EqualTo(0));
            Assert.That(cadence.ConsumeShots(0.5, false, true), Is.EqualTo(0));
        }

        [Test]
        public void Auto_FiresOnTheIntervalWhileHeld()
        {
            var cadence = Cadence(FireMode.Auto, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.05, true, false), Is.EqualTo(0));
            Assert.That(cadence.ConsumeShots(0.125, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.15, true, false), Is.EqualTo(0));
            Assert.That(cadence.ConsumeShots(0.375, true, false), Is.EqualTo(2), "the shots due at .25 and .375 both land");
        }

        [Test]
        public void Auto_CatchUpIsCappedAndTheBacklogIsDropped()
        {
            var cadence = Cadence(FireMode.Auto, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(1.0, true, false), Is.EqualTo(3), "three is the per-call cap");
            Assert.That(cadence.ConsumeShots(1.0, true, false), Is.EqualTo(1), "the dropped backlog is not banked");
            Assert.That(cadence.ConsumeShots(1.05, true, false), Is.EqualTo(0));
        }

        [Test]
        public void Auto_ExactlyThreeIntervalsIsNotCapped()
        {
            var cadence = Cadence(FireMode.Auto, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.375, true, false), Is.EqualTo(3));
        }

        [Test]
        public void Burst_FiresTheWholeBurstThenWaitsForANewPress()
        {
            var cadence = Cadence(FireMode.Burst, 480f, 3);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.125, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.25, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.375, true, false), Is.EqualTo(0), "the burst is finished; holding does not fire");
            Assert.That(cadence.ConsumeShots(0.4, false, false), Is.EqualTo(0));
            Assert.That(cadence.ConsumeShots(0.5, true, true), Is.EqualTo(1), "a new press starts a new burst");
        }

        [Test]
        public void Burst_ZeroCountMeansOneShot()
        {
            var cadence = Cadence(FireMode.Burst, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.125, true, false), Is.EqualTo(0));
        }

        [Test]
        public void Burst_CatchUpIsCappedPerCallButTheBurstStillCompletes()
        {
            var cadence = Cadence(FireMode.Burst, 480f, 5);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(1.0, true, false), Is.EqualTo(3), "capped at three shots per call");
            Assert.That(cadence.ConsumeShots(1.0, true, false), Is.EqualTo(1), "the last burst round still fires");
            Assert.That(cadence.ConsumeShots(1.0, true, false), Is.EqualTo(0), "and then the burst is over");
        }

        [Test]
        public void Pump_UsesTheSemiRule()
        {
            var cadence = Cadence(FireMode.Pump, 480f, 0);

            Assert.That(cadence.ConsumeShots(0.0, true, false), Is.EqualTo(1));
            Assert.That(cadence.ConsumeShots(0.125, true, false), Is.EqualTo(0), "a pump needs a new press");
            Assert.That(cadence.ConsumeShots(0.25, true, true), Is.EqualTo(1));
        }
    }

    [TestFixture]
    public sealed class FirearmTriggerLatchTests
    {
        [Test]
        public void Update_OnlyTheFirstHeldCallOfAPullIsAPress()
        {
            var latch = new FirearmTriggerLatch();

            Assert.That(latch.Update(true, 10), Is.True);
            Assert.That(latch.Update(true, 11), Is.False);
            Assert.That(latch.Update(true, 12), Is.False);
            Assert.That(latch.Update(false, 13), Is.False, "a released call is never a press");
            Assert.That(latch.Update(true, 14), Is.True, "releasing arms the next held call");
        }

        [Test]
        public void Update_AFrameGapStartsANewPress()
        {
            var latch = new FirearmTriggerLatch();

            Assert.That(latch.Update(true, 10), Is.True);
            Assert.That(latch.Update(true, 12), Is.True, "frame 11 was never observed, so this is a new press");
            Assert.That(latch.Update(true, 13), Is.False);
        }

        [Test]
        public void Update_RepeatedCallsInTheSameFrameAreOnePress()
        {
            var latch = new FirearmTriggerLatch();

            Assert.That(latch.Update(true, 10), Is.True);
            Assert.That(latch.Update(true, 10), Is.False);
        }

        [Test]
        public void Update_ReleasedFirstCallIsNotAPress()
        {
            var latch = new FirearmTriggerLatch();

            Assert.That(latch.Update(false, 10), Is.False);
            Assert.That(latch.Update(true, 11), Is.True);
        }

        [Test]
        public void Reset_ForgetsTheStream()
        {
            var latch = new FirearmTriggerLatch();
            latch.Update(true, 10);
            latch.Update(true, 11);

            latch.Reset();

            Assert.That(latch.Update(true, 11), Is.True, "after reset the next held call is a fresh press");
            Assert.That(latch.Update(true, 12), Is.False);
        }
    }

    [TestFixture]
    public sealed class GunshotNoiseThrottleTests
    {
        [Test]
        public void TryPublish_PublishesImmediatelyThenWaitsForTheWindow()
        {
            var throttle = new GunshotNoiseThrottle();

            Assert.That(throttle.TryPublish(100.0, 5f, 0.2f, out var radius), Is.True, "the first publish is immediate");
            Assert.That(radius, Is.EqualTo(5f));

            Assert.That(throttle.TryPublish(100.199, 7f, 0.2f, out radius), Is.False, "inside the window");
            Assert.That(radius, Is.EqualTo(0f), "a suppressed call publishes no radius");
        }

        [Test]
        public void TryPublish_NextWindowCarriesTheLoudestSuppressedRadius()
        {
            var throttle = new GunshotNoiseThrottle();

            Assert.That(throttle.TryPublish(100.0, 5f, 0.2f, out _), Is.True);
            Assert.That(throttle.TryPublish(100.05, 7f, 0.2f, out _), Is.False);
            Assert.That(throttle.TryPublish(100.1, 6f, 0.2f, out _), Is.False);

            Assert.That(throttle.TryPublish(100.3, 4f, 0.2f, out var radius), Is.True);
            Assert.That(radius, Is.EqualTo(7f), "the loudest suppressed shot is reported, not the last one");
        }

        [Test]
        public void TryPublish_AnUnsuppressedLoudShotWinsAtTheBoundary()
        {
            var throttle = new GunshotNoiseThrottle();

            Assert.That(throttle.TryPublish(100.0, 5f, 0.2f, out _), Is.True);
            Assert.That(throttle.TryPublish(100.05, 1f, 0.2f, out _), Is.False);
            Assert.That(throttle.TryPublish(100.3, 9f, 0.2f, out var radius), Is.True);
            Assert.That(radius, Is.EqualTo(9f));
        }

        [Test]
        public void TryPublish_ThePendingRadiusDoesNotSurviveAPublish()
        {
            var throttle = new GunshotNoiseThrottle();

            Assert.That(throttle.TryPublish(100.0, 5f, 0.2f, out _), Is.True);
            Assert.That(throttle.TryPublish(100.05, 8f, 0.2f, out _), Is.False);
            Assert.That(throttle.TryPublish(100.3, 4f, 0.2f, out _), Is.True);

            Assert.That(throttle.TryPublish(100.35, 1f, 0.2f, out _), Is.False);
            Assert.That(throttle.TryPublish(100.6, 2f, 0.2f, out var radius), Is.True);
            Assert.That(radius, Is.EqualTo(2f), "the earlier 8 was already published");
        }

        [Test]
        public void TryPublish_NonPositiveIntervalPublishesEveryCall()
        {
            var throttle = new GunshotNoiseThrottle();

            Assert.That(throttle.TryPublish(0.0, 2f, 0f, out var radius), Is.True);
            Assert.That(radius, Is.EqualTo(2f));
            Assert.That(throttle.TryPublish(0.0, 3f, 0f, out radius), Is.True);
            Assert.That(radius, Is.EqualTo(3f));
            Assert.That(throttle.TryPublish(0.0, 4f, -1f, out radius), Is.True);
            Assert.That(radius, Is.EqualTo(4f));
        }

        [Test]
        public void Reset_MakesTheNextCallPublishImmediatelyAndDropsThePendingLoudness()
        {
            var throttle = new GunshotNoiseThrottle();

            Assert.That(throttle.TryPublish(100.0, 5f, 10f, out _), Is.True);
            Assert.That(throttle.TryPublish(100.5, 9f, 10f, out _), Is.False);

            throttle.Reset();

            Assert.That(throttle.TryPublish(100.6, 3f, 10f, out var radius), Is.True);
            Assert.That(radius, Is.EqualTo(3f), "the pending 9 belonged to the old window");
        }
    }
}
