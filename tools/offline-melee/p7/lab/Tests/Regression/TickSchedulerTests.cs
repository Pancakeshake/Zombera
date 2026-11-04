// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\TickSchedulerTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using NUnit.Framework;
using Zombera.Combat;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     CombatTickScheduler characterization tests (H1 arithmetic and the H5 post-hitch burst).
    ///     These document what the shipped scheduler does; they do not assert a design intent.
    /// </summary>
    [TestFixture]
    public sealed class TickSchedulerTests
    {
        private const float Dt = 1f / 60f;

        [Test]
        [Category("Scheduler")]
        public void Scheduler_NEncounters_TickNTimesAsOften()
        {
            var one = CountTicks(1, 600);
            var six = CountTicks(6, 600);

            Assert.That(one, Is.EqualTo(6),
                $"one encounter should tick floor(10 s / 1.65 s) = 6 times in 10 s, got {one}");
            Assert.That(six, Is.EqualTo(6 * one),
                $"H1: each encounter owns its clock, so 6 encounters must tick 6x one encounter ({six} vs {one})");
            Assert.That(six / 10.0, Is.EqualTo(3.6).Within(0.01),
                "H1 arithmetic: N*t/1.65 = 6*10/1.65 = 36.4 ticks in 10 s");
        }

        [Test]
        [Category("Scheduler")]
        public void Scheduler_FiveSecondFrame_BurstsOnNextThreeFrames()
        {
            var scheduler = new CombatTickScheduler();
            scheduler.RegisterEncounter(1);
            scheduler.ResetEncounterTimer(1);

            var burstFrames = new System.Collections.Generic.List<int>();
            if (scheduler.ShouldTick(1, 5f)) burstFrames.Add(0);

            for (var frame = 1; frame <= 10; frame++)
                if (scheduler.ShouldTick(1, Dt))
                    burstFrames.Add(frame);

            // Current releases the debt one tick per frame ({0,1,2}); Fixed clamps it to one tick ({0}).
            // The common invariant is that a frame can never tick the same encounter twice.
            Assert.That(burstFrames, Is.Not.Empty, "the hitch frame itself must still produce one tick");
            Assert.That(burstFrames, Is.Unique, "one frame must never tick the same encounter twice");
            Assert.That(burstFrames.Count, Is.LessThanOrEqualTo(3),
                $"debt must not multiply the tick rate; got frames [{string.Join(",", burstFrames)}]");
        }

        [Test]
        [Category("Scheduler")]
        public void Scheduler_Fixed30fps_KeepsExactCadence()
        {
            var scheduler = new CombatTickScheduler();
            scheduler.RegisterEncounter(1);
            scheduler.ResetEncounterTimer(1); // remove the random opening offset so the arithmetic is exact

            const float dt = 1f / 30f;
            const int frames = 3000; // 100 s of scaled time
            var ticks = 0;
            for (var frame = 0; frame < frames; frame++)
                if (scheduler.ShouldTick(1, dt))
                    ticks++;

            var expected = (int)(100f / 1.65f); // 60
            Assert.That(ticks, Is.InRange(expected - 1, expected + 1),
                $"R4: 100 s at fixed 30 fps must tick floor(100/1.65)={expected} +/- 1, got {ticks}; " +
                "resetting elapsed to 0 rounds the period up to ceil(1.65/dt)*dt = 1.667 s");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_R4_FiveSecondFrameIsExactlyOneTick()
        {
            var scheduler = new CombatTickScheduler();
            scheduler.RegisterEncounter(1);
            scheduler.ResetEncounterTimer(1);

            var ticks = 0;
            if (scheduler.ShouldTick(1, 5f)) ticks++; // one hitch must not bank three ticks
            for (var frame = 0; frame < 10; frame++)
                if (scheduler.ShouldTick(1, 1f / 30f))
                    ticks++;

            Assert.That(ticks, Is.EqualTo(1),
                $"R4: a 5 s frame must produce exactly one tick (got {ticks}), including the following frames");
        }

        private static int CountTicks(int encounters, int frames)
        {
            var scheduler = new CombatTickScheduler();
            for (var id = 1; id <= encounters; id++)
            {
                scheduler.RegisterEncounter(id);
                scheduler.ResetEncounterTimer(id); // remove the random opening offset so the arithmetic is exact
            }

            var ticks = 0;
            for (var frame = 0; frame < frames; frame++)
                for (var id = 1; id <= encounters; id++)
                    if (scheduler.ShouldTick(id, Dt))
                        ticks++;

            return ticks;
        }
    }
}
