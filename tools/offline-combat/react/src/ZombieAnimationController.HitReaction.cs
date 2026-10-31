// ZombieAnimationController.HitReaction.cs
// Scope: hit reaction playback. A landed hit restarts the reaction from frame 0 with a direct cross-fade
// instead of a queued trigger (the controller's Hit transition has CanTransitionToSelf off), the state hash is
// cached across hits, and a missing Hit state falls back to the hit trigger with one warning.

#region

using System;
using UnityEngine;
using Zombera.Combat;

#endregion

namespace Zombera.AI
{
    public sealed partial class ZombieAnimationController
    {
        // The reaction is restarted with a cross-fade, not queued through the trigger: the controller's Hit
        // transition has CanTransitionToSelf off, so a hit landing mid-reaction would leave the trigger set and
        // replay the animation when Hit exits. 0.05 s is the controller's own Hit entry duration.
        [Header("Hit Reaction Playback")] [SerializeField]
        private string hitReactionStateName = "Hit";

        [SerializeField] [Min(0f)] private float hitReactionCrossFadeSeconds = 0.05f;

        private const int BaseLayer = 0;
        private bool _loggedMissingHitReactionState;

        // Resolved once per distinct state name, not once per hit: Animator.StringToHash is only paid when the
        // serialized name changes (inspector edit or a script-side remap).
        private int _hitReactionStateHash;
        private string _cachedHitReactionStateName;


        private void TriggerHit(
            CombatReactionArea preferredReactionArea = CombatReactionArea.Default,
            float damage = 0f,
            float stunChance01 = 0f)
        {
            if (Time.frameCount == _lastHitTriggerFrame) return;

            _lastHitTriggerFrame = Time.frameCount;

            if (animator == null) return;

            if (!TryApplyHitReactionVariant(preferredReactionArea, damage, stunChance01))
                TryApplyRandomVariant(baseHitClip, _hitVariants, true);

            if (TryCrossFadeHitReaction()) return;

            LogMissingHitReactionStateOnce();
            if (_hasHitTrigger) animator.SetTrigger(_hitTriggerHash);
        }


        /// <summary>
        ///     Restarts the reaction from frame 0 even when it is already playing. A trigger cannot do that: the
        ///     controller's Hit transition has CanTransitionToSelf off, so a hit that lands mid-reaction would
        ///     leave the trigger set and replay the animation late, when Hit exits.
        /// </summary>
        private bool TryCrossFadeHitReaction()
        {
            if (string.IsNullOrWhiteSpace(hitReactionStateName)) return false;

            var stateHash = ResolveHitReactionStateHash();
            if (!animator.HasState(BaseLayer, stateHash)) return false;

            // Same pattern as CombatSwingAnimator: the cross-fade enters the state directly, so the trigger is
            // cleared instead of left queued (it would fire again when this state exits).
            if (_hasHitTrigger) animator.ResetTrigger(_hitTriggerHash);

            animator.CrossFadeInFixedTime(stateHash, Mathf.Max(0f, hitReactionCrossFadeSeconds), BaseLayer, 0f);
            return true;
        }


        /// <summary>
        ///     Returns the cached Hit state hash, re-resolving only when <see cref="hitReactionStateName" /> changed.
        /// </summary>
        private int ResolveHitReactionStateHash()
        {
            if (string.Equals(_cachedHitReactionStateName, hitReactionStateName, StringComparison.Ordinal))
                return _hitReactionStateHash;

            _cachedHitReactionStateName = hitReactionStateName;
            _hitReactionStateHash = string.IsNullOrWhiteSpace(hitReactionStateName)
                ? 0
                : Animator.StringToHash(hitReactionStateName);
            return _hitReactionStateHash;
        }


        private void LogMissingHitReactionStateOnce()
        {
            if (_loggedMissingHitReactionState) return;

            _loggedMissingHitReactionState = true;
            Debug.LogWarning(
                $"[ZombieAnimationController] {name}: hit reaction state '{hitReactionStateName}' is missing; " +
                "falling back to the hit trigger.");
        }
    }
}
