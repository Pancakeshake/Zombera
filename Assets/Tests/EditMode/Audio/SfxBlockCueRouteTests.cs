// Scope: EditMode coverage for the break/parry/block cue route the direct-control bridge drives.

#region

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

#endregion

namespace Zombera.Audio.Tests
{
    public sealed class SfxBlockCueRouteTests
    {
        private static readonly Vector3 Pos = new Vector3(1f, 2f, 3f);

        private readonly struct Play
        {
            public readonly SfxCueKind Kind;
            public readonly string Tag;

            public Play(SfxCueKind kind, string tag)
            {
                Kind = kind;
                Tag = tag;
            }
        }

        private sealed class Recorder : ISfxCueSink
        {
            private readonly List<Play> _plays = new List<Play>();

            public int Count => _plays.Count;
            public Play this[int index] => _plays[index];

            public SfxCueKind[] Kinds
            {
                get
                {
                    var kinds = new SfxCueKind[_plays.Count];
                    for (var i = 0; i < kinds.Length; i++) kinds[i] = _plays[i].Kind;
                    return kinds;
                }
            }

            public void Play(SfxCueKind kind, Vector3 position, string sourceTag)
            {
                Assert.That(position, Is.EqualTo(Pos), "a routed cue plays at the event position");
                _plays.Add(new Play(kind, sourceTag));
            }
        }

        [Test]
        public void BreakThenSameFrameBlockedHit_PlaysExactlyOneBlockBreak()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();
            var suppression = new SfxHitSuppression();

            route.OnBroken(plays, 42, 100, Pos, false);
            var cue = route.OnBlockedHit(plays, suppression, 42, 100, Pos, false);

            Assert.That(cue, Is.Null, "the same-frame blocked hit is silent");
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlockBreak }));
            Assert.That(plays[0].Tag, Is.EqualTo(SfxBlockCueRoute.TagBlockBreak));
        }

        [Test]
        public void BreakThenSameFrameParriedHit_PlaysExactlyOneBlockBreak()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();

            route.OnBroken(plays, 42, 100, Pos, false);
            var cue = route.OnBlockedHit(plays, new SfxHitSuppression(), 42, 100, Pos, true);

            Assert.That(cue, Is.Null);
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlockBreak }));
        }

        [Test]
        public void ParriedHitWithoutBreak_PlaysTheParryCue()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();

            var cue = route.OnBlockedHit(plays, new SfxHitSuppression(), 7, 5, Pos, true);

            Assert.That(cue, Is.EqualTo(SfxCueKind.MeleeParry));
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeParry }));
            Assert.That(plays[0].Tag, Is.EqualTo(SfxBlockCueRoute.TagBlock));
        }

        [Test]
        public void PlainBlockedHit_KeepsTheExistingBlockCue()
        {
            // CONTROL: byte-for-byte the cue and tag v3h played for every blocked hit.
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();

            var cue = route.OnBlockedHit(plays, new SfxHitSuppression(), 7, 5, Pos, false);

            Assert.That(cue, Is.EqualTo(SfxCueKind.MeleeBlock));
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlock }));
            Assert.That(plays[0].Tag, Is.EqualTo("combat.block"));
        }

        [Test]
        public void OutOfStaminaBreak_PlaysTheCrackAndTheGrunt()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();

            var result = route.OnBroken(plays, 3, 12, Pos, true);

            Assert.That(result.PlaysBlockBreak, Is.True);
            Assert.That(result.AddGrunt, Is.True);
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlockBreak, SfxCueKind.TakedownFailStruggle }));
            Assert.That(plays[0].Tag, Is.EqualTo("block.break"));
            Assert.That(plays[1].Tag, Is.EqualTo("block.grunt"));
        }

        [Test]
        public void HitBreak_PlaysTheCrackWithoutTheGrunt()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();

            var result = route.OnBroken(plays, 3, 12, Pos, false);

            Assert.That(result.AddGrunt, Is.False);
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlockBreak }));
        }

        [Test]
        public void PlainBlockedHit_SuppressesTheDeferredFleshHit()
        {
            AssertBlockedHitSuppressesFlesh(false, false);
        }

        [Test]
        public void ParriedHit_SuppressesTheDeferredFleshHit()
        {
            AssertBlockedHitSuppressesFlesh(true, false);
        }

        [Test]
        public void BreakThenBlockedHit_SuppressesTheDeferredFleshHit()
        {
            AssertBlockedHitSuppressesFlesh(false, true);
        }

        [Test]
        public void BreakOnOneDefender_LeavesAnotherDefendersBlockAudible()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();
            var suppression = new SfxHitSuppression();

            route.OnBroken(plays, 1, 10, Pos, false);
            route.OnBlockedHit(plays, suppression, 2, 10, Pos, false);

            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlockBreak, SfxCueKind.MeleeBlock }));
            Assert.That(suppression.IsBlocked(2, 10), Is.True);
        }

        [Test]
        public void BreakInAnEarlierFrame_DoesNotSilenceTheNextFrameBlock()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();

            route.OnBroken(plays, 7, 10, Pos, false);
            var cue = route.OnBlockedHit(plays, new SfxHitSuppression(), 7, 11, Pos, false);

            Assert.That(cue, Is.EqualTo(SfxCueKind.MeleeBlock));
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlockBreak, SfxCueKind.MeleeBlock }));
        }

        [TestCase(int.MinValue)]
        [TestCase(-987654)]
        [TestCase(0)]
        public void AnyIntId_IsAValidDefenderKey(int defenderId)
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();
            var suppression = new SfxHitSuppression();

            route.OnBroken(plays, defenderId, 4, Pos, false);
            var cue = route.OnBlockedHit(plays, suppression, defenderId, 4, Pos, true);

            Assert.That(cue, Is.Null);
            Assert.That(plays.Kinds, Is.EqualTo(new[] { SfxCueKind.MeleeBlockBreak }));
            Assert.That(suppression.IsBlocked(defenderId, 4), Is.True);
        }

        [Test]
        public void Reset_ForgetsTheBreakSoTheNextFrameBlockPlays()
        {
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();

            route.OnBroken(plays, 7, 10, Pos, false);
            route.Reset();

            Assert.That(route.OnBlockedHit(plays, new SfxHitSuppression(), 7, 10, Pos, false),
                Is.EqualTo(SfxCueKind.MeleeBlock));
        }

        /// <summary>
        ///     The bridge defers the tick's hit-flesh cue and marks the block on the same frame; the deferred cue must
        ///     then be dropped, whether the hit is plain, parried or the same frame as a break.
        /// </summary>
        private static void AssertBlockedHitSuppressesFlesh(bool parried, bool broken)
        {
            const int defenderId = 7;
            const int frame = 9;
            var route = new SfxBlockCueRoute();
            var plays = new Recorder();
            var suppression = new SfxHitSuppression();
            Assert.That(suppression.TryDeferHit(defenderId, frame, Pos), Is.True, "hit-flesh cue deferred");

            if (broken) route.OnBroken(plays, defenderId, frame, Pos, false);
            route.OnBlockedHit(plays, suppression, defenderId, frame, Pos, parried);

            Assert.That(suppression.TryTakeReady(frame, out _, out var suppressed), Is.True, "deferred cue released");
            Assert.That(suppressed, Is.True, "the blocked hit absorbs the deferred flesh cue");
        }
    }
}
