// Scope: pure break/parry/block cue routing shared by SfxGameplayBridge and its offline EditMode tests.

#region

using UnityEngine;

#endregion

namespace Zombera.Audio
{
    /// <summary>Where a routed block cue goes: the live bridge, or a test recorder.</summary>
    public interface ISfxCueSink
    {
        void Play(SfxCueKind kind, Vector3 position, string sourceTag);
    }

    /// <summary>
    ///     The bridge's two block handlers with the Unity parts removed. A break always plays the crack, and adds the
    ///     hurt grunt when the hold drained to 0 stamina (that break publishes no blocked-hit event). A blocked hit
    ///     first marks the hit-flesh suppression that the bridge already relied on, then is dropped when the same
    ///     defender broke on the same frame, otherwise it plays the parry or the unchanged block cue.
    ///     Fixed buffers only: nothing is allocated per event.
    /// </summary>
    public sealed class SfxBlockCueRoute
    {
        /// <summary>The block/parry cue tag, unchanged from v1.</summary>
        public const string TagBlock = "combat.block";

        public const string TagBlockBreak = "block.break";
        public const string TagBlockGrunt = "block.grunt";

        private readonly SfxBlockCueSelector _selector;

        public SfxBlockCueRoute() : this(new SfxBlockCueSelector())
        {
        }

        public SfxBlockCueRoute(SfxBlockCueSelector selector)
        {
            _selector = selector ?? new SfxBlockCueSelector();
        }

        /// <summary>Plays the crack, plus the grunt on an out-of-stamina break.</summary>
        public SfxBlockBreakResult OnBroken(ISfxCueSink sink, int defenderId, int frame, Vector3 position,
            bool outOfStamina)
        {
            var result = _selector.OnBroken(defenderId, frame, outOfStamina);
            if (result.PlaysBlockBreak) sink.Play(SfxCueKind.MeleeBlockBreak, position, TagBlockBreak);
            if (result.AddGrunt) sink.Play(SfxCueKind.TakedownFailStruggle, position, TagBlockGrunt);
            return result;
        }

        /// <summary>
        ///     Marks the same-frame block for hit-flesh suppression, then plays the cue the selector allows.
        ///     Nothing plays when the selector returns <c>null</c>, but the suppression mark is kept: it is what
        ///     stops the deferred flesh hit.
        /// </summary>
        public SfxCueKind? OnBlockedHit(ISfxCueSink sink, SfxHitSuppression suppression, int defenderId, int frame,
            Vector3 position, bool parried)
        {
            suppression.MarkBlocked(defenderId, frame);
            var cue = _selector.OnBlockedHit(defenderId, frame, parried);
            if (cue.HasValue) sink.Play(cue.Value, position, TagBlock);
            return cue;
        }

        public void Reset()
        {
            _selector.Reset();
        }
    }
}
