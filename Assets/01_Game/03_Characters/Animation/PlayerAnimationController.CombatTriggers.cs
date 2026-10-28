#region

using System;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Core;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.Characters
{
    public sealed partial class PlayerAnimationController
    {

        private CachedWeightedAttackOption TriggerAttack()
        {
            RefreshCombatStateHold();

            // An attack is combat activity, and the sheath system has no other way to know about it. Nothing else
            // on the player's attack path reaches WeaponSystem - the attack starts an encounter and returns - so
            // without this the intent window expires while the player is still swinging and the katana puts
            // itself away mid-fight.
            if (weaponSystem == null) weaponSystem = GetComponent<WeaponSystem>();
            weaponSystem?.MarkCombatActivity();

            var selectedAttack = ResolveSelectedAttackOption();

            if (_animator == null) return selectedAttack;

            // A MELEE SWING IS DRIVEN BY THE COMBO CHAIN, NOT BY THE SINGLE SWORD TRIGGER.
            //
            // The weighted table holds exactly one melee option, so every katana attack resolved to the same
            // trigger and the same state - the nine sword states built alongside this were unreachable, and a
            // repeated swing simply restarted the same swing. The animator cannot express the chain on its own
            // because one trigger owns the whole sword path, so the chain index lives here and each link is
            // played by trigger plus an explicit cross-fade.
            if (selectedAttack.AttackStyle == CombatAttackStyle.SwordSlash && TryTriggerSwordCombo(selectedAttack))
                return selectedAttack;

            // An unarmed strike ends the chain, so the next melee swing starts from the first link.
            ResetSwordCombo();

            if (!TryApplyFilteredAttackVariant(selectedAttack.ClipNameKeywords))
                TryApplyRandomVariant(baseAttackClip, _attackVariants);

            var triggered = false;

            if (selectedAttack.HasTrigger)
            {
                var triggerHash = selectedAttack.TriggerHash;
                ResetCombatTriggersExcept(triggerHash);
                _animator.SetTrigger(triggerHash);
                triggered = true;
            }
            else if (_hasAttack)
            {
                ResetCombatTriggersExcept(_attackHash);
                _animator.SetTrigger(_attackHash);
                triggered = true;
            }

            var fallbackStateName = !string.IsNullOrWhiteSpace(selectedAttack.FallbackStateName)
                ? selectedAttack.FallbackStateName
                : attackStateName;

            TryPlayFallbackState(fallbackStateName, triggered);

            if (!string.Equals(fallbackStateName, attackStateName, StringComparison.Ordinal))
                TryPlayFallbackState(attackStateName, triggered);

            if (suppressDefensiveReactionsWhileAttacking)
                _defensiveReactionSuppressUntilTime = Mathf.Max(
                    _defensiveReactionSuppressUntilTime,
                    Time.time + Mathf.Max(0f, defensiveReactionSuppressAfterAttackTriggerSeconds));

            return selectedAttack;
        }


        /// <summary>
        ///     Advances the melee combo by one link and plays it. Returns false when the chain does not apply, so
        ///     the caller falls through to the ordinary attack path.
        /// </summary>
        private bool TryTriggerSwordCombo(CachedWeightedAttackOption selectedAttack)
        {
            if (swordComboStateNames == null || swordComboStateNames.Length == 0) return false;

            _swordComboIndex = AdvanceSwordComboIndex();
            _swordComboExpiresAt = Time.time + Mathf.Max(0f, swordComboWindowSeconds);

            var stateName = swordComboStateNames[_swordComboIndex];
            if (string.IsNullOrWhiteSpace(stateName)) return false;

            // Reset every trigger - including the sword one, which an AnyState transition consumes. Leaving it
            // set would fire that transition on the next frame and yank the character back to the chain's first
            // link, silently undoing the step just taken.
            ResetCombatTriggersExcept(0);

            _ = TryCrossFadeState(stateName);

            if (suppressDefensiveReactionsWhileAttacking)
                _defensiveReactionSuppressUntilTime = Mathf.Max(
                    _defensiveReactionSuppressUntilTime,
                    Time.time + Mathf.Max(0f, defensiveReactionSuppressAfterAttackTriggerSeconds));

            return true;
        }


        /// <summary>
        ///     Next chain index: continues the chain while the window is open, otherwise starts over.
        /// </summary>
        private int AdvanceSwordComboIndex()
        {
            var withinWindow = Time.time <= _swordComboExpiresAt;
            if (!withinWindow) return 0;

            var next = _swordComboIndex + 1;
            return next >= swordComboStateNames.Length ? 0 : next;
        }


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

            // The mouse owns facing while the unit is directly controlled, so a face lock must never turn it.
            if (DirectControlRegistry.IsDirectlyControlled(unit))
            {
                _dodgeFaceTarget = null;
                _dodgeFaceLockExpiresAt = 0f;
                return;
            }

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


        private void TriggerHit()
        {
            if (ShouldSuppressDefensiveReaction()) return;

            // Guard against multiple hits resolving in the same frame.
            if (Time.frameCount == _lastHitFrame) return;
            _lastHitFrame = Time.frameCount;

            if (_animator == null) return;

            TryApplyRandomVariant(baseHitClip, _hitVariants);

            var triggered = false;
            if (_hasHit)
            {
                ResetCombatTriggersExcept(_hitHash);
                _animator.SetTrigger(_hitHash);
                triggered = true;
            }

            TryPlayFallbackState(hitStateName, triggered);
        }


        private CachedWeightedAttackOption ResolveSelectedAttackOption()
        {
            if (TrySelectWeightedAttackOption(out var selectedAttack)) return selectedAttack;

            return new CachedWeightedAttackOption(
                CombatAttackStyle.Unknown,
                CombatReactionArea.Chest,
                1f,
                _attackHash,
                _hasAttack,
                attackStateName,
                null);
        }


        private bool TrySelectWeightedAttackOption(out CachedWeightedAttackOption selectedAttack)
        {
            // A HELD MELEE WEAPON OVERRIDES THE UNARMED POOL.
            //
            // Every option in the weighted table is a punch or a kick, so with a katana drawn the character threw
            // jabs and knees - the sword never entered any attack. The style is therefore chosen from the weapon
            // in hand rather than at random: a swing when a melee weapon is equipped, and the existing weighted
            // pool only when the hands are empty.
            if (IsMeleeWeaponEquipped() && TryFindAttackOption(CombatAttackStyle.SwordSlash, out selectedAttack))
                return true;

            return WeightedAttackSelectionHelper.TrySelectWeightedAttackOption(
                _cachedWeightedAttackOptions,
                Random.value,
                out selectedAttack);
        }


        /// <summary>Finds the cached attack option for a style, if one is configured.</summary>
        private bool TryFindAttackOption(CombatAttackStyle style, out CachedWeightedAttackOption selectedAttack)
        {
            for (var i = 0; i < _cachedWeightedAttackOptions.Count; i++)
            {
                if (_cachedWeightedAttackOptions[i].AttackStyle != style) continue;

                selectedAttack = _cachedWeightedAttackOptions[i];
                return true;
            }

            selectedAttack = default;
            return false;
        }


        /// <summary>True when the equipped weapon is an edged/melee weapon rather than a firearm or nothing.</summary>
        private bool IsMeleeWeaponEquipped()
        {
            // RESOLVED LAZILY, BECAUSE THE SERIALIZED REFERENCE IS NULL ON THE PLAYER PREFAB.
            //
            // A WeaponSystem component sits on the same GameObject, but PlayerAnimationController.weaponSystem was
            // never assigned in the inspector. The null check below then returned false for every attack, so the
            // melee branch never ran and a katana-armed character threw the unarmed punch pool instead of a swing.
            // The component is right there to find, so resolve it the same way 'unit' already is.
            if (weaponSystem == null) weaponSystem = GetComponent<WeaponSystem>();
            if (weaponSystem == null) weaponSystem = GetComponentInChildren<WeaponSystem>(true);
            if (weaponSystem == null) return false;

            var weapon = weaponSystem.EquippedWeapon;

            // An equipped weapon whose data has not resolved yet is treated as not melee, so a frame of
            // half-initialised state falls back to the unarmed pool rather than playing a sword swing with
            // nothing in hand.
            return weapon != null && weapon.weaponCategory == WeaponCategory.Melee;
        }


        private CombatReactionArea ResolveReactionAreaForHitTiming(CachedWeightedAttackOption selectedAttack,
            float projectedHitTimeSeconds)
        {
            return WeightedAttackSelectionHelper.ResolveReactionAreaForHitTiming(
                selectedAttack,
                projectedHitTimeSeconds,
                attackReactionTimelines);
        }


        private void CacheWeightedAttackOptions()
        {
            _cachedWeightedAttackOptions.Clear();
            _weightedAttackTriggerHashes.Clear();

            if (weightedAttackOptions == null || weightedAttackOptions.Length == 0) return;

            foreach (var option in weightedAttackOptions)
            {
                if (option == null) continue;

                var weight = Mathf.Max(0f, option.weight);
                if (weight <= 0f) continue;

                var triggerParameter = string.IsNullOrWhiteSpace(option.triggerParameter)
                    ? attackTriggerParameter
                    : option.triggerParameter;

                var triggerHash = Animator.StringToHash(triggerParameter);
                var hasTrigger = HasParam(triggerParameter, AnimatorControllerParameterType.Trigger);

                _cachedWeightedAttackOptions.Add(new CachedWeightedAttackOption(
                    option.attackStyle,
                    option.preferredReactionArea == CombatReactionArea.Default
                        ? CombatReactionArea.Chest
                        : option.preferredReactionArea,
                    weight,
                    triggerHash,
                    hasTrigger,
                    option.fallbackStateName,
                    option.clipNameKeywords));

                if (hasTrigger && triggerHash != _attackHash && !_weightedAttackTriggerHashes.Contains(triggerHash))
                    _weightedAttackTriggerHashes.Add(triggerHash);
            }
        }


        private bool TryApplyFilteredAttackVariant(string[] clipKeywords)
        {
            if (!enableFolderClipVariants
                || baseAttackClip == null
                || _attackVariants.Count == 0
                || clipKeywords == null
                || clipKeywords.Length == 0)
                return false;

            _attackVariantFilterBuffer.Clear();

            foreach (var candidate in _attackVariants)
            {
                if (candidate == null) continue;

                var candidateName = candidate.name.ToLowerInvariant();
                if (ContainsAny(candidateName, clipKeywords)) _attackVariantFilterBuffer.Add(candidate);
            }

            if (_attackVariantFilterBuffer.Count == 0) return false;

            var selectedVariant = _attackVariantFilterBuffer[Random.Range(0, _attackVariantFilterBuffer.Count)];
            TryApplySpecificVariant(baseAttackClip, selectedVariant);
            return true;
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

            foreach (var weightedHash in _weightedAttackTriggerHashes)
            {
                if (weightedHash == keepHash) continue;

                _animator.ResetTrigger(weightedHash);
            }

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

            foreach (var weightedAttackTriggerHash in _weightedAttackTriggerHashes)
                _animator.ResetTrigger(weightedAttackTriggerHash);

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
