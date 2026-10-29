// Scope: the per-frame block-vs-hit-flesh suppression rule (order-agnostic, fixed buffers, no allocations).

#region

using System;
using NUnit.Framework;
using UnityEngine;

#endregion

namespace Zombera.Audio.Tests
{
    public sealed class SfxHitSuppressionTests
    {
        private static Vector3 At(float x)
        {
            return new Vector3(x, 0f, 0f);
        }

        [Test]
        public void BlockBeforeHit_SuppressesSameFrame()
        {
            var rule = new SfxHitSuppression();

            Assert.That(rule.MarkBlocked(7, 100), Is.True);
            Assert.That(rule.TryDeferHit(7, 100, At(1f)), Is.True);
            Assert.That(rule.TryTakeReady(100, out var hit, out var suppressed), Is.True);
            Assert.That(suppressed, Is.True);
            Assert.That(hit.Position, Is.EqualTo(At(1f)));
        }

        [Test]
        public void HitBeforeBlock_SuppressesOnRelease()
        {
            // The tick event arrives first; the block is published later in the same frame. Deferral is what makes
            // the rule hold in this order: nothing is released until LateUpdate.
            var rule = new SfxHitSuppression();

            Assert.That(rule.TryDeferHit(7, 100, At(1f)), Is.True);
            Assert.That(rule.MarkBlocked(7, 100), Is.True);
            Assert.That(rule.TryTakeReady(100, out _, out var suppressed), Is.True);
            Assert.That(suppressed, Is.True);
        }

        [Test]
        public void UnblockedHit_Plays()
        {
            var rule = new SfxHitSuppression();

            Assert.That(rule.TryDeferHit(7, 100, At(2f)), Is.True);
            Assert.That(rule.TryTakeReady(100, out var hit, out var suppressed), Is.True);
            Assert.That(suppressed, Is.False);
            Assert.That(hit.DefenderId, Is.EqualTo(7));
            Assert.That(hit.Frame, Is.EqualTo(100));
            Assert.That(hit.Position, Is.EqualTo(At(2f)));
        }

        [Test]
        public void BlockForAnotherDefender_DoesNotSuppress()
        {
            var rule = new SfxHitSuppression();

            rule.MarkBlocked(7, 100);
            rule.TryDeferHit(8, 100, At(1f));

            Assert.That(rule.TryTakeReady(100, out _, out var suppressed), Is.True);
            Assert.That(suppressed, Is.False);
        }

        [Test]
        public void BlockOnAnotherFrame_DoesNotSuppress()
        {
            var rule = new SfxHitSuppression();

            rule.MarkBlocked(7, 100);
            rule.TryDeferHit(7, 101, At(1f));

            Assert.That(rule.TryTakeReady(101, out _, out var suppressed), Is.True);
            Assert.That(suppressed, Is.False);
        }

        [Test]
        public void DuplicateBlock_IsRecordedOnce()
        {
            var rule = new SfxHitSuppression();

            rule.MarkBlocked(7, 100);
            rule.MarkBlocked(7, 100);

            Assert.That(rule.BlockedCount, Is.EqualTo(1));
        }

        [Test]
        public void PruneBlocksBefore_DropsOnlyOlderFrames()
        {
            var rule = new SfxHitSuppression();

            rule.MarkBlocked(7, 100);
            rule.MarkBlocked(8, 101);
            rule.PruneBlocksBefore(101);

            Assert.That(rule.BlockedCount, Is.EqualTo(1));
            Assert.That(rule.IsBlocked(7, 100), Is.False);
            Assert.That(rule.IsBlocked(8, 101), Is.True);
        }

