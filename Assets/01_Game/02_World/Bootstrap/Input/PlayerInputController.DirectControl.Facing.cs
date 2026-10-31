// Scope: direct-control facing source selection (camera forward vs combat facings).

#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.World.Input;

#endregion

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        [SerializeField] private float directCombatFacingHoldSeconds = 0.6f;

        private Unit _directCombatFacingTarget;
        private float _directCombatFacingUntilTime;
        private Vector3 _directFacingForward;

        /// <summary>
        ///     Chooses the facing for this frame — firearm/block cursor aim, a held combat target, the flattened
        ///     camera forward, then the cursor — and pushes exactly one of the two facing channels to the unit.
        /// </summary>
        private void UpdateDirectFacing(UnitController controlledController)
        {
            if (_directControlledUnit != null && Zombera.Characters.Riding.MountOccupancy.IsRiding(_directControlledUnit)) return;
            var hasCursorAim = ReadDirectCursorAim(out var cursorAim);
            var hasCameraForward = ReadDirectCameraFacing(out var cameraForward);

            var firearmAiming = IsDirectFirearmFacingCursor();

            var source = DirectFacingMath.ChooseSource(
                firearmAiming,
                ReadDirectBlockHeld() && !HasDirectFirearm(),
                TryGetDirectCombatFacingTarget(out var combatTarget),
                hasCursorAim,
                hasCameraForward);

            ApplyDirectFacing(controlledController, source, cursorAim, cameraForward, combatTarget);
        }

        /// <summary>Starts (or restarts) the window in which a fresh combat target outranks the camera.</summary>
        private void BeginDirectCombatFacing(Unit target)
        {
            if (target == null || !target.IsAlive)
            {
                ClearDirectCombatFacing();
                return;
            }

            _directCombatFacingTarget = target;
            _directCombatFacingUntilTime = Time.time + Mathf.Max(0f, directCombatFacingHoldSeconds);
        }

        /// <summary>Drops the combat hold and the cached camera facing; the next tick re-resolves both.</summary>
        private void ClearDirectFacing()
        {
            _hasDirectAimPoint = false;
            _directAimPoint = Vector3.zero;
            _directFacingForward = Vector3.zero;
            ClearDirectCombatFacing();
        }

        private bool ReadDirectCursorAim(out Vector3 point)
        {
            var hasPoint = TryGetGroundPoint(out point);

            // The OS cursor always wins over a virtual pointer, so a play test can only aim deterministically
            // through this override.
            if (DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.AimOverride)
            {
                point = DirectControlSyntheticInput.AimPoint;
                hasPoint = true;
            }

            _hasDirectAimPoint = hasPoint;
            _directAimPoint = point;
            return hasPoint;
        }

        private bool ReadDirectCameraFacing(out Vector3 flatForward)
        {
            flatForward = Vector3.zero;
            var camera = ResolveDirectFacingCamera();
            if (camera == null) return false;

            var cameraTransform = camera.transform;
            return DirectFacingMath.TryFlattenCameraForward(
                cameraTransform.forward, cameraTransform.up, out flatForward);
        }

        private Camera ResolveDirectFacingCamera()
        {
            return worldCamera != null ? worldCamera : Zombera.Core.CameraRegistry.Main;
        }

        private bool TryGetDirectCombatFacingTarget(out Unit target)
        {
            target = _directCombatFacingTarget;
            if (target == null) return false;

            if (target.IsAlive && Time.time < _directCombatFacingUntilTime) return true;

            ClearDirectCombatFacing();
            target = null;
            return false;
        }

        private void ClearDirectCombatFacing()
        {
            _directCombatFacingTarget = null;
            _directCombatFacingUntilTime = 0f;
        }

        private void ApplyDirectFacing(
            UnitController controlledController,
            DirectFacingSource source,
            Vector3 cursorAim,
            Vector3 cameraForward,
            Unit combatTarget)
        {
            var unitPosition = controlledController.transform.position;

            switch (source)
            {
                case DirectFacingSource.CursorAim:
                    SetDirectAimFacing(controlledController, cursorAim, unitPosition);
                    return;
                case DirectFacingSource.CombatTarget:
                    SetDirectAimFacing(controlledController, combatTarget.transform.position, unitPosition);
                    return;
                case DirectFacingSource.CameraForward:
                    SetDirectCameraFacing(controlledController, cameraForward);
                    return;
                default:
                    SetDirectNoFacing(controlledController);
                    return;
            }
        }

        private void SetDirectAimFacing(UnitController controlledController, Vector3 point, Vector3 unitPosition)
        {
            _directFacingForward = FlatDirection(point - unitPosition);
            controlledController.SetDirectAimPoint(point);
            controlledController.SetDirectFacingDirection(null);
        }

        private void SetDirectCameraFacing(UnitController controlledController, Vector3 cameraForward)
        {
            _directFacingForward = cameraForward;
            controlledController.SetDirectAimPoint(null);
            controlledController.SetDirectFacingDirection(cameraForward);
        }

        private void SetDirectNoFacing(UnitController controlledController)
        {
            _directFacingForward = Vector3.zero;
            controlledController.SetDirectAimPoint(null);
            controlledController.SetDirectFacingDirection(null);
        }

        /// <summary>XZ direction to <paramref name="delta" />, or zero when it is too short to aim with.</summary>
        private static Vector3 FlatDirection(Vector3 delta)
        {
            var flat = new Vector3(delta.x, 0f, delta.z);
            if (flat.sqrMagnitude <= 0.0001f) return Vector3.zero;

            return flat.normalized;
        }
    }
}
