// Scope: mounted direct control — the firing arc, the bow draw gate and the fire/bow suspension paths.
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Riding;
using Zombera.Combat;
using Zombera.Riding;
using Zombera.World.Input;

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        private MountedBowDraw _mountedBowDraw;
        private Unit _mountedBowTarget;
        private bool _mountedBowRapidFire;
        private float _mountedNextShotAt;

        /// <summary>Probe seam: true while the mounted draw clock is open.</summary>
        public bool IsMountedBowCharging => _mountedBowDraw.IsCharging;

        /// <summary>
        ///     True on foot. Mounted, the aim must be inside the horse's firing arc; outside it the shot is
        ///     never attempted, so there is no dry-fire click either.
        /// </summary>
        private bool CanMountedFireAt(Unit unit, Vector3 aimPoint)
        {
            if (unit == null || !MountOccupancy.TryGetMotion(unit, out var motion)) return true;

            var position = unit.transform.position;
            var aimYaw = Mathf.Atan2(aimPoint.x - position.x, aimPoint.z - position.z) * Mathf.Rad2Deg;
            return MountedAccuracy.IsWithinFiringArc(motion.YawDegrees, aimYaw, MountedAccuracy.FiringHalfArcDegrees);
        }

        /// <summary>
        ///     Opens the bow draw gate for a mounted rider inside the arc. On foot this is always false, so the
        ///     existing movement and facing gates run unchanged.
        /// </summary>
        private bool MountedBowAllowsAim(UnitController controller, Unit target)
        {
            if (target == null || !IsValidChosenEncounterTarget(target)) return false;
            if (controller == null) return false;

            var unit = controller.GetComponent<Unit>();
            if (unit == null || !MountOccupancy.TryGetMotion(unit, out _)) return false;

            return CanMountedFireAt(unit, target.transform.position);
        }

        /// <summary>
        ///     Riding suspends direct control so the horse owns movement, but the rider must still shoot. Runs
        ///     after <see cref="TickSuspendedDirectControl" /> and only for a seated rider, so the car path is
        ///     untouched. Reload already runs through the shared combat input; no weapon-swap action exists.
        /// </summary>
        private void TickMountedSuspendedFire(Unit unit, bool pointerOverUi)
        {
            if (unit == null || !MountOccupancy.IsRiding(unit)) return;

            // A draw started before mounting would otherwise run the on-foot bow tick, which stops the
            // disabled controller; the mounted branch owns the draw from here.
            if (IsBowShotCharging) ClearBowRangedCombatState(false);
            _directDefense?.SetBlockHeld(false);
            if (!HasDirectFirearm())
            {
                TickMountedBow(unit, pointerOverUi);
                return;
            }

            _directWeapon.SetAiming(ReadDirectBlockHeld());
            if (_directDefense != null && !_directDefense.CanAttack) return;
            if (_directWeapon.IsReloading) return;
            if (IsFriendlyUnitUnderDirectCursor(unit)) return;

            var held = !pointerOverUi && ReadDirectFireHeld();
            if (TryResolveDirectFirearmAimPoint(out var aim) && CanMountedFireAt(unit, aim))
                _directWeapon.TryFireAt(aim, held);
        }

        /// <summary>
        ///     The mounted archer's own draw-and-release. It never calls Stop or MoveTo: the rider's controller is
        ///     disabled while riding, and the horse owns the movement. The draw duration stays on Shooting.
        /// </summary>
        private void TickMountedBow(Unit unit, bool pointerOverUi)
        {
            var weapons = _directWeapon != null ? _directWeapon : unit.GetComponent<WeaponSystem>();
            if (weapons == null || !weapons.IsBowEquipped)
            {
                if (IsBowShotCharging || _activeBowRangedTarget != null) ClearBowRangedCombatState(false);
                CancelMountedBow();
                return;
            }

            // The on-foot bow state would Stop the disabled controller, so keep it clear while mounted.
            if (!_mountedBowDraw.IsCharging && (IsBowShotCharging || _activeBowRangedTarget != null))
                ClearBowRangedCombatState(false);

            if (_mountedBowDraw.IsCharging)
            {
                TickMountedBowRelease(weapons);
                return;
            }

            TryStartMountedBow(unit, pointerOverUi);
        }

        private void TryStartMountedBow(Unit unit, bool pointerOverUi)
        {
            if (pointerOverUi || Time.time < _mountedNextShotAt) return;
            if (!TryConsumeMountedBowAttack()) return;
            if (IsFriendlyUnitUnderDirectCursor(unit)) return;
            if (!TryGetMountedBowTarget(out var target)) return;
            if (!CanMountedFireAt(unit, target.transform.position)) return;

            StartMountedBow(unit, target);
        }

        private bool TryConsumeMountedBowAttack()
        {
            if (DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.ConsumeAttackRequested())
                return true;

            return TryConsumeDirectClick();
        }

        private bool TryGetMountedBowTarget(out Unit target)
        {
            target = null;
            if (!TryGetUnitHealthUnderCursor(out var health) || health == null) return false;

            var candidate = health.GetComponentInParent<Unit>();
            if (!IsValidChosenEncounterTarget(candidate)) return false;

            target = candidate;
            return true;
        }

        private void StartMountedBow(Unit unit, Unit target)
        {
            if (target == null || !target.IsAlive) return;

            var duration = ResolveMountedBowChargeSeconds(unit);
            if (!_mountedBowDraw.Begin(Time.time, duration)) return;

            _mountedBowTarget = target;
            _mountedBowRapidFire = ResolveBowRapidFireMode();
            playerAnimationController?.SetBowAimTarget(target);
            playerAnimationController?.TriggerBowDraw(_mountedBowRapidFire);
        }

        private void TickMountedBowRelease(WeaponSystem weapons)
        {
            var target = _mountedBowTarget;
            if (target == null || !target.IsAlive || !IsValidChosenEncounterTarget(target))
            {
                CancelMountedBow();
                return;
            }

            playerAnimationController?.SetBowAimTarget(target);
            if (!_mountedBowDraw.TryConsume(Time.time)) return;

            playerAnimationController?.TriggerBowRelease(_mountedBowRapidFire);
            var attacked = target.Health != null && weapons.TryAttackTarget(target.Health);
            _mountedNextShotAt = Time.time + (attacked ? ResolveBowShotCadenceSeconds() : 0.15f);
            _mountedBowTarget = null;
            _mountedBowRapidFire = false;
        }

        private void CancelMountedBow()
        {
            if (!_mountedBowDraw.IsCharging && _mountedBowTarget == null) return;

            _mountedBowDraw.Cancel();
            _mountedBowTarget = null;
            _mountedBowRapidFire = false;
            playerAnimationController?.ClearBowAimTarget();
        }

        /// <summary>Same Shooting curve as the on-foot draw, read from the rider rather than the player unit.</summary>
        private float ResolveMountedBowChargeSeconds(Unit unit)
        {
            var fallback = Mathf.Max(0.1f, bowDrawDurationSeconds);
            var stats = unit != null ? unit.Stats : null;
            if (stats == null) return fallback;

            var shooting = Mathf.Clamp(
                stats.GetSkillValue(UnitSkillType.Shooting),
                UnitStats.MinSkillLevel,
                UnitStats.MaxSkillLevel);
            var levelT = (shooting - UnitStats.MinSkillLevel)
                         / (float)(UnitStats.MaxSkillLevel - UnitStats.MinSkillLevel);

            var levelOne = Mathf.Max(0.1f, bowChargeDurationAtLevel1Seconds);
            var levelHundred = Mathf.Max(0.1f, bowChargeDurationAtLevel100Seconds);
            return Mathf.Lerp(levelOne, levelHundred, Mathf.Clamp01(levelT));
        }

        /// <summary>R7 reads the block button through the same input as the on-foot block/dodge path.</summary>
        internal static bool ReadMountedBlockHeld()
        {
            return ReadDirectBlockHeld();
        }
    }
}
