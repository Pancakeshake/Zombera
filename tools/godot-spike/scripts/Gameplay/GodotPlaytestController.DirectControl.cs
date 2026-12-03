// GodotPlaytestController.DirectControl.cs — Single-player direct WASD + sprint movement,
// RMB Aim + LMB aimed attack, Shift+RMB move order, multi-squad selection (Shift+1-4 / ~ / drag box),
// First-Person eye camera + crosshair + PlayerRoot hide/restore, and [V] 3RD/1ST/RTS badge sync.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController
    {
        private const float DirectWalkSpeedMps = 4.4f;
        private const float DirectSprintSpeedMps = 7.4f;
        private const float DirectSimSyncIntervalSec = 0.10f;
        private const float DirectTurnSmoothRate = 14f;
        private const float MarqueeDragThresholdPx = 18f;

        private int _selectedSquadMask = 1;
        private bool _directPoseInitialized, _directMoving, _isAimingRmb, _lmbMarqueePending, _lmbMarqueeDragging, _isMeleeWeaponEquipped;
        private Vector2 _directPosXZ, _lmbDownPos, _lmbDragPos;
        private Vector2? _directMoveTargetXZ;
        private Vector3 _aimWorldPos;
        public bool IsAimingRmb => _isAimingRmb; public bool IsMeleeWeaponEquipped => _isMeleeWeaponEquipped; public Vector3 AimWorldPos => _aimWorldPos;
        private float _directVisualYaw, _directSpeedMps, _directSimSyncAccum;
        private Button _cachedCamModeBtn;
        private int _meleeComboSeq;

        private Node3D _aimVisualRoot;
        private MeshInstance3D _aimLineMesh, _aimReticleRing;
        private CanvasLayer _directHudLayer;
        private Control _crosshairRoot;
        private ColorRect _crossTop, _crossBottom, _crossLeft, _crossRight, _marqueeRect;

        public int SelectedSquadCount => (_selectedSquadMask & 1) + ((_selectedSquadMask >> 1) & 1) + ((_selectedSquadMask >> 2) & 1) + ((_selectedSquadMask >> 3) & 1);
        public GodotCameraControlMode ActiveCameraControlMode => _camera?.ControlMode ?? GodotCameraControlMode.RtsTactical;
        public bool IsDirectControlActive => SelectedSquadCount == 1 && _camera != null && _camera.ControlMode != GodotCameraControlMode.RtsTactical;

        internal bool OwnsPlayerPose => _camera != null && !IsMenuActive && !_driveCtrl.IsActive && _directPoseInitialized;

        private void InitializeDirectControl(Node3D parent)
        {
            if (parent == null || _aimVisualRoot != null) return;
            (_actors as GodotRealActorSystem)?.Characters.SetFootingController(this);
            BuildAimVisuals(parent); BuildDirectHudOverlay(parent);
        }

        private void OnDeployedIntoWorld(Vector2 spawnXZ)
        {
            _blueprintBuild.ClearWorkEffects();
            _worldRenderer.ClearUtilityPresentation();
            ResetFootContacts();
            CancelBufferedMelee();
            _selectedSquadMask = 1; _directPosXZ = spawnXZ; _directPoseInitialized = true;
            _directMoveTargetXZ = null; _isAimingRmb = false; _directMoving = false; _directSpeedMps = 0f;
            _isVaulting = false; _vaultIgnoredSegIdx = -1; _playerJumpOffsetY = 0f; _playerVertVel = 0f;
            _followPlayerCamera = true; _lastFollowXZ = spawnXZ;
            _rtsOverlay.SelectSquadMember(0, _crimsonUi, null); _squadVisuals.NotifySquadSelected(0);
            _camera?.SetControlMode(GodotCameraControlMode.DirectThirdPerson, spawnXZ, 13.5f, 28f);
            if (_actors?.PlayerRoot != null) { _actors.PlayerRoot.GlobalPosition = new Vector3(spawnXZ.X, SampleWalkableGroundY(spawnXZ.X, spawnXZ.Y), spawnXZ.Y); _actors.PlayerRoot.Visible = true; }
            _cachedPlaytest = TryFetchPlaytestState(); SyncActiveWeaponStateFromSnapshot(_cachedPlaytest);
            SyncCameraModeButtonLabel();
            _lastActionToast = "3RD-PERSON DIRECT: WASD Run | Space Jump/Vault | LMB Attack | Hold RMB Guard/Aim | Shift+RMB Move | V Cam";
        }

        private void CycleCameraControlMode()
        {
            if (_camera == null) return;
            CancelBufferedMelee();
            SetLocalGuard(false, false);
            var next = _camera.CycleControlMode(SelectedSquadCount == 1 && !_driveCtrl.IsActive, ResolveActionAnchorXZ());
            _followPlayerCamera = next != GodotCameraControlMode.RtsTactical;
            _isAimingRmb = false; SetAimVisualsVisible(false);
            if (next == GodotCameraControlMode.FirstPerson) _camera.SetFirstPersonMouseCapture(true);
            ApplyPlayerRootVisibilityForMode();
            if (next == GodotCameraControlMode.DirectThirdPerson && _cachedPlaytest?.WorldMeta is { } meta && (meta.InVehicle || meta.MountedHorse)) ArmCameraProfileBlend(meta);
            SyncCameraModeButtonLabel(); _audio.PlayCue("ui_click");
            _lastActionToast = next switch
            {
                GodotCameraControlMode.DirectThirdPerson => "Camera [V] 3RD: WASD Move | Space Jump/Vault | Hold RMB Guard/Aim | LMB Attack | Shift+RMB Move",
                GodotCameraControlMode.FirstPerson => "Camera [V] 1ST: Mouse Look | WASD Move | Space Jump/Vault | Hold RMB Guard/ADS | LMB Attack | Esc Release",
                _ => "Camera [V] RTS: WASD Pan | RMB Move Squad | MMB/RMB-Drag Orbit | P Pause | ~ Select All"
            };
        }

        private int ResolveActiveSquadMemberCount() =>
            Math.Clamp((_main?.GameStartApplier?.ActiveGameStart?.SquadCount ?? 0) is > 0 and var sc ? sc : (_main?.LastFrame?.Squad?.Count ?? 1), 1, 4);

        private bool HandleSquadSelectionKey(Key code, bool shiftHeld)
        {
            if (code == Key.Quoteleft) { ToggleSelectAllSquad(); return true; }
            if (code < Key.Key1 || code > Key.Key4) return false;
            var idx = (int)(code - Key.Key1);
            var equippedHotbar = !shiftHeld && SelectHotbarSlot(idx);
            if (idx >= ResolveActiveSquadMemberCount()) { _selectedSquadMask = 1; _rtsOverlay.SelectSquadMember(0, _crimsonUi, null); _squadVisuals.NotifySquadSelected(0); return true; }
            var bit = 1 << idx;
            _selectedSquadMask = shiftHeld && (_selectedSquadMask ^ bit) != 0 ? (_selectedSquadMask ^ bit) : bit;
            _rtsOverlay.SelectSquadMember(idx, _crimsonUi, _audio); _squadVisuals.NotifySquadSelected(idx);
            ExitFirstPersonIfMultiSquad();
            if (SelectedSquadCount > 1) _lastActionToast = $"Squad ({SelectedSquadCount} selected): WASD Pan | RMB Move Squad | ~ Solo";
            else if (!equippedHotbar) _lastActionToast = $"Survivor [{idx + 1}] selected: WASD Direct Move | Space Jump/Vault | Hold RMB Guard/Aim | Shift+RMB Move";
            return true;
        }

        private void ToggleSelectAllSquad()
        {
            var n = ResolveActiveSquadMemberCount();
            if (n <= 1) { _selectedSquadMask = 1; _rtsOverlay.SelectSquadMember(0, _crimsonUi, _audio); _squadVisuals.NotifySquadSelected(0); return; }
            var selectAll = SelectedSquadCount <= 1; _selectedSquadMask = selectAll ? ((1 << n) - 1) : 1;
            if (selectAll) { ExitFirstPersonIfMultiSquad(); _followPlayerCamera = false; _audio.PlayCue("ui_click"); _lastActionToast = $"Squad: ALL {n} Selected (RTS WASD Pan + RMB Move Order)"; return; }
            _rtsOverlay.SelectSquadMember(0, _crimsonUi, _audio); _squadVisuals.NotifySquadSelected(0);
            _lastActionToast = "Survivor [1] Selected (Direct WASD + Space Jump/Vault + Hold RMB Guard/Aim + Shift+RMB Move)";
        }

        private void ExitFirstPersonIfMultiSquad()
        {
            if (SelectedSquadCount <= 1 || _camera?.ControlMode != GodotCameraControlMode.FirstPerson) return;
            _camera.SetControlMode(GodotCameraControlMode.RtsTactical, ResolveActionAnchorXZ());
            _followPlayerCamera = false; ApplyPlayerRootVisibilityForMode(); SyncCameraModeButtonLabel();
        }

        private void HandleDirectControlInput(InputEvent ev)
        {
            if (IsDirectInputBlockedByUi()) { CancelTransientDirectInputs(); return; }
            if (ActiveCameraControlMode == GodotCameraControlMode.FirstPerson && SelectedSquadCount == 1) { HandleFirstPersonMouseInput(ev); return; }
            if (ActiveCameraControlMode == GodotCameraControlMode.DirectThirdPerson && SelectedSquadCount == 1) { HandleThirdPersonDirectInput(ev); return; }
            HandleRtsSquadMouseInput(ev);
        }

        private void HandleThirdPersonDirectInput(InputEvent ev)
        {
            if (ev is InputEventMouseButton mb)
            {
                if (mb.ButtonIndex == MouseButton.Right) { HandleThirdPersonRightClick(mb); return; }
                if (mb.ButtonIndex == MouseButton.Left && mb.Pressed)
                {
                    Vector3? aimTarget = FacingCursor ? _aimWorldPos : null;
                    if (aimTarget.HasValue) FaceTowardWorldPoint(aimTarget.Value);
                    ExecuteAimedCombatAttack(aimTarget, directClick: true);
                }
                return;
            }
            if (ev is InputEventMouseMotion mm && FacingCursor && TryPickWorldAimPoint(mm.Position, out var moveAim))
            {
                _aimWorldPos = moveAim; FaceTowardWorldPoint(moveAim); if (_isAimingRmb) UpdateAimLineVisual();
            }
        }

        private void HandleThirdPersonRightClick(InputEventMouseButton mb)
        {
            if (HandleMeleeGuardMouse(mb, firstPerson: false)) return;
            if (mb.ShiftPressed)
            {
                _isAimingRmb = false; SetAimVisualsVisible(false);
                if (mb.Pressed && TryPickWorldAimPoint(mb.Position, out var movePos)) IssueSingleSurvivorMoveOrder(movePos);
                return;
            }
            _isAimingRmb = mb.Pressed;
            if (_camera != null) _camera.DirectAimActive = _isAimingRmb;
            if (_isAimingRmb && TryPickWorldAimPoint(mb.Position, out var aimPt))
            {
                _aimWorldPos = aimPt; FaceTowardWorldPoint(aimPt); UpdateAimLineVisual();
                return;
            }
            SetAimVisualsVisible(false);
        }

        private void HandleFirstPersonMouseInput(InputEvent ev)
        {
            if (ev is not InputEventMouseButton mb) return;
            if (mb.ButtonIndex == MouseButton.Right)
            {
                if (HandleMeleeGuardMouse(mb, firstPerson: true)) return;
                if (mb.ShiftPressed)
                {
                    if (_camera != null) _camera.FirstPersonAiming = false;
                    if (mb.Pressed && TryPickFirstPersonCenterGround(out var movePos)) IssueSingleSurvivorMoveOrder(movePos);
                    return;
                }
                if (_camera != null) { _camera.FirstPersonAiming = mb.Pressed; if (mb.Pressed) _camera.SetFirstPersonMouseCapture(true); }
                return;
            }
            if (mb.ButtonIndex == MouseButton.Left && mb.Pressed)
            {
                _camera?.SetFirstPersonMouseCapture(true);
                var eye = _camera?.Camera?.GlobalPosition ?? new Vector3(_directPosXZ.X, SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y) + 1.66f, _directPosXZ.Y);
                ExecuteAimedCombatAttack(eye + (_camera?.EyeLookDirection ?? Vector3.Forward) * 18f, directClick: true);
            }
        }

        private void HandleRtsSquadMouseInput(InputEvent ev)
        {
            if (_rtsOverlay.TryHandleRightClick(ev, _camera, _physicsNav, SampleWalkableGroundY, out var hitPos))
            {
                _rtsOverlay.IssueMoveOrder(hitPos, "MoveTo", _rtsOverlay.SelectedSquadIndex, _simHost, _audio);
                _squadVisuals.NotifyWaypointPulse(hitPos, isAttack: false);
                if ((_selectedSquadMask & 1) != 0) _directMoveTargetXZ = new Vector2(hitPos.X, hitPos.Z);
                _lastActionToast = SelectedSquadCount > 1
                    ? $"RTS Move Squad ({SelectedSquadCount} units) -> ({hitPos.X:F0}, {hitPos.Z:F0})"
                    : $"RTS Move Squad [{_rtsOverlay.SelectedSquadIndex + 1}] -> ({hitPos.X:F0}, {hitPos.Z:F0})";
                return;
            }
            if (ev is InputEventMouseButton lmb && lmb.ButtonIndex == MouseButton.Left)
            {
                if (lmb.Pressed) { _lmbMarqueePending = true; _lmbMarqueeDragging = false; _lmbDownPos = lmb.Position; _lmbDragPos = lmb.Position; return; }
                if (!_lmbMarqueePending) return;
                _lmbMarqueePending = false;
                if (_lmbMarqueeDragging) { _lmbMarqueeDragging = false; if (_marqueeRect != null) _marqueeRect.Visible = false; ApplyMarqueeSquadSelection(_lmbDownPos, lmb.Position); return; }
                ExecuteAimedCombatAttack(null);
            }
            else if (ev is InputEventMouseMotion mm && _lmbMarqueePending)
            {
                _lmbDragPos = mm.Position;
                if ((_lmbDragPos - _lmbDownPos).Length() >= MarqueeDragThresholdPx) { _lmbMarqueeDragging = true; UpdateMarqueeVisual(_lmbDownPos, _lmbDragPos); }
            }
        }

        private void UpdateDirectSurvivorControl(GameSimFrame frame, float dt)
        {
            SyncDirectPoseFromExternalIfNeeded(frame);
            var uiBlocked = IsDirectInputBlockedByUi();
            if (uiBlocked) CancelTransientDirectInputs();
            var mode = ActiveCameraControlMode;
            var directActive = IsDirectControlActive && !_driveCtrl.IsActive;
            UpdateBufferedMelee(directActive, uiBlocked);
            if ((_keyGuard || _mouseGuard) && !OnFootForMelee) SetLocalGuard(false, false);
            if (_mouseGuard && (!directActive || !_isMeleeWeaponEquipped)) SetLocalGuard(_keyGuard, false);
            if (_camera != null)
            {
                _camera.SuppressWasdPan = _driveCtrl.IsActive || directActive || uiBlocked;
                _camera.AllowRightDragOrbit = !directActive || mode == GodotCameraControlMode.RtsTactical;
                _camera.DirectAimActive = _isAimingRmb && directActive && mode == GodotCameraControlMode.DirectThirdPerson;
            }
            if (OwnsPlayerPose)
            {
                StepJumpAndVault(dt);
                if (!_isVaulting)
                {
                    if (directActive && !uiBlocked) StepDirectSurvivorMotion(dt, mode); else StepAutoWalkTargetOnly(dt);
                }
                ApplyDirectPoseToWorldAndSim(frame, dt, directActive || _directMoving || _isVaulting || _playerJumpOffsetY > 0.01f);
            }
            ApplyPlayerRootVisibilityForMode(uiBlocked);
            UpdateCrosshairOverlay(mode == GodotCameraControlMode.FirstPerson && !uiBlocked && _main?.HideHud != true);
            if (_isAimingRmb && directActive && mode == GodotCameraControlMode.DirectThirdPerson) UpdateAimLineVisual(); else SetAimVisualsVisible(false);
            UpdateFollowCameraTransform(frame, dt, mode);
        }

        private void StepDirectSurvivorMotion(float dt, GodotCameraControlMode mode)
        {
            var cdt = Math.Clamp(dt, 0.001f, 0.1f);
            var fwd = _camera != null ? _camera.ForwardXZ : new Vector2(0f, -1f);
            var right = _camera != null ? _camera.RightXZ : new Vector2(1f, 0f);
            var move = ReadDirectGroundInput(fwd, right);
            if (move.LengthSquared() > 0.001f)
            {
                _directMoveTargetXZ = null;
                var dir = move.Normalized(); var speed = (Input.IsKeyPressed(Key.Shift) ? DirectSprintSpeedMps : DirectWalkSpeedMps) * ResolveStealthSpeedMultiplier() * (_main?.Ballistics?.ActiveReloadMoveSpeedMultiplier ?? 1f);
                AdvanceDirectPosition(dir, speed, dt);
                UpdateDirectFacing(dir, mode, cdt); return;
            }
            StepAutoWalkTargetOnly(dt);
            if (mode == GodotCameraControlMode.FirstPerson) _directVisualYaw = MathF.Atan2(fwd.X, fwd.Y);
            else if (FacingCursor) FaceTowardWorldPoint(_aimWorldPos);
        }

        private void StepAutoWalkTargetOnly(float dt)
        {
            if (!_directMoveTargetXZ.HasValue) { _directSpeedMps = 0f; _directMoving = false; return; }
            var delta = _directMoveTargetXZ.Value - _directPosXZ; var dist = delta.Length();
            if (dist <= 0.45f) { _directMoveTargetXZ = null; _directSpeedMps = 0f; _directMoving = false; return; }
            var dir = delta / dist; var speed = (dist > 14f ? DirectSprintSpeedMps : DirectWalkSpeedMps) * ResolveStealthSpeedMultiplier() * (_main?.Ballistics?.ActiveReloadMoveSpeedMultiplier ?? 1f);
            if (dt <= 0f || !float.IsFinite(dt)) return;
            AdvanceDirectPosition(dir, speed, dt, dist);
            if (!_directMoving) { _directMoveTargetXZ = null; return; }
            if (!FacingCursor) _directVisualYaw = Mathf.LerpAngle(_directVisualYaw, MathF.Atan2(dir.X, dir.Y), 1f - MathF.Exp(-DirectTurnSmoothRate * Math.Clamp(dt, 0.001f, 0.1f)));
        }

        private void UpdateDirectFacing(Vector2 moveDir, GodotCameraControlMode mode, float dt)
        {
            if (mode == GodotCameraControlMode.FirstPerson) { var f = _camera != null ? _camera.ForwardXZ : moveDir; _directVisualYaw = MathF.Atan2(f.X, f.Y); return; }
            if (FacingCursor) { FaceTowardWorldPoint(_aimWorldPos); return; }
            _directVisualYaw = Mathf.LerpAngle(_directVisualYaw, MathF.Atan2(moveDir.X, moveDir.Y), 1f - MathF.Exp(-DirectTurnSmoothRate * dt));
        }

        private void ApplyDirectPoseToWorldAndSim(GameSimFrame frame, float dt, bool activeMotion)
        {
            var y = SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y) + _playerJumpOffsetY;
            ApplyDirectPlayerRig(y, ComputeVaultBodyPitchRad());
            if (frame?.Player != null) { frame.Player.X = _directPosXZ.X; frame.Player.Y = y; frame.Player.Z = _directPosXZ.Y; frame.Player.Yaw = -_directVisualYaw; frame.Player.Moving = _directMoving; frame.Player.Speed = _directSpeedMps; }
            if (!activeMotion || _simHost == null) return;
            if ((_directSimSyncAccum += dt) < DirectSimSyncIntervalSec) return;
            _directSimSyncAccum = 0f;
            _simHost.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = _directPosXZ.X, FocusZ = _directPosXZ.Y, TeleportPlayerX = _directPosXZ.X, TeleportPlayerZ = _directPosXZ.Y });
        }

        private void UpdateFollowCameraTransform(GameSimFrame frame, float dt, GodotCameraControlMode mode)
        {
            if (_camera == null || mode == GodotCameraControlMode.RtsTactical || !_followPlayerCamera) return;
            var targetXZ = _directPoseInitialized ? _directPosXZ : (frame?.Player != null ? new Vector2(frame.Player.X, frame.Player.Z) : _camera.TargetXZ);
            float? overrideDist = null;
            if (_cameraProfileBlendActive && mode == GodotCameraControlMode.DirectThirdPerson)
            {
                var d = Mathf.Lerp(_camera.Distance, _cameraProfileTargetDist, 1f - MathF.Exp(-_cameraProfileSmoothSpeed * Math.Clamp(dt, 0.001f, 0.1f)));
                if (MathF.Abs(d - _cameraProfileTargetDist) < 0.05f) { d = _cameraProfileTargetDist; _cameraProfileBlendActive = false; }
                overrideDist = d;
            }
            _lastFollowXZ = targetXZ; _camera.UpdateFollowPose(targetXZ, dt, overrideDist);
        }

        private void SyncDirectPoseFromExternalIfNeeded(GameSimFrame frame)
        {
            Vector2 liveXZ;
            if (frame?.Player != null && (MathF.Abs(frame.Player.X) > 0.01f || MathF.Abs(frame.Player.Z) > 0.01f)) liveXZ = new Vector2(frame.Player.X, frame.Player.Z);
            else if (_actors?.PlayerRoot != null) liveXZ = new Vector2(_actors.PlayerRoot.GlobalPosition.X, _actors.PlayerRoot.GlobalPosition.Z);
            else return;
            if (_directPoseInitialized && (liveXZ - _directPosXZ).LengthSquared() <= 9f) return;
            BindWalkedBuilding(-1);
            _directPosXZ = liveXZ; _directPoseInitialized = true;
            if (frame?.Player != null) _directVisualYaw = -frame.Player.Yaw;
        }

        private void IssueSingleSurvivorMoveOrder(Vector3 movePos)
        {
            _directMoveTargetXZ = new Vector2(movePos.X, movePos.Z);
            _rtsOverlay.IssueMoveOrder(movePos, "MoveTo", _rtsOverlay.SelectedSquadIndex, _simHost, _audio);
            _squadVisuals.NotifyWaypointPulse(movePos, isAttack: false);
            _lastActionToast = $"Move Survivor -> ({movePos.X:F0}, {movePos.Z:F0}) [Shift+RMB]";
        }

        private void SyncActiveWeaponStateFromSnapshot(ZomberaOrchHub.WorldSim.Playtest.PlaytestStateSnapshot snap)
        {
            var combat = snap?.Combat;
            var wId = !string.IsNullOrWhiteSpace(combat?.EquippedWeaponId) ? combat.EquippedWeaponId : ResolveActiveWeaponItemId(snap?.Inventory?.EquippedSlots);
            var wName = combat?.EquippedWeaponName ?? "";
            _isMeleeWeaponEquipped = (combat?.IsMelee == true) || IsLikelyMeleeWeapon(wId, wName);
            SyncBufferedMeleeWeapon(string.IsNullOrWhiteSpace(wId) ? wName : wId);
            if (_actors is not GodotRealActorSystem actors) return;
            actors.SyncEquippedWeaponVisual(!string.IsNullOrWhiteSpace(wId) ? wId : wName);
            actors.SetMeleeGuard(combat?.IsBlocking == true && OnFootForMelee);
        }

        private void ExecuteAimedCombatAttack(Vector3? aimPoint, bool directClick = false)
        {
            SyncActiveWeaponStateFromSnapshot(_cachedPlaytest);
            if (directClick && BufferDirectMeleeClick(aimPoint)) return;
            var isMelee = _isMeleeWeaponEquipped;
            ResolveLiveShotHitscan(aimPoint, isMelee);
            var dir = _liveShotImpactPos - _liveShotMuzzlePos;
            var aimYaw = dir.LengthSquared() > 1e-4f ? MathF.Atan2(dir.X, dir.Z) : _directVisualYaw;
            var realActors = _actors as GodotRealActorSystem;
            if (!isMelee) realActors?.TriggerCombatOneShot("fire", realActors.ActiveEquippedWeaponKey);
            var action = isMelee ? "combat.melee" : "combat.fire";
            var args = _liveShotHitEnemy
                ? Args(("aimYaw", aimYaw), ("targetId", _liveShotHitEnemyId), ("aimX", _liveShotImpactPos.X), ("aimZ", _liveShotImpactPos.Z))
                : Args(("aimYaw", aimYaw), ("aimX", _liveShotImpactPos.X), ("aimZ", _liveShotImpactPos.Z));
            try { DispatchPlaytest(action, args); }
            finally { _hasLiveShotResult = false; }
        }

        private bool TryPickWorldAimPoint(Vector2 screenPos, out Vector3 worldPt)
        {
            worldPt = Vector3.Zero;
            var cam = _camera?.Camera; if (cam == null) return false;
            var from = cam.ProjectRayOrigin(screenPos);
            if (_physicsNav.TryRaycastWorld(from, from + cam.ProjectRayNormal(screenPos) * 400f, out var hit, out _, out _))
            { worldPt = new Vector3(hit.X, SampleWalkableGroundY(hit.X, hit.Z), hit.Z); return true; }
            return _camera.TryProjectGroundPoint(screenPos, out worldPt);
        }

        private bool TryPickFirstPersonCenterGround(out Vector3 worldPt) =>
            TryPickWorldAimPoint((_camera?.Camera?.GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920f, 1080f)) * 0.5f, out worldPt);

        private void FaceTowardWorldPoint(Vector3 worldPt) { float dx = worldPt.X - _directPosXZ.X, dz = worldPt.Z - _directPosXZ.Y; if (dx * dx + dz * dz > 0.01f) _directVisualYaw = MathF.Atan2(dx, dz); }

        private void ApplyMarqueeSquadSelection(Vector2 p0, Vector2 p1)
        {
            var rect = new Rect2(new Vector2(MathF.Min(p0.X, p1.X), MathF.Min(p0.Y, p1.Y)), new Vector2(MathF.Abs(p1.X - p0.X), MathF.Abs(p1.Y - p0.Y)));
            var cam = _camera?.Camera; var frame = _main?.LastFrame; var mask = 0;
            if (cam != null && frame?.Player != null && rect.HasPoint(cam.UnprojectPosition(new Vector3(frame.Player.X, SampleWalkableGroundY(frame.Player.X, frame.Player.Z) + 0.9f, frame.Player.Z)))) mask |= 1;
            if (cam != null && frame?.Squad != null)
                for (var i = 0; i < Math.Min(frame.Squad.Count, 3); i++)
                    if (rect.HasPoint(cam.UnprojectPosition(new Vector3(frame.Squad[i].X, SampleWalkableGroundY(frame.Squad[i].X, frame.Squad[i].Z) + 0.9f, frame.Squad[i].Z)))) mask |= (1 << (i + 1));
            _selectedSquadMask = mask == 0 ? 0b1111 : mask; _audio.PlayCue("ui_click");
            _lastActionToast = SelectedSquadCount > 1 ? $"Box Selected {SelectedSquadCount} Squad Members (RMB Move Order)" : "Selected Lead Survivor (Direct WASD Control)";
        }

        private float ResolveStealthSpeedMultiplier()
        {
            var s = _main?.StealthAudio;
            if (s == null || !s.IsCrouched) return 1f;
            var sq = _main?.SquadJobs?.Level("player", SquadSkill.Stealth) ?? 0;
            var sm = _cachedPlaytest?.Combat?.SkillLevels != null && _cachedPlaytest.Combat.SkillLevels.TryGetValue("Stealth", out var v) ? (int)MathF.Round(v) : 0;
            return s.GetStealthMoveSpeedMultiplier(Math.Max(1, Math.Max(sq, sm)));
        }

        private void ApplyPlayerRootVisibilityForMode(bool uiBlocked = false)
        {
            if (_actors?.PlayerRoot == null) return;
            var hideFirst = _camera?.ControlMode == GodotCameraControlMode.FirstPerson && !uiBlocked;
            var hideInCar = _driveCtrl.IsActive && !_driveCtrl.IsHorse;
            _actors.PlayerRoot.Visible = !hideFirst && !hideInCar;
        }

        private bool IsDirectInputBlockedByUi() =>
            IsBuildingDirectoryOpen ||
            _main?.CombatDojo?.HasNpcDuel == true || _bootFlow.IsMenuActive || _buildModeActive || _crimsonUi.ActivePanelIndex >= 0 || _coopLobby.IsOpen || _diagHelp.IsControlsOpen || _redPen.IsOpen || _lootPanel.IsOpen;

        private void CancelTransientDirectInputs()
        {
            CancelBufferedMelee();
            SetLocalGuard(false, false);
            _isAimingRmb = false; _lmbMarqueePending = false; _lmbMarqueeDragging = false;
            SetAimVisualsVisible(false); if (_marqueeRect != null) _marqueeRect.Visible = false;
            _camera?.ReleaseMouseCapture();
        }

        private void SyncCameraModeButtonLabel()
        {
            if (_camera == null) return;
            if (_cachedCamModeBtn == null || !GodotObject.IsInstanceValid(_cachedCamModeBtn)) _cachedCamModeBtn = FindCameraModeButton(_main);
            if (_cachedCamModeBtn == null) return;
            var txt = _camera.ModeBadgeText;
            if (_cachedCamModeBtn.Text != txt) { _cachedCamModeBtn.Text = txt; GodotCrimsonTheme.ApplyButtonTheme(_cachedCamModeBtn, _camera.ControlMode != GodotCameraControlMode.RtsTactical, 11, 8, 4); }
        }

        private static Button FindCameraModeButton(Node node)
        {
            if (node == null) return null;
            if (node is Button b && b.Text != null && b.Text.StartsWith("[V] ", StringComparison.Ordinal)) return b;
            for (var i = 0; i < node.GetChildCount(); i++) { var hit = FindCameraModeButton(node.GetChild(i)); if (hit != null) return hit; }
            return null;
        }

        private void BuildAimVisuals(Node3D parent)
        {
            _aimVisualRoot = new Node3D { Name = "DirectAimVisuals", Visible = false };
            var mat = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.30f, 0.24f, 0.85f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _aimLineMesh = new MeshInstance3D { Name = "AimDirBeam", Mesh = new BoxMesh { Size = new Vector3(0.06f, 0.02f, 1f) }, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _aimReticleRing = new MeshInstance3D { Name = "AimGroundRing", Mesh = new TorusMesh { InnerRadius = 0.28f, OuterRadius = 0.38f, Rings = 16, RingSegments = 6 }, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _aimVisualRoot.AddChild(_aimLineMesh); _aimVisualRoot.AddChild(_aimReticleRing); parent.AddChild(_aimVisualRoot);
        }

        private void UpdateAimLineVisual()
        {
            if (_aimVisualRoot == null) return;
            if (!_isMeleeWeaponEquipped) { _aimVisualRoot.Visible = false; return; }
            var start = new Vector3(_directPosXZ.X, SampleWalkableGroundY(_directPosXZ.X, _directPosXZ.Y) + 0.14f, _directPosXZ.Y);
            var delta = new Vector3(_aimWorldPos.X, _aimWorldPos.Y + 0.14f, _aimWorldPos.Z) - start;
            var dir = delta.LengthSquared() > 1e-4f ? delta.Normalized() : new Vector3(MathF.Sin(_directVisualYaw), 0f, MathF.Cos(_directVisualYaw));
            _aimVisualRoot.Visible = true;
            _aimLineMesh.Visible = false; _aimReticleRing.GlobalPosition = start + dir * 2.1f; _aimReticleRing.Scale = new Vector3(2.2f, 1f, 2.2f);
        }
        private void SetAimVisualsVisible(bool vis) { if (_aimVisualRoot != null) _aimVisualRoot.Visible = vis; }

        private void BuildDirectHudOverlay(Node3D parent)
        {
            _directHudLayer = new CanvasLayer { Name = "DirectControlOverlayLayer", Layer = 8 }; parent.AddChild(_directHudLayer);
            var root = new Control { Name = "DirectOverlayRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect); _directHudLayer.AddChild(root);
            _crosshairRoot = new Control { Name = "FirstPersonCrosshair", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
            _crosshairRoot.SetAnchorsPreset(Control.LayoutPreset.Center); root.AddChild(_crosshairRoot);
            var col = new Color(0.96f, 0.94f, 0.88f, 0.86f);
            _crossTop = AddPip(_crosshairRoot, -1, -12, 2, 7, col); _crossBottom = AddPip(_crosshairRoot, -1, 5, 2, 7, col);
            _crossLeft = AddPip(_crosshairRoot, -12, -1, 7, 2, col); _crossRight = AddPip(_crosshairRoot, 5, -1, 7, 2, col);
            _marqueeRect = new ColorRect { Name = "RtsMarqueeBox", Visible = false, Color = new Color(0.86f, 0.24f, 0.24f, 0.22f), MouseFilter = Control.MouseFilterEnum.Ignore };
            root.AddChild(_marqueeRect);
        }

        private void UpdateCrosshairOverlay(bool visible)
        {
            if (_crosshairRoot == null) return;
            _crosshairRoot.Visible = visible; if (!visible) return;
            var gap = _camera?.FirstPersonAiming == true ? 3f : 6f;
            _crossTop.Position = new Vector2(-1f, -(gap + 7f)); _crossBottom.Position = new Vector2(-1f, gap);
            _crossLeft.Position = new Vector2(-(gap + 7f), -1f); _crossRight.Position = new Vector2(gap, -1f);
        }

        private void UpdateMarqueeVisual(Vector2 p0, Vector2 p1)
        {
            if (_marqueeRect == null) return;
            _marqueeRect.Visible = true; _marqueeRect.Position = new Vector2(MathF.Min(p0.X, p1.X), MathF.Min(p0.Y, p1.Y)); _marqueeRect.Size = new Vector2(MathF.Abs(p1.X - p0.X), MathF.Abs(p1.Y - p0.Y));
        }
        private static ColorRect AddPip(Control parent, float x, float y, float w, float h, Color col) { var r = new ColorRect { Position = new Vector2(x, y), Size = new Vector2(w, h), Color = col, MouseFilter = Control.MouseFilterEnum.Ignore }; parent.AddChild(r); return r; }
    }
}
