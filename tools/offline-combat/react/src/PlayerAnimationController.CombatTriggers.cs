#region

using System;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Zombera.Combat;
using Zombera.Core;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.Characters
{
    public sealed partial class PlayerAnimationController
    {

        private void TriggerDodge()
        {
            if (ShouldSuppressDefensiveReaction()) return;

            if (_animator == null) return;

            var dodgeBaseClip = baseDodgeClip != null ? baseDodgeClip : baseLocomotionClip;
            var dodgeVariants = _dodgeVariants.Count > 0 ? _dodgeVariants : _locomotionVariants;
            TryApplyRandomVariant(dodgeBaseClip, dodgeVariants);

            // Randomly pick left or right dodge, falling back to whichever exists.
            var useLeft = _hasDodgeLeft && HasAnimatorState(dodgeLeftStateName);
            var useRight = _hasDodgeRight && HasAnimatorState(dodgeRightStateName);

            if (useLeft || useRight)
            {
                var pickLeft = useLeft && (!useRight || Random.value < 0.5f);
                var hash = pickLeft ? _dodgeHash : _dodgeRightHash;
                var state = pickLeft ? dodgeLeftStateName : dodgeRightStateName;

                // THE MOVE MUST MATCH THE CLIP.
                //
                // Dodge_Left and Dodge_Right are LATERAL steps carrying 1.93 m and 1.98 m of sideways root
                // translation. Two things were wrong: the displacement was a 0.24 m BACKSTEP, so the body leaned
                // sideways while the character travelled backwards; and the clip's own lateral travel was applied
                // as a pose offset that snapped back when the clip ended. Hence "it goes too far then returns to
                // the same position".
                //
                // The clip translation is now stripped, so this displacement is the only thing that moves the
                // unit, and it is aimed to the side the animation actually steps toward.
                var dodgeOpponent = ResolveEncounterOpponent();
                var dodgeDir = ResolveDodgeDirection(dodgeOpponent, pickLeft);
                var dodgeDistance = Mathf.Max(0f, dodgeStepDistance);
                var dodgeDuration = Mathf.Max(0.05f, dodgeStepDurationSeconds);

                StartDodgeFaceLock(dodgeOpponent, dodgeDuration);
                _unitController?.BeginDodgeStep(dodgeDir, dodgeDistance, dodgeDuration);
                ResetCombatTriggersExcept(hash);
                _animator.SetTrigger(hash);
                TryPlayFallbackState(state, true);
                return;
            }

            // Fallback to hit so dodge still has visual feedback on legacy controllers.
            if (_hasHit)
            {
                _animator.SetTrigger(_hitHash);
                TryPlayFallbackState(hitStateName, true);
                return;
            }

            TryPlayFallbackState(dodgeLeftStateName, false);
        }


        private Unit ResolveEncounterOpponent()
        {
            if (unit == null) unit = GetComponent<Unit>();

            if (unit == null) return null;

            if (_encounterManager == null)
                _encounterManager = CombatEncounterManager.Instance != null
                    ? CombatEncounterManager.Instance
                    : FindFirstObjectByType<CombatEncounterManager>();

            if (_encounterManager == null || !_encounterManager.IsUnitInEncounter(unit)) return null;

            if (!_encounterManager.TryGetEncounterOpponent(unit, out var encounterOpponent)) return null;

            if (encounterOpponent == null || !encounterOpponent.IsAlive) return null;

            return encounterOpponent;
        }


        /// <summary>
        ///     Direction a dodge step travels: sideways toward the side being stepped to, or backwards when the
        ///     sideways option is off.
        /// </summary>
        /// <remarks>
        ///     "Left" and "right" are resolved against the character's own facing, not the world, because the clips
        ///     are authored as a step to the character's left or right. With a facing target the character is
        ///     aligned to it, so its right hand side is what the animation means by right.
        /// </remarks>
        private Vector3 ResolveDodgeDirection(Unit dodgeOpponent, bool toLeft)
        {
            if (!dodgeSideways) return ResolveBackstepDirection(dodgeOpponent);

            var side = toLeft ? -transform.right : transform.right;
            side.y = 0f;

            if (side.sqrMagnitude > 0.0001f) return side.normalized;

            // Fall back to a backstep if the character has no usable facing.
            return ResolveBackstepDirection(dodgeOpponent);
        }


        private Vector3 ResolveBackstepDirection(Unit dodgeOpponent)
        {
            if (dodgeOpponent != null)
            {
                var awayFromOpponent = transform.position - dodgeOpponent.transform.position;
                awayFromOpponent.y = 0f;

                if (awayFromOpponent.sqrMagnitude > 0.0001f) return awayFromOpponent.normalized;
            }

            var fallback = -transform.forward;
            fallback.y = 0f;

            if (fallback.sqrMagnitude <= 0.0001f) return Vector3.back;

            return fallback.normalized;
        }


        private void StartDodgeFaceLock(Unit dodgeOpponent, float dodgeDuration)
        {
            if (_unitController == null) _unitController = GetComponent<UnitController>();

            if (_unitController == null || dodgeOpponent == null)
            {
                _dodgeFaceTarget = null;
                _dodgeFaceLockExpiresAt = 0f;
                return;
            }

            _dodgeFaceTarget = dodgeOpponent;
            _dodgeFaceLockExpiresAt = Time.time + Mathf.Max(0f, dodgeDuration + dodgeFaceLockExtraSeconds);
            _unitController.FacePositionInstant(dodgeOpponent.transform.position);
        }


        private void TickDodgeFaceLock()
        {
            if (_dodgeFaceTarget == null) return;

            if (_unitController == null) _unitController = GetComponent<UnitController>();

            if (_unitController == null
                || !_dodgeFaceTarget.IsAlive
                || Time.time > _dodgeFaceLockExpiresAt)
            {
                _dodgeFaceTarget = null;
                _dodgeFaceLockExpiresAt = 0f;
                return;
            }

            var turnSpeed = Mathf.Max(0f, dodgeFaceLockTurnSpeedDegreesPerSecond);
            if (turnSpeed <= 0f)
            {
                _unitController.FacePositionInstant(_dodgeFaceTarget.transform.position);
                return;
            }

            _unitController.RotateTowardsPosition(_dodgeFaceTarget.transform.position, turnSpeed);
        }


        // Restart, never queue: Player_Default's AnyState -> Hit transition has CanTransitionToSelf off.
        [Header("Hit Reaction Playback")] [SerializeField] [Min(0f)]
        private float hitReactionCrossFadeSeconds = 0.05f;

        private bool _loggedMissingHitReactionState;

        private void TriggerHit()
        {
            if (ShouldSuppressDefensiveReaction()) return;

            // Guard against multiple hits resolving in the same frame.
            if (Time.frameCount == _lastHitFrame) return;
            _lastHitFrame = Time.frameCount;

            if (_animator == null) return;

            TryApplyRandomVariant(baseHitClip, _hitVariants);

            // A hit that lands while Hit is already playing must restart it from frame 0. A trigger would stay
            // set until Hit exits and then replay the reaction late, out of sync with the damage.
            if (TryCrossFadeHitReaction()) return;

            LogMissingHitReactionStateOnce();
            var triggered = false;
            if (_hasHit)
            {
                ResetCombatTriggersExcept(_hitHash);
                _animator.SetTrigger(_hitHash);
                triggered = true;
            }

            TryPlayFallbackState(hitStateName, triggered);
        }


        private bool TryCrossFadeHitReaction()
        {
            if (string.IsNullOrWhiteSpace(hitStateName)) return false;

            const int baseLayer = 0;
            var stateHash = Animator.StringToHash(hitStateName);
            if (!_animator.HasState(baseLayer, stateHash)) return false;

            ResetAllCombatTriggers();
            _animator.CrossFadeInFixedTime(stateHash, Mathf.Max(0f, hitReactionCrossFadeSeconds), baseLayer, 0f);
            return true;
        }


        private void LogMissingHitReactionStateOnce()
        {
            if (_loggedMissingHitReactionState) return;

            _loggedMissingHitReactionState = true;
            Debug.LogWarning(
                $"[PlayerAnimationController] {name}: hit reaction state '{hitStateName}' is missing; " +
                "falling back to the hit trigger.");
        }


        private bool IsWithinAttackAnimationDistance(Unit defender)
        {
            var maxDistance = Mathf.Max(0f, maxAttackWindupAnimationDistance);
            if (maxDistance <= 0f || defender == null) return true;

            var delta = defender.transform.position - transform.position;
            delta.y = 0f;
            return delta.sqrMagnitude <= maxDistance * maxDistance;
        }


        private void ResetCombatTriggersExcept(int keepHash)
        {
            if (_animator == null) return;

            if (_hasAttack && _attackHash != keepHash) _animator.ResetTrigger(_attackHash);

            if (_hasDodgeLeft && _dodgeHash != keepHash) _animator.ResetTrigger(_dodgeHash);

            if (_hasDodgeRight && _dodgeRightHash != keepHash) _animator.ResetTrigger(_dodgeRightHash);

            if (_hasHit && _hitHash != keepHash) _animator.ResetTrigger(_hitHash);

            if (_hasCombatEntry && _combatEntryHash != keepHash) _animator.ResetTrigger(_combatEntryHash);
        }


        private bool HasAnimatorState(string stateName)
        {
            if (_animator == null || string.IsNullOrEmpty(stateName)) return false;
            var hash = Animator.StringToHash(stateName);
            // Check all layers for a state with this name hash.
            for (var layer = 0; layer < _animator.layerCount; layer++)
                if (_animator.HasState(layer, hash))
                    return true;
            return false;
        }


        private void ResetAllCombatTriggers()
        {
            if (_animator == null) return;

            if (_hasAttack) _animator.ResetTrigger(_attackHash);

            if (_hasDodgeLeft) _animator.ResetTrigger(_dodgeHash);

            if (_hasDodgeRight) _animator.ResetTrigger(_dodgeRightHash);

            if (_hasHit) _animator.ResetTrigger(_hitHash);

            if (_hasCombatEntry) _animator.ResetTrigger(_combatEntryHash);
        }


        private void TryPlayFallbackState(string stateName, bool triggerWasSet)
        {
            if (_animator == null || string.IsNullOrWhiteSpace(stateName)) return;

            if (!forceStateFallbackWhenTriggerSet && triggerWasSet) return;

            _ = TryCrossFadeState(stateName);
        }
    }
}
