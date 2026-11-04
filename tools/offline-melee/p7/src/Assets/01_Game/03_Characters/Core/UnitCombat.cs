#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Firearms;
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

        [Tooltip("AI semi-auto firearms add this multiplier to the cyclic interval, so a rifle is not fired at its " +
                 "full cyclic rate by a squad member.")]
        [SerializeField]
        [Min(0.01f)]
        private float semiCadenceAIMultiplier = 1.5f;

        [Tooltip("Refuse a new attack while the previous swing is still playing. Without this the fixed " +
                 "cooldown is the only limit, and a clip longer than the cooldown lets a unit land several hits " +
                 "during one animation.")]
        [SerializeField]
        private bool gateAttacksOnAnimation = true;

        private readonly List<IDamageable> _damageableTargetBuffer = new();
        private float _lastAttackTime = float.MinValue;

        // Frame of the last weapon lookup, so a unit that genuinely has no WeaponSystem pays at most one
        // GetComponent per frame instead of one per attack read (see ResolveWeaponSystem).
        private int _weaponLookupFrame = -1;

        private Unit _selfUnit;
        private bool _knockedOut;

        public IDamageable MarkedTarget { get; private set; }

        /// <summary>
        ///     True while the KO owner holds this unit suspended. The hit-resolution path reads it so a
        ///     swing queued before the KO cannot land after the attacker went out.
        /// </summary>
        public bool IsKnockedOut => _knockedOut;

        /// <summary>Effective attack cooldown: firearm cyclic rate, else the Melee attack-speed bonus.</summary>
        public float EffectiveAttackCooldown
        {
            get
            {
                if (TryResolveFirearmCooldown(out var firearmCooldown)) return firearmCooldown;

                var multiplier = unitStats != null ? unitStats.GetMeleeAttackSpeedMultiplier() : 1f;
                return Mathf.Max(0.1f, attackCooldownSeconds / Mathf.Max(0.01f, multiplier));
            }
        }

        private bool TryResolveFirearmCooldown(out float cooldown)
        {
            cooldown = 0f;
            var weapon = ResolveWeaponSystem();
            if (weapon == null || !weapon.HasFirearmEquipped) return false;

            var data = weapon.EquippedWeapon;
            if (data == null || data.roundsPerMinute <= 0.01f) return false;

            var interval = 60f / data.roundsPerMinute;
            if (data.TriggerMode == FireMode.Semi) interval *= Mathf.Max(0.01f, semiCadenceAIMultiplier);
            cooldown = Mathf.Max(0.1f, interval);
            return true;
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
            if (_knockedOut) return false;

            if (IsAttackOnCooldown) return false;

            var manager = CombatEncounterManager.Instance;
            if (manager == null) return false;

            // The manager's swing clock is the gate: a unit can never start a second attack while its first
            // swing is still running, regardless of frame rate, time scale or Animator state.
            if (gateAttacksOnAnimation && manager.IsUnitSwinging(_selfUnit)) return false;

            var target = ChooseTarget(visibleTargets);
            if (target == null) return false;

            var targetUnit = target is Component targetComponent
                ? targetComponent.GetComponent<Unit>()
                : null;

            // Friendly-fire guard: skip targets on the same faction. A non-Unit target (door, barricade,
            // destructible) has no faction and stays attackable.
            if (enableFriendlyFireGuard && _selfUnit != null && targetUnit != null
                && !CombatPermission.CanAttack(_selfUnit, targetUnit))
                return false;

            if (requireLineOfSight && !HasLineOfSightTo(target)) return true;

            // Ranged/bow stays on the legacy route: its projectile owns hit timing and is out of this brief.
            var weapon = ResolveWeaponSystem();
            if (weapon != null && weapon.IsRangedWeaponEquipped)
            {
                var hit = weapon.TryAttackTarget(target);
                if (hit) _lastAttackTime = Time.time;
                return hit;
            }

            // An equipped melee weapon keeps its shipped damage formula (WeaponSystem.TryAttackTarget), but the
            // manager now owns when that hit lands. This covers both Unit and non-Unit targets.
            if (IsArmedMelee())
            {
                var armed = manager.TryRequestDirectSwing(_selfUnit, target,
                    () => weaponSystem.TryAttackTarget(target));
                if (armed) _lastAttackTime = Time.time;
                return armed;
            }

            // Unarmed vs a Unit may use the manager's resolve; it rolls the encounter damage and publishes the
            // resolved event at the announced contact time.
            if (targetUnit != null)
            {
                var unarmed = manager.TryRequestSwing(_selfUnit, targetUnit);
                if (unarmed) _lastAttackTime = Time.time;
                return unarmed;
            }

            // Non-Unit unarmed target: the swing is still clocked by the manager, but the shipped fallback
            // (range + facing + strength scaling) applies the damage at contact time. The serialized
            // unarmedFallbackRange / requireFacingForUnarmedFallback fields stay live on this path.
            if (Mathf.Max(0f, unarmedFallbackDamage) <= 0f) return false;

            var fallback = manager.TryRequestDirectSwing(_selfUnit, target, () => ApplyUnarmedFallback(target));
            if (fallback) _lastAttackTime = Time.time;
            return fallback;
        }

        private bool IsArmedMelee()
        {
            var weapon = ResolveWeaponSystem();
            return weapon != null && weapon.EquippedWeapon != null
                   && weapon.EquippedWeapon.weaponCategory == WeaponCategory.Melee;
        }

        /// <summary>
        ///     The shipped unarmed fallback, moved to the swing's contact time unchanged: range and optional
        ///     facing gate, Strength scaling, Melee damage type, and the heavy-carry bookkeeping.
        /// </summary>
        private bool ApplyUnarmedFallback(IDamageable target)
        {
            if (!CanApplyUnarmedFallbackHit(target)) return false;

            var fallbackDamage = Mathf.Max(0f, unarmedFallbackDamage);
            if (fallbackDamage <= 0f) return false;

            var scaledDamage = unitStats != null
                ? unitStats.ApplyStrengthDamageScaling(fallbackDamage)
                : fallbackDamage;

            var sourceObject = _selfUnit != null ? _selfUnit.gameObject : gameObject;
            DamageSystem.ApplyDamage(target, scaledDamage, DamageType.Melee, sourceObject);

            // P2: the legacy 2.5 weighted Strength award is replaced by the P0 weight row inside
            // UnitStats.RecordConfirmedHit. This path is non-Unit only (no Unit target = no confirmed
            // hit), so awarding here would stack a second Strength source on melee.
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
            if (_knockedOut) return;

            ResolveWeaponSystem()?.Reload();
        }

        /// <summary>
        ///     KO suspension pushed by the state owner (<see cref="Zombera.Combat.UnitKnockout"/>): while out the
        ///     unit refuses every attack route, including the ranged branch that does not pass through the
        ///     encounter manager. Cleared only when the KO and any tie have both ended, so a unit that is
        ///     still out or tied stays suspended; a corpse keeps the state pushed until it is cleared.
        /// </summary>
        public void SetKnockedOut(bool knockedOut)
        {
            if (_knockedOut == knockedOut) return;

            _knockedOut = knockedOut;
            if (knockedOut) MarkedTarget = null;
        }

        /// <summary>
        ///     The weapon this unit is holding, resolved on demand.
        /// </summary>
        /// <remarks>
        ///     THE SERIALIZED FIELD ALONE IS NOT ENOUGH. Survivor.prefab carries no WeaponSystem, and the inventory
        ///     panel adds one to an already-active unit (InventoryPanelController.Equipment.cs,
        ///     EnsureWeaponSystemProvisioning) long after Awake ran. A recruited survivor given a gun that way kept
        ///     a null cached reference, skipped the ranged branch and fought with fists while holding the gun.
        ///
        ///     A unit that genuinely has none is looked up at most once per frame. These reads sit on the attack
        ///     and cooldown paths, not in Update - the squad scan calls them about twice a second - so the guard
        ///     only keeps a long fight from paying a GetComponent on every swing.
        /// </remarks>
        private WeaponSystem ResolveWeaponSystem()
        {
            if (weaponSystem != null) return weaponSystem;
            if (_weaponLookupFrame == Time.frameCount) return null;

            _weaponLookupFrame = Time.frameCount;
            weaponSystem = GetComponent<WeaponSystem>();
            return weaponSystem;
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
            if (_knockedOut) return;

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
        ///     The shipped unarmed fallback's range and facing gate. Kept private and used only by the deferred
        ///     non-Unit path, so unarmedFallbackRange and requireFacingForUnarmedFallback stay live.
        /// </summary>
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