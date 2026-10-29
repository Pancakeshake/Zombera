// The one scaled perception clock and the timers that read it. A pause sets Time.timeScale = 0, so the host's
// scaled delta is 0 every frame: awareness must not decay, and a pending choke must not resolve, until resume.
using NUnit.Framework;
using Zombera.AI.Perception;
using Zombera.AI.Perception.Actions;
using Zombera.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class PerceptionGameClockTests
    {
        [Test]
        public void ZeroDeltaLeavesTheClockFrozen()
        {
            var clock = new PerceptionGameClock();
            clock.Advance(0.5f);

            for (var i = 0; i < 1000; i++) clock.Advance(0f);

            Assert.That(clock.Now, Is.EqualTo(0.5f).Within(1e-5f), "a paused frame must not advance the clock");
        }

        [Test]
        public void NegativeAndNaNDeltasAreIgnored()
        {
            var clock = new PerceptionGameClock();
            clock.Advance(2f);

            clock.Advance(-3f);
            clock.Advance(float.NaN);

            Assert.That(clock.Now, Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void ScaledDeltasAccumulateAndResetReturnsToZero()
        {
            var clock = new PerceptionGameClock();
            clock.Advance(0.25f);
            clock.Advance(0.75f);

            Assert.That(clock.Now, Is.EqualTo(1f).Within(1e-5f));

            clock.Reset();

            Assert.That(clock.Now, Is.EqualTo(0f));
        }
    }

    [TestFixture]
    public sealed class PendingChokeClockTests
    {
        [Test]
        public void APendingChokeDoesNotResolveWhileTheClockIsFrozen()
        {
            var clock = new PerceptionGameClock();
            clock.Advance(12f);

            var resolveTime = StealthActionSchedule.ResolveTime(clock.Now, 2.5f);
            // The pause menu holds the scaled delta at 0 for as many frames as it stays open.
            for (var i = 0; i < 600; i++) clock.Advance(0f);

            Assert.That(StealthActionSchedule.IsDue(resolveTime, clock.Now), Is.False,
                "the choke window must not close while the game is paused");

            clock.Advance(2.5f);

            Assert.That(StealthActionSchedule.IsDue(resolveTime, clock.Now), Is.True);
        }

        [Test]
        public void AZeroWindowIsDueImmediatelyAndANegativeOneIsClamped()
        {
            Assert.That(StealthActionSchedule.IsDue(StealthActionSchedule.ResolveTime(5f, 0f), 5f), Is.True);
            Assert.That(StealthActionSchedule.ResolveTime(5f, -2f), Is.EqualTo(5f).Within(1e-5f));
        }
    }

    [TestFixture]
    public sealed class AwarenessFrozenClockTests
    {
        [Test]
        public void ZeroDeltaDoesNotDecayOrAgeAnUnseenPair()
        {
            var tuning = PerceptionTuning.CreateDefault();
            var table = new AwarenessTable(4, tuning);
            var origin = new PVec2(0f, 0f);
            table.RaiseTo(1, 2, 0.8f, origin);

            for (var i = 0; i < 600; i++) table.ApplySight(1, 2, 0f, origin, 0f);

            var index = table.Find(1, 2);
            Assert.That(table.At(index).Value, Is.EqualTo(0.8f).Within(1e-5f));
            Assert.That(table.At(index).UnseenSeconds, Is.EqualTo(0f).Within(1e-5f));
        }

        [Test]
        public void TheSameDecayDoesRunOnceTheClockAdvances()
        {
            var tuning = PerceptionTuning.CreateDefault();
            var table = new AwarenessTable(4, tuning);
            var origin = new PVec2(0f, 0f);
            table.RaiseTo(1, 2, 0.8f, origin);

            // Past the grace window in one scaled step, so the freeze test above is not vacuous.
            table.ApplySight(1, 2, 0f, origin, tuning.DecayGraceSeconds + 1f);

            Assert.That(table.At(table.Find(1, 2)).Value, Is.LessThan(0.8f));
        }
    }
}
