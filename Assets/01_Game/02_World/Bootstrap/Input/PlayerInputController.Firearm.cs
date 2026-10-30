#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     RTS click-to-fire state for a firearm in hand. Owns the standoff, LOS gate, reload and
    ///     trigger cadence call for the player; the bow keeps its own state machine in
    ///     <c>PlayerInputController.Bow.cs</c> and both share the pure standoff rule below.
    /// </summary>
    public sealed partial class PlayerInputController
    {
        [Header("Firearm Ranged Combat")]
        [Tooltip("Standoff distance as a fraction of the weapon's effective range.")]
        [SerializeField]
        [Range(0.1f, 1f)]
        private float firearmStandoffRangeFraction = 0.8f;

        [Tooltip("Seconds between standoff re-position decisions.")]
        [SerializeField]
        [Min(0.05f)]
        private float firearmRepositionIntervalSeconds = 0.5f;

        [Tooltip("Metres moved per standoff re-position.")]
        [SerializeField]
        [Min(0.1f)]
        private float firearmRepositionStepMeters = 2f;

        [Tooltip("Height above the unit origin the LOS probe is cast from - roughly the muzzle.")]
        [SerializeField]
        [Min(0f)]
        private float firearmMuzzleHeightMeters = 1.35f;

        [Tooltip("Height above the target origin the LOS probe aims at - roughly the chest.")]
        [SerializeField]
        [Min(0f)]
        private float firearmTargetAimHeightMeters = 1.2f;

        [Tooltip("Layers that block the shot. Units are skipped by hierarchy, the same rule Projectile uses.")]
        [SerializeField]
        private LayerMask firearmSightBlockMask = ~0;

        private Unit _activeFirearmRangedTarget;
        private float _nextFirearmRepositionAt;

        /// <summary>True while this controller is holding a firearm ranged state on a live target.</summary>
        public bool IsFirearmRangedCombatActive =>
            _activeFirearmRangedTarget != null && ResolveWeaponSystem() is { HasFirearmEquipped: true };

        // ── Start / tick / stop ─────────────────────────────────────────────────────────────

        private void StartFirearmRangedCombat(Unit target)
        {
            if (!IsValidEncounterTarget(target)) return;

            var weapon = ResolveWeaponSystem();
            if (weapon == null || !weapon.HasFirearmEquipped) return;

            if (ResolveEncounterManager() != null && playerUnit != null && encounterManager.IsUnitInEncounter(playerUnit))
                encounterManager.TryDisengageUnit(playerUnit, "player-firearm-ranged");

            _movementLockExpiresAt = 0f;
            _pendingEncounterTarget = null;
            _activeFirearmRangedTarget = target;
            _nextFirearmRepositionAt = 0f;

            if (unitCombat != null && target.Health != null) unitCombat.SetMarkedTarget(target.Health);

            weapon.SetAiming(true);
            unitController?.Stop();
            playerAnimationController?.ClearBowAimTarget();
            QueueCombatFacingAssist(target, true);
        }


        private void TickFirearmRangedCombatState()
        {
            if (!TryValidateFirearmRangedState(out var weapon)) return;
            if (IsMoveOrderFacingSuppressed()) return;

            var target = _activeFirearmRangedTarget;
            if (unitCombat != null && target.Health != null) unitCombat.SetMarkedTarget(target.Health);

            if (IsPostureTransitionMovementLocked()) return;

            var distanceToTarget = Vector3.Distance(transform.position, target.transform.position);
            MaintainFirearmStandoffDistance(target, distanceToTarget, weapon);
            if (!HasFirearmLineOfSight(target)) return;

            var range = ResolveFirearmRange(weapon);
            if (distanceToTarget > range) return;

            // Reload explicitly when the magazine runs dry: the timed reload owns the reload seconds.
            if (weapon.LoadedRounds <= 0)
            {
                weapon.TryReload();
                return;
            }

            if (weapon.IsReloading) return;

            if (unitController != null && (unitController.HasMoveTarget || unitController.IsMoving))
                unitController.Stop();

            // WeaponSystem owns cadence (FireCadence) and the shot plan; one press per tick is enough.
            weapon.TryAttackTarget(target.Health);
        }


        private bool TryValidateFirearmRangedState(out WeaponSystem weapon)
        {
            weapon = ResolveWeaponSystem();

            if (weapon != null && weapon.HasFirearmEquipped && IsValidEncounterTarget(_activeFirearmRangedTarget))
                return true;

            ClearFirearmRangedCombatState();
            return false;
        }


        private void ClearFirearmRangedCombatState()
        {
            if (_activeFirearmRangedTarget == null) return;

            _activeFirearmRangedTarget = null;
            _nextFirearmRepositionAt = 0f;
            ResolveWeaponSystem()?.SetAiming(false);
        }


        // ── Standoff (shared pure rule with the bow) ────────────────────────────────────────

        private void MaintainFirearmStandoffDistance(Unit target, float distanceToTarget, WeaponSystem weapon)
        {
            if (target == null || unitController == null) return;
            if (Time.time < _nextFirearmRepositionAt) return;

            _nextFirearmRepositionAt = Time.time + Mathf.Max(0.05f, firearmRepositionIntervalSeconds);

            var effectiveRange = ResolveFirearmRange(weapon);
            var standoff = Mathf.Max(0.5f, effectiveRange * Mathf.Clamp01(firearmStandoffRangeFraction));

            if (TryResolveStandoffApproach(transform.position, target.transform.position, distanceToTarget,
                    effectiveRange, firearmRepositionStepMeters, out var approachPosition))
            {
                TryBeginPostStandMoveRamp();
                unitController.MoveTo(approachPosition);
                return;
            }

            if (TryResolvePreferredStandoffMove(transform.position, target.transform.position, distanceToTarget,
                    effectiveRange, standoff, standoff, firearmRepositionStepMeters, out var standoffPosition))
            {
                TryBeginPostStandMoveRamp();
                unitController.MoveTo(standoffPosition);
                return;
            }

            if (unitController.HasMoveTarget) unitController.Stop();
        }


        /// <summary>
        ///     Pure standoff rule: move closer when beyond the weapon's effective range. Shared by the
        ///     bow and the firearm so the two ranged states cannot drift apart.
        /// </summary>
        internal static bool TryResolveStandoffApproach(
            Vector3 selfPosition,
            Vector3 targetPosition,
            float distanceToTarget,
            float effectiveRange,
            float stepDistance,
            out Vector3 movePosition)
        {
            movePosition = selfPosition;

            var toTarget = targetPosition - selfPosition;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude <= 0.0001f) return false;

            var range = Mathf.Max(0.1f, effectiveRange);
            if (distanceToTarget <= range) return false;

            var directionToTarget = toTarget.normalized;
            var step = Mathf.Max(0.1f, stepDistance);
            var desiredDistance = Mathf.Max(0.5f, range - 0.5f);
            movePosition = targetPosition - directionToTarget * Mathf.Max(desiredDistance, step);
            return true;
        }


        /// <summary>
        ///     Pure standoff rule: hold the preferred distance band, retreating when too close and
        ///     approaching when too far. Returns false when already inside the band.
        /// </summary>
        internal static bool TryResolvePreferredStandoffMove(
            Vector3 selfPosition,
            Vector3 targetPosition,
            float distanceToTarget,
            float effectiveRange,
            float preferredMinDistance,
            float preferredMaxDistance,
            float stepDistance,
            out Vector3 movePosition)
        {
            movePosition = selfPosition;

            var toTarget = targetPosition - selfPosition;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude <= 0.0001f) return false;

            var range = Mathf.Max(0.1f, effectiveRange);
            var preferredMin = Mathf.Clamp(preferredMinDistance, 0f, Mathf.Max(0.1f, range - 0.2f));
            var preferredMax = Mathf.Clamp(
                preferredMaxDistance,
                Mathf.Max(preferredMin + 0.1f, 0.2f),
                Mathf.Max(preferredMin + 0.1f, range));

            var directionToTarget = toTarget.normalized;
            var step = Mathf.Max(0.1f, stepDistance);

            if (distanceToTarget < preferredMin)
            {
                movePosition = selfPosition - directionToTarget * step;
                return true;
            }

            if (distanceToTarget <= preferredMax) return false;

            movePosition = targetPosition - directionToTarget * Mathf.Max(preferredMax, step);
            return true;
        }


        // ── Targeting / reload helpers ─────────────────────────────────────────────────────

        private float ResolveFirearmRange(WeaponSystem weapon)
        {
            var data = weapon != null ? weapon.EquippedWeapon : null;
            return data != null ? Mathf.Max(1f, data.effectiveRange) : 1f;
        }


        private bool HasFirearmLineOfSight(Unit target)
        {
            if (target == null) return false;

            var origin = transform.position + Vector3.up * Mathf.Max(0f, firearmMuzzleHeightMeters);
            var aim = target.transform.position + Vector3.up * Mathf.Max(0f, firearmTargetAimHeightMeters);

            if (!Physics.Linecast(origin, aim, out var hit, firearmSightBlockMask, QueryTriggerInteraction.Ignore))
                return true;

            if (hit.collider == null) return true;

            // The shooter's own colliders and the target's colliders are not occlusion.
            var hitTransform = hit.collider.transform;
            return hitTransform.IsChildOf(transform) || hitTransform.IsChildOf(target.transform);
        }


        /// <summary>
        ///     Reloads every selected firearm through the timed path. Returns true when at least one
        ///     firearm was selected, so the instant reload paths are never reached with a gun in hand.
        /// </summary>
        private bool TryReloadSelectedFirearms()
        {
            var reloadedAny = false;
            var members = squadManager != null ? squadManager.SelectedMembers : null;

            if (members != null)
            {
                for (var i = 0; i < members.Count; i++)
                {
                    var unit = members[i] != null ? members[i].Unit : null;
                    var weapon = unit != null ? unit.GetComponent<WeaponSystem>() : null;
                    if (weapon == null || !weapon.HasFirearmEquipped) continue;

                    weapon.TryReload();
                    reloadedAny = true;
                }
            }

            if (reloadedAny) return true;

            var resolved = ResolveWeaponSystem();
            if (resolved == null || !resolved.HasFirearmEquipped) return false;

            resolved.TryReload();
            return true;
        }
    }
}
