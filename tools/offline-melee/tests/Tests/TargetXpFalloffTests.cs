// Target XP falloff tests: PLAN.md §3 award ring, idle reset, LRU eviction and allocation-free calls.
using System;
using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.OfflineMelee.Tests
{
    public sealed class TargetXpFalloffTests
    {
        [Test]
        public void FiveHitsOnSameTarget_PayOneThenSixtyThirtyTenZero()
        {
            var falloff = new TargetXpFalloff();
            var expected = new[] { 1.0f, 0.6f, 0.3f, 0.1f, 0f };

            for (var hit = 0; hit < expected.Length; hit++)
            {
                Assert.That(falloff.NextMultiplier(7, hit * 1f), Is.EqualTo(expected[hit]).Within(1e-6f),
                    "hit " + (hit + 1) + " on the same target");
            }

            Assert.That(falloff.NextMultiplier(7, 10f), Is.EqualTo(0f), "sixth hit pays nothing");
        }

        [Test]
        public void NewTarget_ResetsToFullAward()
        {
            var falloff = new TargetXpFalloff();
            for (var hit = 0; hit < 5; hit++)
            {
                falloff.NextMultiplier(7, hit);
            }

            Assert.That(falloff.NextMultiplier(7, 5f), Is.EqualTo(0f));
            Assert.That(falloff.NextMultiplier(8, 5f), Is.EqualTo(1f), "a different target starts at 100%");
        }

        [Test]
        public void SixtySecondsIdle_ResetsTheSameTarget()
        {
            var falloff = new TargetXpFalloff();
            for (var hit = 0; hit < 5; hit++)
            {
                falloff.NextMultiplier(7, hit);
            }

            // The last hit landed at t = 4, so exactly 60 s of idle is t = 64.
            Assert.That(falloff.NextMultiplier(7, 64f), Is.EqualTo(1f), "exactly 60 s idle resets");
        }

        [Test]
        public void FiftyNineSecondsIdle_DoesNotReset()
        {
            var falloff = new TargetXpFalloff();
            falloff.NextMultiplier(7, 0f);
            falloff.NextMultiplier(7, 1f);

            Assert.That(falloff.NextMultiplier(7, 59f), Is.EqualTo(0.3f), "59 s is still the third hit");
        }

        [Test]
        public void NinthDistinctTarget_EvictsTheOldest()
        {
            var falloff = new TargetXpFalloff();
            for (var target = 1; target <= 8; target++)
            {
                falloff.NextMultiplier(target, target - 1);
            }

            Assert.That(falloff.NextMultiplier(9, 8f), Is.EqualTo(1f), "ninth target is new");
            Assert.That(falloff.NextMultiplier(1, 9f), Is.EqualTo(1f), "target 1 was evicted, so it restarts at 100%");
        }

        [Test]
        public void TenThousandCalls_AllocateNothing()
        {
            var falloff = new TargetXpFalloff();
            for (var i = 0; i < 1000; i++)
            {
                falloff.NextMultiplier(i % TargetXpFalloff.Capacity, i * 0.01f);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10000; i++)
            {
                falloff.NextMultiplier(i % TargetXpFalloff.Capacity, 500f + (i * 0.001f));
            }

            var after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0), "the falloff ring must not allocate per call");
        }
    }
}
