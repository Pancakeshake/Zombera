// Scope: EditMode coverage for the pure break/parry/block cue selector.

#region

using NUnit.Framework;

#endregion

namespace Zombera.Audio.Tests
{
    public sealed class SfxBlockCueSelectorTests
    {
        [Test]
        public void BreakThenSameFrameHit_PlaysOnlyBlockBreak()
        {
            var selector = new SfxBlockCueSelector();

            var result = selector.OnBroken(42, 100, false);

            Assert.That(result.PlaysBlockBreak, Is.True);
            Assert.That(result.AddGrunt, Is.False);
            Assert.That(selector.OnBlockedHit(42, 100, false), Is.Null, "same-frame block after a break");
        }

        [Test]
        public void BlockedHitWithoutBreak_KeepsTheExistingBlockCue()
        {
            var selector = new SfxBlockCueSelector();

            Assert.That(selector.OnBlockedHit(7, 5, false), Is.EqualTo(SfxCueKind.MeleeBlock));
        }

        [Test]
        public void ParriedHitWithoutBreak_PlaysTheParryCue()
        {
            var selector = new SfxBlockCueSelector();

            Assert.That(selector.OnBlockedHit(7, 5, true), Is.EqualTo(SfxCueKind.MeleeParry));
        }

        [Test]
        public void ParriedHitAfterSameFrameBreak_StaysSilent()
        {
            var selector = new SfxBlockCueSelector();

            selector.OnBroken(7, 5, false);

            Assert.That(selector.OnBlockedHit(7, 5, true), Is.Null);
        }

        [Test]
        public void BreakInAnEarlierFrame_DoesNotSuppressTheNextFrame()
        {
            var selector = new SfxBlockCueSelector();

            selector.OnBroken(7, 100, false);

            Assert.That(selector.OnBlockedHit(7, 101, false), Is.EqualTo(SfxCueKind.MeleeBlock));
        }

        [Test]
        public void TwoDefendersInOneFrame_OnlyTheBreakerIsSuppressed()
        {
            var selector = new SfxBlockCueSelector();

            selector.OnBroken(1, 10, false);

            Assert.That(selector.OnBlockedHit(1, 10, false), Is.Null, "defender 1 broke");
            Assert.That(selector.OnBlockedHit(2, 10, false), Is.EqualTo(SfxCueKind.MeleeBlock),
                "defender 2 did not break");
        }

        [TestCase(int.MinValue)]
        [TestCase(-987654)]
        [TestCase(0)]
        [TestCase(123456)]
        [TestCase(int.MaxValue)]
        public void AnyIntId_IsAValidDefenderKey(int defenderId)
        {
            var selector = new SfxBlockCueSelector();

            selector.OnBroken(defenderId, 3, false);

            var otherId = defenderId == 0 ? 1 : 0;
            Assert.That(selector.OnBlockedHit(defenderId, 3, false), Is.Null);
            Assert.That(selector.OnBlockedHit(otherId, 3, false), Is.EqualTo(SfxCueKind.MeleeBlock));
        }

        [Test]
        public void OutOfStaminaBreak_AddsTheGrunt()
        {
            var selector = new SfxBlockCueSelector();

            Assert.That(selector.OnBroken(1, 1, true).AddGrunt, Is.True);
            Assert.That(selector.OnBroken(2, 1, false).AddGrunt, Is.False);
        }

        [Test]
        public void TableWrap_AtThirtyTwoBreakersInOneFrame_NeverSuppressesANonBreaker()
        {
            var selector = new SfxBlockCueSelector();
            Assert.That(selector.Capacity, Is.EqualTo(16), "the selector keeps a small fixed table");

            for (var defenderId = 0; defenderId < 32; defenderId++) selector.OnBroken(defenderId, 77, false);

            for (var defenderId = 0; defenderId < 32; defenderId++)
            {
                var cue = selector.OnBlockedHit(defenderId, 77, false);
                if (!cue.HasValue) continue;
                Assert.That(cue.Value, Is.EqualTo(SfxCueKind.MeleeBlock),
                    "a wrapped table may lose a breaker but must never invent one: " + defenderId);
            }

            Assert.That(selector.OnBlockedHit(999, 77, false), Is.EqualTo(SfxCueKind.MeleeBlock),
                "defender 999 never broke, so it still blocks");
            Assert.That(selector.Count, Is.LessThanOrEqualTo(selector.Capacity));
        }

        [Test]
        public void StaleFrames_AreReusedByNewBreaks()
        {
            var selector = new SfxBlockCueSelector();
            for (var defenderId = 0; defenderId < selector.Capacity; defenderId++)
                selector.OnBroken(defenderId, 1, false);

            selector.OnBroken(500, 2, false);

            Assert.That(selector.OnBlockedHit(500, 2, false), Is.Null);
            Assert.That(selector.Count, Is.EqualTo(1), "frame-1 records were pruned and the table was reused");
        }

        [Test]
        public void DuplicateBreakRecord_DoesNotGrowTheTable()
        {
            var selector = new SfxBlockCueSelector();

            selector.OnBroken(1, 4, false);
            selector.OnBroken(1, 4, false);

            Assert.That(selector.Count, Is.EqualTo(1));
        }

        [Test]
        public void Reset_ForgetsEveryBreak()
        {
            var selector = new SfxBlockCueSelector();
            selector.OnBroken(1, 4, false);

            selector.Reset();

            Assert.That(selector.Count, Is.Zero);
            Assert.That(selector.OnBlockedHit(1, 4, false), Is.EqualTo(SfxCueKind.MeleeBlock));
        }

        [Test]
        public void NonPositiveCapacity_IsClampedToOne()
        {
            var selector = new SfxBlockCueSelector(0);

            Assert.That(selector.Capacity, Is.EqualTo(1));
            selector.OnBroken(1, 1, false);
            Assert.That(selector.OnBlockedHit(1, 1, false), Is.Null);
        }
    }
}
