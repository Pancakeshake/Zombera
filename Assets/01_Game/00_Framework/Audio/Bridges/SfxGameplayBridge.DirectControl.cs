// Scope: direct-control dodge/block/break cues and the per-frame guard that stops a blocked hit also playing hit flesh.

#region

using UnityEngine;
using Zombera.Characters.DirectControl;
using Zombera.Core;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: the live DirectControl owner API
    ///     (<c>UnitDodgedEvent</c>, <c>UnitBlockedHitEvent</c>, <c>UnitBlockBrokenEvent</c>) and the hit-flesh
    ///     double-play guard. Cue choice lives in <see cref="SfxBlockCueRoute" /> so it is testable offline.
    /// </summary>
    public sealed partial class SfxGameplayBridge : ISfxCueSink
    {
        private const string TagDodge = "combat.dodge";

        // Plain C# buffers, not Unity objects: safe in a MonoBehaviour field initializer.
        private readonly SfxHitSuppression _hitSuppression = new SfxHitSuppression();
        private readonly SfxBlockCueRoute _blockCues = new SfxBlockCueRoute();

        private void SubscribeDirectControl(CoreEventBus bus)
        {
            bus.Subscribe<UnitDodgedEvent>(OnDodged);
            bus.Subscribe<UnitBlockedHitEvent>(OnBlockedHit);
            bus.Subscribe<UnitBlockBrokenEvent>(OnBroken);
        }

        private void UnsubscribeDirectControl(CoreEventBus bus)
        {
            bus.Unsubscribe<UnitDodgedEvent>(OnDodged);
            bus.Unsubscribe<UnitBlockedHitEvent>(OnBlockedHit);
            bus.Unsubscribe<UnitBlockBrokenEvent>(OnBroken);
            _hitSuppression.Reset();
            _blockCues.Reset();
        }

        private void OnDodged(UnitDodgedEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxRouting.ForDodge(), gameEvent.Position, TagDodge);
        }

        /// <summary>
        ///     A breaking hit publishes this first and the blocked hit later in the same frame, so the crack is the
        ///     only sound. An out-of-stamina break publishes no hit event at all and adds the hurt grunt.
        /// </summary>
        private void OnBroken(UnitBlockBrokenEvent gameEvent)
        {
            if (!GameplayActive() || gameEvent.Unit == null) return;

            _blockCues.OnBroken(this, gameEvent.Unit.GetInstanceID(), Time.frameCount, gameEvent.Position,
                gameEvent.OutOfStamina);
        }

        private void OnBlockedHit(UnitBlockedHitEvent gameEvent)
        {
            if (!GameplayActive() || gameEvent.Defender == null) return;

            _blockCues.OnBlockedHit(this, _hitSuppression, gameEvent.Defender.GetInstanceID(), Time.frameCount,
                gameEvent.Position, gameEvent.Parried);
        }

        void ISfxCueSink.Play(SfxCueKind kind, Vector3 position, string sourceTag)
        {
            Play(kind, position, sourceTag);
        }

        /// <summary>Releases this frame's deferred hit cues, dropping the ones a block absorbed.</summary>
        private void LateUpdate()
        {
            var frame = Time.frameCount;
            _hitSuppression.PruneBlocksBefore(frame);
            while (_hitSuppression.TryTakeReady(frame, out var hit, out var suppressed))
            {
                if (suppressed) continue;
                Play(SfxRouting.ForTickResolved(true), hit.Position, TagHit, hit.VolumeScale);
            }

            FlushPendingImpacts();
        }
    }
}
