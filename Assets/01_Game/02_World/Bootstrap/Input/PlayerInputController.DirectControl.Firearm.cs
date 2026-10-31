// Scope: direct (WASD) firearm — LMB trigger, RMB aim, cursor aim point and aim move-speed for a unit with a gun.

#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.World.Input;

#endregion

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        private WeaponSystem _directWeapon;
        private readonly DirectFirearmTrigger _directFirearmTrigger = new();

        private bool HasDirectFirearm()
        {
            return _directWeapon != null && _directWeapon.HasFirearmEquipped;
        }

        private bool IsDirectFirearmFacingCursor()
        {
            return HasDirectFirearm() && (_directWeapon.IsAiming || _directFirearmTrigger.Firing);
        }

        private void BindDirectWeapon(Unit unit)
        {
            _directWeapon = unit != null ? unit.GetComponent<WeaponSystem>() : null;
            _directFirearmTrigger.Reset();
        }

        private void ReleaseDirectWeapon()
        {
            if (_directWeapon != null) _directWeapon.SetAiming(false);

            _directWeapon = null;
            _directFirearmTrigger.Reset();
        }

        /// <summary>Drops the aim/trigger for a suspension but keeps the weapon bound for the resume.</summary>
        private void PauseDirectFirearm()
        {
            if (_directWeapon != null) _directWeapon.SetAiming(false);

            _directFirearmTrigger.Reset();
        }

        private void TickDirectAiming(bool rmbHeld)
        {
            if (!HasDirectFirearm()) return;

            _directWeapon.SetAiming(rmbHeld);
        }

        private bool ReadDirectFireHeld()
        {
            if (TryReadPrimaryMouseState(out _, out _, out var held) && held) return true;

            return DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.FireHeld;
        }

        /// <summary>
        ///     Runs the LMB firearm branch. Returns true when the firearm owns LMB this frame (firing or not), so
        ///     the caller skips the melee click path; false only when no firearm is in hand.
        /// </summary>
        private bool TickDirectFirearm(Unit unit, bool pointerOverUi)
        {
            if (!HasDirectFirearm())
            {
                _directFirearmTrigger.Update(false, ReadDirectFireHeld(), false);
                return false;
            }

            // A melee click must not survive a swap to a gun.
            _directClickPressActive = false;

            var held = ReadDirectFireHeld();
            var syntheticHeld = DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.FireHeld;
            var refuse = !syntheticHeld
                         && _directFirearmTrigger.IsPress(held)
                         && (pointerOverUi || IsFriendlyUnitUnderDirectCursor(unit));

            _directFirearmTrigger.Update(true, held, refuse);
            if (!_directFirearmTrigger.Firing) return true;

            if (_directDefense != null && !_directDefense.CanAttack) return true;

            // Mirrors the RTS path: a reload owns the trigger, so no dry-fire noise while it runs.
            if (_directWeapon.IsReloading) return true;

            if (TryResolveDirectFirearmAimPoint(out var aim) && CanMountedFireAt(unit, aim)) _directWeapon.TryFireAt(aim, true);

            return true;
        }

        /// <summary>
        ///     Chest height on a valid hostile under the cursor, otherwise chest height over the cursor ground
        ///     point, so a free shot travels level instead of into the ground.
        /// </summary>
        private bool TryResolveDirectFirearmAimPoint(out Vector3 aim)
        {
            aim = Vector3.zero;

            var syntheticAim = DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.AimOverride;
            if (!syntheticAim && TryGetUnitHealthUnderCursor(out var health) && health != null)
            {
                var target = health.GetComponentInParent<Unit>();
                if (IsValidEncounterTarget(target))
                {
                    aim = target.transform.position + Vector3.up * firearmTargetAimHeightMeters;
                    return true;
                }
            }

            if (!ReadDirectCursorAim(out var ground)) return false;

            aim = ground + Vector3.up * firearmTargetAimHeightMeters;
            return true;
        }

        private float ResolveDirectFirearmSpeedMultiplier()
        {
            return HasDirectFirearm() ? _directWeapon.AimMoveSpeedMultiplier : 1f;
        }
    }
}