        [Test]
        public void FullPendingBuffer_RefusesExtraWithoutDroppingQueuedHits()
        {
            var rule = new SfxHitSuppression(2);

            Assert.That(rule.TryDeferHit(1, 100, At(1f)), Is.True);
            Assert.That(rule.TryDeferHit(2, 100, At(2f)), Is.True);
            Assert.That(rule.TryDeferHit(3, 100, At(3f)), Is.False);
            Assert.That(rule.PendingCount, Is.EqualTo(2));

            Assert.That(rule.TryTakeReady(100, out var first, out _), Is.True);
            Assert.That(rule.TryTakeReady(100, out var second, out _), Is.True);
            Assert.That(first.DefenderId, Is.EqualTo(1));
            Assert.That(second.DefenderId, Is.EqualTo(2));
            Assert.That(rule.TryTakeReady(100, out _, out _), Is.False);
        }

        [Test]
        public void TakeReady_IgnoresFutureFrames()
        {
            var rule = new SfxHitSuppression();

            rule.TryDeferHit(7, 101, At(1f));

            Assert.That(rule.TryTakeReady(100, out _, out _), Is.False);
            Assert.That(rule.PendingCount, Is.EqualTo(1));
        }

        [Test]
        public void TakeReady_ReleasesOldestFrameFirst()
        {
            var rule = new SfxHitSuppression();

            rule.TryDeferHit(7, 101, At(1f));
            rule.TryDeferHit(8, 100, At(2f));

            Assert.That(rule.TryTakeReady(101, out var first, out _), Is.True);
            Assert.That(first.Frame, Is.EqualTo(100));
        }

        [Test]
        public void Reset_ClearsPendingAndBlocks()
        {
            var rule = new SfxHitSuppression();

            rule.MarkBlocked(7, 100);
            rule.TryDeferHit(7, 100, At(1f));
            rule.Reset();

            Assert.That(rule.PendingCount, Is.Zero);
            Assert.That(rule.BlockedCount, Is.Zero);
            Assert.That(rule.IsBlocked(7, 100), Is.False);
        }

        [Test]
        public void GrazeThenSameFrameBlock_PlaysNothing()
        {
            // A blocked graze must be absorbed by the same deferred rule that absorbs a blocked clean hit.
            var rule = new SfxHitSuppression();

            Assert.That(rule.TryDeferHit(7, 100, At(1f), SfxRouting.GrazeVolumeScale), Is.True);
            Assert.That(rule.MarkBlocked(7, 100), Is.True);
            Assert.That(rule.TryTakeReady(100, out _, out var suppressed), Is.True);
            Assert.That(suppressed, Is.True);
        }

        [Test]
        public void GrazeOnOneDefender_BlockOnAnother_ReleasesAtHalfVolume()
        {
            var rule = new SfxHitSuppression();

            rule.MarkBlocked(8, 100);
            Assert.That(rule.TryDeferHit(7, 100, At(1f), SfxRouting.GrazeVolumeScale), Is.True);
            Assert.That(rule.TryTakeReady(100, out var hit, out var suppressed), Is.True);
            Assert.That(suppressed, Is.False);
            Assert.That(hit.DefenderId, Is.EqualTo(7));
            Assert.That(hit.VolumeScale, Is.EqualTo(SfxRouting.GrazeVolumeScale));
        }

        [Test]
        public void CleanHitRecord_DefaultsToFullVolume()
        {
            var rule = new SfxHitSuppression();

            Assert.That(rule.TryDeferHit(7, 100, At(1f)), Is.True);
            Assert.That(rule.TryTakeReady(100, out var hit, out _), Is.True);
            Assert.That(hit.VolumeScale, Is.EqualTo(1f));
        }

        [Test]
        public void SteadyState_DoesNotAllocate()
        {
            var rule = new SfxHitSuppression();
            var position = At(1f);

            // Warm the JIT and every branch before measuring.
            for (var i = 0; i < 64; i++) Step(rule, i, position);

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1_000; i++) Step(rule, i, position);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.LessThan(512), "steady-state suppression must not allocate");
        }

        private static void Step(SfxHitSuppression rule, int frame, Vector3 position)
        {
            rule.PruneBlocksBefore(frame);
            rule.MarkBlocked(frame & 7, frame);
            rule.TryDeferHit(frame & 7, frame, position);
            while (rule.TryTakeReady(frame, out _, out _))
            {
            }
        }
    }
}
