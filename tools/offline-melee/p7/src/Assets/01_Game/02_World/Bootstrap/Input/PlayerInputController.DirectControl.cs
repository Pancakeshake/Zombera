// Scope: direct (WASD) control — tunables, mode policy, device reads, movement/aim and enter/exit wiring.

#region

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Factions;
using Zombera.World.Input;

#endregion

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        [Header("Direct Control")]
        [SerializeField] private DirectControlEntry directControlEntry = DirectControlEntry.LatchOnMoveKey;
        [SerializeField] private bool followDirectlyControlledUnit = true;
        [SerializeField] [Min(0f)] private float directAttackReach = 1f;
        [SerializeField] [Range(0f, 180f)] private float directAttackConeDegrees = 70f;
        [SerializeField] private DirectDefenseTuning directDefenseTuning = DirectDefenseTuning.Default;

        private DirectControlModePolicy _directControlPolicy;
        private Unit _directControlledUnit;
        private UnitDirectDefense _directDefense;
        private PlayerFollowCamera _directFollowCamera;
        private bool _directCameraOverridden;
        private bool _directClickPressActive;
        private Vector2 _directClickStartScreen;
        private bool _hasDirectAimPoint;
        private Vector3 _directAimPoint;
        private readonly List<Unit> _directAttackCandidates = new(16);
        private readonly List<Vector3> _directTargetPositions = new(16);
        private readonly List<IDamageable> _directAttackTargets = new(1);

        /// <summary>
        ///     Runs direct-control mode for one frame. Returns true while the player is directly driving a unit;
        ///     the caller then skips click-to-move, dig/engage and the 2 m auto-engage.
        /// </summary>
        internal bool TickDirectControl(bool pointerOverUi)
        {
            var selectedUnit = ResolveDirectControlSelection(out var selectedIsEligible);
            var policy = EnsureDirectControlPolicy();
            var movePressed = ReadDirectMoveInput().sqrMagnitude > 0.0001f;

            // Esc belongs to a suspending system (e.g. NPC dialogue), and also on the frame that system already
            // consumed it — it may have closed and resumed earlier this frame, so IsSuspended alone misses it.
            var escOwnedElsewhere = DirectControlRegistry.IsSuspended || DirectControlRegistry.EscConsumedFrame == Time.frameCount;

            policy.Tick(new DirectControlPolicyInput
            {
                SelectedCount = squadManager != null ? squadManager.SelectedMembers.Count : 0,
                SelectedIsEligible = selectedIsEligible,
                SelectedId = selectedUnit != null ? selectedUnit.GetInstanceID() : -1,
                Suspended = IsDirectControlSuspended(),
                MovePressed = movePressed,
                EscPressed = !escOwnedElsewhere
                             && Keyboard.current != null
                             && Keyboard.current.escapeKey.wasPressedThisFrame
            });

            if (policy.ConsumedEsc) DirectControlRegistry.EscConsumedFrame = Time.frameCount;

            if (!policy.Active || selectedUnit == null)
            {
                ExitDirectControl();
                return false;
            }

            // Handles both the first entry and a latch surviving a swap to another single eligible unit.
            if (!ReferenceEquals(selectedUnit, _directControlledUnit) || _directDefense == null)
                EnterDirectControl(selectedUnit);

            if (_directControlledUnit == null) return false;

            TickActiveDirectControl(selectedUnit, pointerOverUi);
            return true;
        }

        /// <summary>Releases direct control (and restores the camera). Safe to call when inactive.</summary>
        internal void ExitDirectControl()
        {
            if (_directControlledUnit != null) ReleaseControlledUnit(true);
            ClearDirectFacing();
        }

        private DirectControlModePolicy EnsureDirectControlPolicy()
        {
            if (_directControlPolicy == null || _directControlPolicy.Entry != directControlEntry)
                _directControlPolicy = new DirectControlModePolicy(directControlEntry);

            return _directControlPolicy;
        }

        private Unit ResolveDirectControlSelection(out bool eligible)
        {
            eligible = false;

            if (squadManager == null) return null;

            var members = squadManager.SelectedMembers;
            if (members == null || members.Count != 1) return null;

            var member = members[0];
            var unit = member != null ? member.Unit : null;
            if (unit == null) return null;

            eligible = IsEligibleDirectControlUnit(unit);
            return unit;
        }

        private bool IsEligibleDirectControlUnit(Unit unit)
        {
            if (unit == null || !unit.IsAlive) return false;
            if (ResolveUnitController(unit) == null) return false;

            return IsFriendlyToPlayerUnit(unit);
        }

        private bool IsFriendlyToPlayerUnit(Unit unit)
        {
            if (unit == null) return false;
            if (playerUnit == null) return true;

            return !FactionManager.AreUnitsHostile(playerUnit, unit);
        }

        private static UnitController ResolveUnitController(Unit unit)
        {
            if (unit == null) return null;

            return unit.Controller != null ? unit.Controller : unit.GetComponent<UnitController>();
        }

        private bool IsDirectControlSuspended()
        {
            return suspendGameplayInputWhileBuilding && BuildModeState.IsActive;
        }

        private void EnterDirectControl(Unit unit)
        {
            if (_directControlledUnit != null) ReleaseControlledUnit(false);
            if (unit == null) return;

            var controller = ResolveUnitController(unit);
            if (controller == null) return;
            if (!DirectControlRegistry.Acquire(unit)) return;

            _directControlledUnit = unit;
            BindDirectWeapon(unit);

            // An RTS firearm state must not keep driving standoff moves while WASD owns the unit.
            ClearFirearmRangedCombatState();

            _directDefense = UnitDirectDefense.Ensure(unit);
            _directDefense?.Configure(directDefenseTuning);
            controller.BeginDirectDrive();

            // RMB becomes block while active, so an in-flight dig must not keep running behind it.
            diggingSystem?.CancelDig();

            if (followDirectlyControlledUnit) FollowDirectControlledUnit(unit.transform);
        }

        private void ReleaseControlledUnit(bool restoreCamera)
        {
            var unit = _directControlledUnit;
            ReleaseDirectWeapon();
            _directControlledUnit = null;
            _directDefense = null;
            _directClickPressActive = false;
            _hasDirectAimPoint = false;
            _directAttackCandidates.Clear();
            _directTargetPositions.Clear();
            _directAttackTargets.Clear();

            if (unit != null)
            {
                ResolveUnitController(unit)?.EndDirectDrive();
                unit.GetComponent<UnitDirectDefense>()?.SetBlockHeld(false);
                DirectControlRegistry.Release(unit);
            }

            if (!restoreCamera || !_directCameraOverridden) return;

            _directCameraOverridden = false;
            var home = playerUnit != null ? playerUnit.transform : transform;
            if (_directFollowCamera != null && home != null) _directFollowCamera.SetTarget(home);
        }

        private void FollowDirectControlledUnit(Transform target)
        {
            var followCamera = ResolveFollowCamera();
            if (followCamera == null) return;

            _directFollowCamera = followCamera;
            followCamera.SetTarget(target);
            _directCameraOverridden = true;
        }

        private PlayerFollowCamera ResolveFollowCamera()
        {
            var camera = worldCamera != null ? worldCamera : Zombera.Core.CameraRegistry.Main;
            return camera != null ? camera.GetComponent<PlayerFollowCamera>() : null;
        }

        private Vector2 ReadDirectMoveInput()
        {
            var move = Vector2.zero;
            var keyboard = Keyboard.current;

            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed) move.y += 1f;
                if (keyboard.sKey.isPressed) move.y -= 1f;
                if (keyboard.dKey.isPressed) move.x += 1f;
                if (keyboard.aKey.isPressed) move.x -= 1f;
            }

            if (DirectControlSyntheticInput.Enabled) move += DirectControlSyntheticInput.Move;

            return Vector2.ClampMagnitude(move, 1f);
        }

        private static bool ReadDirectBlockHeld()
        {
            var held = Mouse.current != null && Mouse.current.rightButton.isPressed;
            if (DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.BlockHeld) held = true;

            return held;
        }

        private static bool ReadDirectDodgeRequested()
        {
            var requested = Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
            if (DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.ConsumeDodgeRequested())
                requested = true;

            return requested;
        }

        private Vector3 ResolveDirectCameraForward()
        {
            var camera = ResolveDirectFacingCamera();
            return camera != null ? camera.transform.forward : Vector3.forward;
        }

        private void TickActiveDirectControl(Unit unit, bool pointerOverUi)
        {
            var controlledController = ResolveUnitController(unit);
            if (controlledController == null) return;

            // A knocked-out unit is suspended by its own state owner: it must not dodge, block, swing or
            // fire even while the player still holds its controls. Reads the pushed controller flag, no lookup.
            if (DirectControlRegistry.IsSuspended || controlledController.IsKnockedOut)
            {
                TickSuspendedDirectControl(controlledController);
                if (!controlledController.IsKnockedOut) TickMountedSuspendedFire(unit, pointerOverUi);
                return;
            }

            var moveInput = ReadDirectMoveInput();
            var worldMove = DirectMoveMath.CameraRelativeMove(moveInput, ResolveDirectCameraForward());
            if (moveInput.sqrMagnitude > 0.0001f) ClearPendingDoorInteraction();

            UpdateDirectFacing(controlledController);
            TickDirectDefense(unit, worldMove);
            ApplyDirectVelocity(controlledController, worldMove);

            if (pointerOverUi) _directClickPressActive = false;

            TickDirectAttack(unit, pointerOverUi);
        }

        /// <summary>
        ///     Holds direct drive latched but motionless while another system owns a suspension: movement, block,
        ///     dodge and attack input are ignored (and not consumed), and aim follows the suspender's face point
        ///     or is cleared so the unit keeps its current facing at zero velocity.
        /// </summary>
        private void TickSuspendedDirectControl(UnitController controlledController)
        {
            PauseDirectFirearm();

            var defense = _directDefense;
            if (defense != null) defense.SetBlockHeld(false);

            controlledController.SetDirectDriveVelocity(Vector3.zero);

            var hasFacePoint = DirectControlRegistry.TryGetSuspendFacePoint(out var facePoint);
            controlledController.SetDirectAimPoint(hasFacePoint ? facePoint : (Vector3?)null);
            controlledController.SetDirectFacingDirection(null);
        }

        private void TickDirectDefense(Unit unit, Vector3 worldMove)
        {
            var rmbHeld = ReadDirectBlockHeld();
            TickDirectAiming(rmbHeld);

            var defense = _directDefense;
            if (defense == null) return;

            // RMB is block only while no firearm is in hand; a gun turns it into aim.
            defense.SetBlockHeld(rmbHeld && !HasDirectFirearm());

            if (!ReadDirectDodgeRequested()) return;

            var aimForward = ResolveDirectAimForward(unit);
            defense.TryDodge(DirectMoveMath.ResolveDodgeDirection(worldMove, aimForward));
        }

        private Vector3 ResolveDirectAimForward(Unit unit)
        {
            if (unit == null) return Vector3.forward;

            if (_directFacingForward.sqrMagnitude > 0.0001f) return _directFacingForward;

            var origin = unit.transform.position;
            if (_hasDirectAimPoint)
            {
                var delta = _directAimPoint - origin;
                delta.y = 0f;
                if (delta.sqrMagnitude > 0.0001f) return delta.normalized;
            }

            return unit.transform.forward;
        }

        private void ApplyDirectVelocity(UnitController controlledController, Vector3 worldMove)
        {
            var defense = _directDefense;
            if (defense != null && defense.IsDodging)
            {
                controlledController.SetDirectDriveVelocity(defense.DodgeVelocity, true);
                return;
            }

            var speed = controlledController.DirectDriveSpeed;
            var multiplier = defense != null ? defense.MoveSpeedMultiplier : 1f;
            multiplier *= ResolveDirectFirearmSpeedMultiplier();
            controlledController.SetDirectDriveVelocity(worldMove * (speed * multiplier));
        }
    }
}
