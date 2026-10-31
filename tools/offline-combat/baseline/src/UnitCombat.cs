#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Combat;
using Zombera.Factions;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Coordinates targeting and attack execution for unit combat behavior.
    /// </summary>
    public sealed class UnitCombat : MonoBehaviour, IAttackable
    {
        [SerializeField] private WeaponSystem weaponSystem;
        [SerializeField] private TargetingSystem targetingSystem;
        [SerializeField] [Min(0f)] private float unarmedFallbackDamage = 10f;
        [SerializeField] [Min(0.1f)] private float unarmedFallbackRange = 1.65f;
        [SerializeField] private bool requireFacingForUnarmedFallback = true;
        [SerializeField] [Range(0f, 180f)] private float unarmedFallbackFacingAngleDegrees = 65f;
        [SerializeField] private UnitStats unitStats;
        [SerializeField] private UnitInventory unitInventory;
        [SerializeField] private bool enableFriendlyFireGuard = true;

        [Header("Line of Sight")]
        [Tooltip("Refuse an attack when a solid object stands between attacker and target. Stops attacks through " +
                 "walls, which no range or facing check can detect.")]
        [SerializeField]
        private bool requireLineOfSight = true;

        [Tooltip("Layers treated as sight blockers. Leave as Everything and units are excluded automatically, " +
                 "because a collider belonging to the target is not an obstruction.")]
        [SerializeField]
        private LayerMask sightBlockerMask = ~0;

        [Tooltip("Height above the attacker's feet that the sight check is cast from - chest height, so a low " +
                 "wall or a kerb does not count as cover.")]
        [SerializeField]
        [Min(0f)]
        private float sightCheckEyeHeight = 1.4f;

        [Header("Attack Timing")]
        [Tooltip("Minimum seconds between attacks. Prevents continuous attack spam.")]
        [SerializeField]
        [Min(0f)]
        private float attackCooldownSeconds = 0.5f;

        [Tooltip("Refuse a new attack while the previous swing is still playing. Without this the fixed " +
                 "cooldown is the only limit, and a clip longer than the cooldown lets a unit land several hits " +
                 "during one animation.")]
        [SerializeField]
        private bool gateAttacksOnAnimation = true;

        [Tooltip("A state counts as a swing when its name contains this text.")]
        [SerializeField]
        private string attackStateNameFilter = "Attack";

        private readonly List<IDamageable> _damageableTargetBuffer = new();
        private readonly HashSet<int> _attackStateHashes = new();
        private float _lastAttackTime = float.MinValue;
        private Animator _combatAnimator;
        private bool _attackStateHashesResolved;

        private Unit _selfUnit;

        public IDamageable MarkedTarget { get; private set; }

        /// <summary>Effective attack cooldown reduced by the owner's Melee attack-speed bonus.</summary>
        public float EffectiveAttackCooldown
        {
            get
            {
                var multiplier = unitStats != null ? unitStats.GetMeleeAttackSpeedMultiplier() : 1f;
                return Mathf.Max(0.1f, attackCooldownSeconds / Mathf.Max(0.01f, multiplier));
            }
        }

        // ReSharper disable once MemberCanBePrivate.Global
        public bool IsAttackOnCooldown => Time.time - _lastAttackTime < EffectiveAttackCooldown;

        private void Awake()
        {
            if (weaponSystem == null) weaponSystem = GetComponent<WeaponSystem>();

            if (targetingSystem == null) targetingSystem = GetComponent<TargetingSystem>();

            if (unitStats == null) unitStats = GetComponent<UnitStats>();

            if (unitInventory == null) unitInventory = GetComponent<UnitInventory>();

            _selfUnit = GetComponent<Unit>();
        }

        public bool Attack(IReadOnlyList<IDamageable> visibleTargets)
        {
            if (IsAttackOnCooldown) return false;

            // ONE SWING PER ANIMATION.
            //
            // The cooldown alone is a flat timer, and it does not know how long the swing it just started takes.
            // Measured: 13 of the 17 attack states are LONGER than the 0.5 s cooldown - Attack_Combo is 2.27 s, so
            // a unit could land 4.5 hits during a single animation. That is both the "way too much damage" and the
            // reason hits do not line up with the blade: the damage was never tied to the animation at all.
            //
            // Gating on the clip makes the swing itself the rate limit, so a heavy 1.67 s attack is genuinely
            // slower than a 0.37 s jab without anyone hand-tuning a number per attack.
            if (gateAttacksOnAnimation && IsAttackAnimationPlaying()) return false;

            var target = ChooseTarget(visibleTargets);

            if (target == null) return false;

            // Friendly-fire guard: skip targets on the same faction.
            if (enableFriendlyFireGuard && _selfUnit != null && target is Component targetComp)
            {
                var targetUnit = targetComp.GetComponent<Unit>();
                if (targetUnit != null && !FactionManager.AreUnitsHostile(_selfUnit, targetUnit))
                    return false;
            }

            // WALLS. Neither range nor facing can tell whether the target is behind something solid, so a unit
            // pressed against a wall could hit whatever stood on the far side of it.
            //
            // This returns true rather than false: the attack WAS accepted, it simply cannot land from here. That
            // matches how the unarmed fallback already reports an out-of-range swing ("attack input was accepted,
            // but no hit lands until target is in believable range"), and it starts the cooldown so a blocked
            // attacker does not retry every frame while pressed against the wall.
            if (requireLineOfSight && !HasLineOfSightTo(target)) return true;

            if (weaponSystem != null)
            {
                var hit = weaponSystem.TryAttackTarget(target);
                if (hit) _lastAttackTime = Time.time;
                return hit;
            }

            var fallbackDamage = Mathf.Max(0f, unarmedFallbackDamage);
            if (fallbackDamage <= 0f) return false;

            if (!CanApplyUnarmedFallbackHit(target))
                // Attack input was accepted, but no hit lands until target is in believable range/facing.
                return true;

            var scaledDamage = unitStats != null
                ? unitStats.ApplyStrengthDamageScaling(fallbackDamage)
                : fallbackDamage;

            var sourceObject = _selfUnit != null ? _selfUnit.gameObject : gameObject;
            DamageSystem.ApplyDamage(target, scaledDamage, DamageType.Melee, sourceObject);
            _lastAttackTime = Time.time;

            if (unitStats != null && unitInventory != null && unitStats.IsHeavyCarry(unitInventory.CarryRatio))
                unitStats.RecordWeightedCombatHit(false);

            return true;
        }

        public IDamageable ChooseTarget(IReadOnlyList<IDamageable> visibleTargets)
        {
            if (targetingSystem != null)
                return targetingSystem.ResolveHybridTarget(MarkedTarget, visibleTargets, transform.position);

            // Fallback: return the marked target if valid, otherwise the nearest candidate.
            if (MarkedTarget is { IsDead: false }) return MarkedTarget;

            if (visibleTargets == null || visibleTargets.Count == 0) return null;

            IDamageable nearest = null;
            var nearestDistSqr = float.MaxValue;

            foreach (var candidate in visibleTargets)
            {
                if (candidate == null || candidate.IsDead || candidate is not Component c) continue;
                var dSqr = (c.transform.position - transform.position).sqrMagnitude;
                if (dSqr >= nearestDistSqr) continue;

                nearestDistSqr = dSqr;
                nearest = candidate;
            }

            return nearest;
        }

        public void Reload()
        {
            weaponSystem?.Reload();
        }

        public bool IsOnCooldown()
        {
            return IsAttackOnCooldown;
        }

        public void SetAttackCooldownSeconds(float cooldownSeconds)
        {
            attackCooldownSeconds = Mathf.Max(0f, cooldownSeconds);
        }

        // ReSharper disable once MemberCanBePrivate.Global
        public void SetMarkedTarget(IDamageable target)
        {
            MarkedTarget = target;
        }

        public void SetMarkedTarget(UnitHealth target)
        {
            SetMarkedTarget((IDamageable)target);
        }

        public void ClearMarkedTarget()
        {
            MarkedTarget = null;
        }

        public bool ExecuteAttack(IReadOnlyList<UnitHealth> visibleTargets)
        {
            var damageables = BuildDamageableBuffer(visibleTargets);
            return Attack(damageables);
        }

        public UnitHealth SelectTarget(IReadOnlyList<UnitHealth> visibleTargets)
        {
            var damageables = BuildDamageableBuffer(visibleTargets);
            return ChooseTarget(damageables) as UnitHealth;
        }

        private IReadOnlyList<IDamageable> BuildDamageableBuffer(IReadOnlyList<UnitHealth> visibleTargets)
        {
            _damageableTargetBuffer.Clear();

            if (visibleTargets == null) return _damageableTargetBuffer;

            foreach (var health in visibleTargets)
                if (health != null)
                    _damageableTargetBuffer.Add(health);

            return _damageableTargetBuffer;
        }

        /// <summary>
        ///     True when nothing solid stands between this unit and the target.
        /// </summary>
        /// <remarks>
        ///     THE TARGET'S OWN COLLIDER IS NOT AN OBSTRUCTION. The cast runs from the attacker's chest to the
        ///     target's chest, and it would otherwise always hit whatever body collider sits at the far end. So a
        ///     hit whose collider belongs to the target, or to anything under the target, counts as clear.
        ///
        ///     Triggers are ignored: a damage volume or a proximity trigger between the two is not a wall.
        /// </remarks>
        private bool HasLineOfSightTo(IDamageable target)
        {
            if (target is not Component targetComponent) return true;

            return HasLineOfSightToTransform(targetComponent.transform);
        }


        /// <summary>
        ///     True when nothing solid stands between this unit's chest and <paramref name="targetTransform" />.
        /// </summary>
        /// <remarks>
        ///     PUBLIC because engagement needs the same answer the swing does. A member that picks a target it cannot
        ///     see walks to the wall between them and swings at it; refusing the swing afterwards is correct but far
        ///     too late, because the walk has already happened. Target SELECTION has to ask this question too, and it
        ///     must ask it the same way, or the two disagree and the member oscillates.
        ///
        ///     A null transform returns true: an unanswerable question must not block an attack.
        /// </remarks>
        public bool HasLineOfSightToTransform(Transform targetTransform)
        {
            if (targetTransform == null) return true;

            var origin = transform.position + Vector3.up * Mathf.Max(0f, sightCheckEyeHeight);
            var destination = targetTransform.position + Vector3.up * Mathf.Max(0f, sightCheckEyeHeight);

            if (!Physics.Linecast(origin, destination, out var hit, sightBlockerMask,
                    QueryTriggerInteraction.Ignore))
                return true;

            if (hit.collider == null) return true;

            var hitTransform = hit.collider.transform;
            return hitTransform == targetTransform || hitTransform.IsChildOf(targetTransform);
        }


        /// <summary>Layers this unit treats as sight blockers, so engagement can reuse the same probe.</summary>
        public LayerMask SightBlockerMask => sightBlockerMask;

        /// <summary>Chest height the sight probe is cast from and to.</summary>
        public float SightCheckEyeHeight => Mathf.Max(0f, sightCheckEyeHeight);


        /// <summary>
        ///     True while an attack state is still running on layer 0, meaning the previous swing has not finished.
        /// </summary>
        /// <remarks>
        ///     READ FROM THE ANIMATOR, NOT FROM A TIMER. A timer would need the clip length, which varies per attack
        ///     and per unit; the animator already knows because it is playing it. Normalised time below 1.0 means
        ///     the state is still running.
        ///
        ///     THE SWING STATES ARE RESOLVED ONCE AND CACHED. An earlier version looked the name up on every call
        ///     through the editor-only AnimatorController type, and then fell back to "any state is an attack" when
        ///     that cast failed - which it does in a build, where runtimeAnimatorController is not an
        ///     AnimatorController. That fallback would have blocked every attack while the unit stood idle, so the
        ///     names are collected up front instead and the check is a hash lookup.
        /// </remarks>
        private bool IsAttackAnimationPlaying()
        {
            if (_combatAnimator == null)
            {
                _combatAnimator = GetComponentInChildren<Animator>();
                _attackStateHashesResolved = false;
            }

            if (_combatAnimator == null || !_combatAnimator.isActiveAndEnabled) return false;

            if (!_attackStateHashesResolved) ResolveAttackStateHashes();
            if (_attackStateHashes.Count == 0) return false;

            var state = _combatAnimator.GetCurrentAnimatorStateInfo(0);
            if (state.normalizedTime >= 1f) return false;

            return _attackStateHashes.Contains(state.shortNameHash);
        }

        /// <summary>
        ///     Collects the short-name hashes of every state whose name matches the filter.
        /// </summary>
        /// <remarks>
        ///     The runtime controller is exposed as RuntimeAnimatorController; only the editor build of Unity
        ///     hands back something castable to AnimatorController. Both are tried, and when neither resolves the
        ///     set stays empty, which disables the gate rather than blocking every attack - a gate that fails
        ///     closed would look exactly like "attacks stopped working".
        /// </remarks>
        private void ResolveAttackStateHashes()
        {
            _attackStateHashesResolved = true;
            _attackStateHashes.Clear();

            if (string.IsNullOrEmpty(attackStateNameFilter)) return;
            if (_combatAnimator.runtimeAnimatorController == null) return;

#if UNITY_EDITOR
            if (_combatAnimator.runtimeAnimatorController is UnityEditor.Animations.AnimatorController editorController)
            {
                for (var l = 0; l < editorController.layers.Length; l++)
                    CollectAttackHashes(editorController.layers[l].stateMachine);
            }
#endif
        }

#if UNITY_EDITOR
        private void CollectAttackHashes(UnityEditor.Animations.AnimatorStateMachine sm)
        {
            foreach (var cs in sm.states)
            {
                if (cs.state == null) continue;
                if (cs.state.name.IndexOf(attackStateNameFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _attackStateHashes.Add(cs.state.nameHash);
            }

            foreach (var sub in sm.stateMachines) CollectAttackHashes(sub.stateMachine);
        }
#endif

        private bool CanApplyUnarmedFallbackHit(IDamageable target)
        {
            if (target is not Component targetComponent) return true;

            var toTarget = targetComponent.transform.position - transform.position;
            toTarget.y = 0f;

            var effectiveRange = Mathf.Max(0.1f, unarmedFallbackRange);
            if (toTarget.sqrMagnitude > effectiveRange * effectiveRange) return false;

            if (!requireFacingForUnarmedFallback) return true;

            if (toTarget.sqrMagnitude <= 0.0001f) return true;

            var forward = transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude <= 0.0001f)
                forward = Vector3.forward;
            else
                forward.Normalize();

            var requiredDot = Mathf.Cos(Mathf.Clamp(unarmedFallbackFacingAngleDegrees, 0f, 180f) * Mathf.Deg2Rad);
            return Vector3.Dot(forward, toTarget.normalized) >= requiredDot;
        }

        /// <summary>
        ///     Fires the named animator trigger on this unit's Animator component.
        ///     Call from attack execution paths to synchronise combat events with animation.
        /// </summary>
        public void NotifyAnimationSyncPoint(string triggerName)
        {
            var animator = GetComponentInChildren<Animator>();

            if (animator != null && !string.IsNullOrEmpty(triggerName)) animator.SetTrigger(triggerName);
        }
    }
}
