// Scope: direct-control dodge/block cues and the per-frame guard that stops a blocked hit also playing hit flesh.

#region

using UnityEngine;
using Zombera.Characters.DirectControl;
using Zombera.Core;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: the live DirectControl owner API
    ///     (<c>UnitDodgedEvent</c>, <c>UnitBlockedHitEvent</c>) and the hit-flesh double-play guard.
    /// </summary>
    public sealed partial class SfxGameplayBridge
    {
        private const string TagBlock = "combat.block";
        private const string TagDodge = "combat.dodge";

        // Plain C# buffer, not a Unity object: safe in a MonoBehaviour field initializer.
        private readonly SfxHitSuppression _hitSuppression = new SfxHitSuppression();

        private void SubscribeDirectControl(CoreEventBus bus)
        {
            bus.Subscribe<UnitDodgedEvent>(OnDodged);
            bus.Subscribe<UnitBlockedHitEvent>(OnBlockedHit);
        }

        private void UnsubscribeDirectControl(CoreEventBus bus)
        {
            bus.Unsubscribe<UnitDodgedEvent>(OnDodged);
            bus.Unsubscribe<UnitBlockedHitEvent>(OnBlockedHit);
            _hitSuppression.Reset();
        }

        private void OnDodged(UnitDodgedEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxRouting.ForDodge(), gameEvent.Position, TagDodge);
        }

        private void OnBlockedHit(UnitBlockedHitEvent gameEvent)
        {
            if (!GameplayActive() || gameEvent.Defender == null) return;

            _hitSuppression.MarkBlocked(gameEvent.Defender.GetInstanceID(), Time.frameCount);
            Play(SfxRouting.ForBlockedHit(), gameEvent.Position, TagBlock);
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
        }
    }
}
