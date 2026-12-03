// GodotPlaytestController.cs — Implements IGodotGameplaySystem: owns Jolt physics + NavigationServer3D,
// wires PlaytestHost actions (melee, loot, base building with grounded ghost + nav carving),
// handles F1-F8 Crimson Containment UI panels, V camera toggle, and warm HTTP /ui-screen switching.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestController : IGodotGameplaySystem
    {
        private const float UiRefreshIntervalSec = 0.15f;
        private const float PlaytestPollIntervalSec = 0.50f;
        private const float BuildRayLength = 600f;

        private static readonly string[] BuildPieceIds = { "wall", "barricade", "floor", "watchtower" };
        private static readonly Vector3[] BuildPieceSizes =
            { new(3.2f, 2.4f, 0.45f), new(2.6f, 1.35f, 0.65f), new(3.2f, 0.25f, 3.2f), new(2.8f, 3.6f, 2.8f) };

        private readonly GodotPhysicsAndNavSystem _physicsNav = new();
        private readonly GodotPlaytestWorldRenderer _worldRenderer = new();
        private readonly GodotCrimsonUiController _crimsonUi = new();
        private readonly GodotBootFlowController _bootFlow = new();
        private readonly GodotAudioBridge _audio = new();
        private readonly GodotRtsCommandOverlay _rtsOverlay = new();
        private readonly GodotMountedDrivingController _driveCtrl = new();
        private readonly GodotCoopLobbyOverlay _coopLobby = new();
        private readonly GodotCombatFeedback3D _combatFeedback = new();
        private readonly GodotSquadFormationVisuals _squadVisuals = new();
        private readonly GodotRadioFeedWidget _radioFeed = new();
        private readonly GodotDiagnosticsAndHelpOverlay _diagHelp = new();
        private readonly GodotRedPenOverlay _redPen = new();
        private readonly GodotLootContainerPanel _lootPanel = new();
        private readonly GodotInteractableContextSystem _interactContext = new();
        private readonly GodotBlueprintBuildSystem _blueprintBuild = new();
        private readonly GodotBaseBuildPreviewGhost _buildGhost = new();

        private ZomberaMain _main; private LoadedWorldSimScene _scene; private GameSimWorldHost _simHost; private ZomberaCameraController _camera; private IGodotActorSystem _actors;
        private MeshInstance3D _ghostMesh; private BoxMesh _ghostBox; private StandardMaterial3D _ghostValidMat, _ghostInvalidMat;

        private PlaytestStateSnapshot _cachedPlaytest;
        private bool _buildModeActive, _followPlayerCamera, _ghostValid, _lastInVehicle, _lastMountedHorse, _cameraProfileBlendActive;
        private int _selectedPieceIdx = 1;
        private float _buildYawDeg, _uiAccum, _playtestAccum, _cameraProfileTargetDist = 14.42f, _cameraProfileSmoothSpeed = 8f;
        private Vector3 _ghostWorldPos; private Vector2 _lastFollowXZ;
        private string _lastActionToast = "WASD Move | Space Jump/Vault | [E] Context Interact | RMB Aim | P Pause | V Cam";

        public int JoltColliderCount => _physicsNav.JoltColliderCount;
        public double LastNavBakeMs => _physicsNav.LastNavBakeMs;
        public GodotPhysicsAndNavSystem PhysicsAndNav => _physicsNav;
        public GodotPlaytestWorldRenderer WorldRenderer => _worldRenderer;
        public GodotCrimsonUiController CrimsonUi => _crimsonUi;
        public GodotAudioBridge AudioBridge => _audio;
        public GodotRtsCommandOverlay RtsOverlay => _rtsOverlay;
        public GodotMountedDrivingController DriveController => _driveCtrl;
        public GodotNewWorldConfig WorldConfig => _bootFlow.WorldConfig;
        public GodotCombatFeedback3D CombatFeedback => _combatFeedback;
        public GodotSquadFormationVisuals SquadVisuals => _squadVisuals;
        public GodotDiagnosticsAndHelpOverlay DiagHelp => _diagHelp;
        public GodotRedPenOverlay RedPen => _redPen;
        public GodotLootContainerPanel LootPanel => _lootPanel;
        public GodotInteractableContextSystem InteractContext => _interactContext;
        public bool IsInteractContextMenuOpen => _interactContext.IsMenuOpen;
        public bool IsBuildModeActive => _buildModeActive;
        public bool IsFollowCameraActive => _followPlayerCamera;
        public bool IsMenuActive => _bootFlow.IsMenuActive;
        internal bool IsTacticalPaused => _crimsonUi.IsTacticalPaused;
        internal ZomberaMain HostMain => _main; internal ZomberaCameraController CameraCtrl => _camera; internal IGodotActorSystem ActorSys => _actors;
        internal PlaytestStateSnapshot CachedPlaytest => _cachedPlaytest; internal float PlayerFacingYawRad => _directVisualYaw; internal bool IsPlayerInCombatSwing => (_actors as GodotRealActorSystem)?.IsMeleeMotionActive == true;
        internal Vector2 GetInteractAnchorXZ() => ResolveActionAnchorXZ(); internal float SampleGroundYForInteract(float x, float z) => SampleWalkableGroundY(x, z);
        internal void SetInteractToast(string msg) => _lastActionToast = msg; internal void RefreshAfterLootChange() => _cachedPlaytest = TryFetchPlaytestState();

        public void SyncWorldRendererNow() { _cachedPlaytest = TryFetchPlaytestState(); _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene); }

        public void Initialize(Node3D parent, LoadedWorldSimScene scene, GameSimWorldHost simHost, ZomberaCameraController camera, IGodotActorSystem actors)
        {
            _scene = scene; _simHost = simHost; _camera = camera; _actors = actors;
            var initialXZ = camera != null ? camera.TargetXZ : Vector2.Zero;
            _physicsNav.Initialize(parent, scene, initialXZ); _worldRenderer.Initialize(parent);
            if (actors is GodotRealActorSystem realActors) _worldRenderer.SetSurfaceSampler(realActors.WalkableSurface);
            _worldRenderer.SetAnchorXZ(initialXZ); BuildGhostPreview(parent);
            _buildGhost.Initialize(parent, BuildPieceSizes[_selectedPieceIdx]);
            _blueprintBuild.Initialize(parent, SampleWalkableGroundY, msg => _lastActionToast = msg, OnBlueprintCompleted);
            _audio.Initialize(parent); _rtsOverlay.Initialize(parent); _crimsonUi.Initialize(parent); _bootFlow.Initialize(parent, _crimsonUi, _audio);
            _main = parent as ZomberaMain; var hideHud = _main?.HideHud == true;
            _combatFeedback.Initialize(parent, hideHud); _squadVisuals.Initialize(parent, hideHud);
            InitializeUnitBars(parent, hideHud); InitializeDirectControl(parent); InitializeWorldCollision();
            if (_camera != null) _camera.GroundYSampler = SampleCameraGroundY;
            _crimsonUi.BindOutbreakHeatmap(_main?.OutbreakHeatmap); _crimsonUi.BindLiveWorld(_main);
            _coopLobby.Initialize(parent, _main?.CoopSession, () => _main?.LastFrame);
            _radioFeed.Initialize(parent, _main?.WorldEvents); _diagHelp.Initialize(parent, _main);
            _redPen.Initialize(parent, _main, _audio, _main?.RedPenMode == true);
            _lootPanel.Initialize(parent, _main?.WorldLoot, _audio, t => _lastActionToast = t, () => _cachedPlaytest = TryFetchPlaytestState());
            _interactContext.Initialize(parent, this);
            _bootFlow.CoopLobbyRequested += () => _coopLobby.Open(); _bootFlow.DeployedIntoWorld += OnDeployedIntoWorld;
            WireUiEvents();
            _cachedPlaytest = TryFetchPlaytestState(); SyncActiveWeaponStateFromSnapshot(_cachedPlaytest);
            SyncCameraProfileFromMeta(_cachedPlaytest?.WorldMeta, false); _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene);
            if (GodotRuntimeOptions.Parse(OS.GetCmdlineUserArgs()).SmokeTest) GD.Print(GodotMountedDrivingController.RunHeadlessSelfTest().FormatSmokeLine());
        }

        public void HandleInput(InputEvent ev)
        {
            if (ev is InputEventKey { Keycode: Key.Q, Pressed: false } && _keyGuard) { SetLocalGuard(false, _mouseGuard); return; }
            if (ev is InputEventKey rpKey && _redPen.HandleKeyInput(rpKey)) { CancelTransientDirectInputs(); return; }
            if (_redPen.IsOpen) { CancelTransientDirectInputs(); return; }
            if (ev is InputEventKey key && key.Pressed && !key.Echo)
            {
                if (_diagHelp.HandleKey(key.Keycode)) { CancelTransientDirectInputs(); return; }
                if (key.Keycode == Key.F9) { _coopLobby.Toggle(); CancelTransientDirectInputs(); return; }
                if (_coopLobby.IsOpen) { if (key.Keycode == Key.Escape) _coopLobby.Close(); return; }
                if (_bootFlow.IsMenuActive) { if (key.Keycode == Key.Escape) _bootFlow.HandleEscapeKey(); return; }
                if (!InspectAdjacentStorey(key.Keycode)) HandleKeyPress(key.Keycode, key.ShiftPressed);
                return;
            }
            if (_bootFlow.IsMenuActive) return;
            if (!_buildModeActive) { if (_interactContext.HandleMouseInput(ev)) return; HandleDirectControlInput(ev); return; }

            if (ev is InputEventMouseMotion mm)
                UpdateBuildGhostFromScreenPos(mm.Position);
            else if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                UpdateBuildGhostFromScreenPos(mb.Position);
                TryPlaceBarricadeAtGhost();
            }
            else if (ev is InputEventMouseButton rmb && rmb.Pressed && rmb.ButtonIndex == MouseButton.Right)
            {
                UpdateBuildGhostFromScreenPos(rmb.Position);
                if (_blueprintBuild.CancelNearestBlueprint(_ghostWorldPos, out var cancelMsg)) _lastActionToast = cancelMsg;
            }
        }

        public void Update(GameSimFrame frame, float dt)
        {
            _bootFlow.Update(dt);
            CheckDirectoryContext();
            _coopLobby.Tick(dt);
            _redPen.Tick(dt);
            _diagHelp.Update(dt, _main?.IsQaHudHidden == true);
            var showRadio = !_bootFlow.IsMenuActive && !_coopLobby.IsOpen && !_diagHelp.IsControlsOpen && _crimsonUi.ActivePanelIndex < 0 && (_main == null || !_main.IsQaHudHidden);
            _radioFeed.Refresh(dt, showRadio);
            if (_bootFlow.IsMenuActive)
            {
                _blueprintBuild.ClearWorkEffects();
                _worldRenderer.ClearUtilityPresentation();
                ResetFootContacts();
                CancelTransientDirectInputs();
                ApplyPlayerRootVisibilityForMode(uiBlocked: true);
                UpdateCrosshairOverlay(false);
                _audio.Spatial3D?.UpdateEngine(false, false, Vector3.Zero, 0f, dt);
                _combatFeedback.SetHidden(true); _squadVisuals.SetHidden(true); _unitBars.SetHidden(true);
                _interactContext.SetHidden(); _lootPanel.UpdateProximity(Vector3.Zero, canShowPrompt: false);
                return;
            }

            if (_camera != null)
            {
                _interactContext.TickInteriorDoorAutoOpen(dt);
                UpdateDirectSurvivorControl(frame, dt);
                _physicsNav.UpdateStreaming(_camera.TargetXZ);
            }
            TickOnFootVehicleCollisionsAndDrivers(frame, dt);
            if (_buildModeActive) SyncGhostVisualTransform();
            SyncWorldRendererAnchor(frame);
            var anchorXZ = ResolveActionAnchorXZ();
            _main?.WorldEvents?.UpdateProximityPrompts(anchorXZ, showRadio);
            var anchorY = SampleWalkableGroundY(anchorXZ.X, anchorXZ.Y);
            if (_main?.IsSimulationPaused != true && !IsTacticalPaused)
                _blueprintBuild.Tick(dt, new Vector3(anchorXZ.X, anchorY, anchorXZ.Y), _bootFlow.WorldConfig);
            _lootPanel.UpdateProximity(new Vector3(anchorXZ.X, anchorY, anchorXZ.Y), showRadio && !_buildModeActive && !_driveCtrl.IsActive);
            _interactContext.Update(dt, showRadio && !_buildModeActive && !_driveCtrl.IsActive && !_lootPanel.IsOpen && !_redPen.IsOpen);
            var anchorYaw = _actors?.PlayerRoot != null ? _actors.PlayerRoot.Rotation.Y : (_camera != null ? _camera.YawRad + Mathf.Pi : 0f);
            _driveCtrl.SyncMountState(_cachedPlaytest?.WorldMeta, anchorXZ, anchorYaw, SampleWalkableGroundY(anchorXZ.X, anchorXZ.Y));
            if (_camera != null && _driveCtrl.IsActive) _camera.SuppressWasdPan = true;
            var allowDriveInput = !_buildModeActive && _crimsonUi.ActivePanelIndex < 0;
            _driveCtrl.UpdateInteractive(dt, allowDriveInput, _simHost, _scene?.Terrain, (_actors as GodotRealActorSystem)?.WalkableSurface, _camera, _audio);
            ApplyPlayerRootVisibilityForMode(IsDirectInputBlockedByUi());
            UpdateFootContacts(dt);
            _worldRenderer.ApplyDrivenPose(_driveCtrl);
            _worldRenderer.Update(dt, frame?.SimHours ?? 12f, _main?.IsSimulationPaused == true || IsTacticalPaused);
            _rtsOverlay.Update(dt);
            var hideOverlay = _main?.HideHud == true || _main?.IsQaHudHidden == true || _main?.IsHudVisible == false;
            _combatFeedback.SetHidden(hideOverlay);
            _combatFeedback.Update(dt);
            _squadVisuals.SyncGpsWaypointBeacon(_main?.Waypoints, SampleWalkableGroundY);
            _squadVisuals.Update(frame, _rtsOverlay.SelectedSquadIndex, SampleWalkableGroundY, hideOverlay, dt);
            UpdateUnitBars(frame, hideOverlay, dt);
            var soundPos = new Vector3(anchorXZ.X, SampleWalkableGroundY(anchorXZ.X, anchorXZ.Y) + 1.2f, anchorXZ.Y);
            _audio.Spatial3D?.UpdateWorldSoundscape(frame, soundPos, _main != null ? _main.CurrentWeather : WeatherPreset.Clear, _driveCtrl, dt);

            _playtestAccum += dt;
            if (_playtestAccum >= PlaytestPollIntervalSec)
            {
                _playtestAccum = 0f;
                _cachedPlaytest = TryFetchPlaytestState();
                SyncActiveWeaponStateFromSnapshot(_cachedPlaytest);
                SyncCameraProfileFromMeta(_cachedPlaytest?.WorldMeta, true);
                _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene);
            }

            _uiAccum += dt;
            if (_uiAccum >= UiRefreshIntervalSec)
            {
                _uiAccum = 0f;
                var speedTag = _driveCtrl.BuildHudSpeedTag();
                var hudToast = string.IsNullOrEmpty(speedTag) ? _lastActionToast : $"{speedTag} · {_lastActionToast}";
                _crimsonUi.Refresh(frame, _cachedPlaytest, _physicsNav, _buildModeActive, _followPlayerCamera, hudToast);
                SyncCameraModeButtonLabel();
            }
        }

        private void EnsurePlayingState()
        {
            if (_bootFlow.IsMenuActive) _bootFlow.EnterPlayingImmediate();
            _cachedPlaytest = TryFetchPlaytestState();
            SyncActiveWeaponStateFromSnapshot(_cachedPlaytest);
            SyncCameraProfileFromMeta(_cachedPlaytest?.WorldMeta, false);
            _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene);
        }

        private void HandleKeyPress(Key code, bool shiftHeld = false)
        {
            if (_lootPanel.HandleOpenKey(code)) return;
            if (_interactContext.HandleKey(code)) return;
            if (code >= Key.F1 && code <= Key.F8) { _crimsonUi.TogglePanel((int)(code - Key.F1)); CancelTransientDirectInputs(); return; }
            if (HandleSquadSelectionKey(code, shiftHeld)) return;
            if (code == Key.Key5) { SelectHotbarSlot(4); return; }

            switch (code)
            {
                case Key.B: ToggleBuildMode(); break;
                case Key.R: if (_buildModeActive) _buildYawDeg = (_buildYawDeg + 45f) % 360f; else ExecuteSimplePlaytestAction("combat.reload"); break;
                case Key.Tab: if (_buildModeActive) CycleBuildPiece(); break;
                case Key.Space: TryTriggerSpaceJumpOrVault(); break;
                case Key.P:
                case Key.Pause:
                    _lastActionToast = _crimsonUi.ToggleTacticalPause() ? "Tactical Pause (||) [P]" : "Tactical Resume (1x) [P]";
                    _audio.PlayCue("ui_click"); break;
                case Key.F:
                    if (_main?.WorldEvents?.TryClaimNearestSupplyDrop(ResolveActionAnchorXZ(), _audio, out var dropToast) == true)
                    { _lastActionToast = dropToast; _cachedPlaytest = TryFetchPlaytestState(); }
                    else ExecuteSimplePlaytestAction("inventory.loot"); break;
                case Key.Q: if (!IsDirectInputBlockedByUi() && OnFootForMelee) SetLocalGuard(true, _mouseGuard); break;
                case Key.G: if (!_buildModeActive) ExecuteSimplePlaytestAction("combat.dodge"); break;
                case Key.E: if (!_buildModeActive) HandleInteractOrVehicleKey(); break;
                case Key.M: if (!_buildModeActive) ExecuteSimplePlaytestAction("riding.mount"); break;
                case Key.K: if (!_buildModeActive) ExecuteSimplePlaytestAction("vehicle.repair"); break;
                case Key.L: if (_driveCtrl.IsActive) _lastActionToast = _driveCtrl.ToggleHeadlights(_audio) ? "Headlights: ON" : "Headlights: OFF"; break;
                case Key.H: if (!_buildModeActive) ExecuteSimplePlaytestAction("health.heal|bandage"); break;
                case Key.J: _radioFeed.Toggle(); break;
                case Key.V: ToggleCameraMode(); break;
                case Key.U: _lastActionToast = ToggleUnitBars(); break;
                case Key.T: _crimsonUi.ToggleTradePanel(); CancelTransientDirectInputs(); break;
                case Key.Escape:
                    if (_camera?.IsFirstPersonMouseCaptured == true) { CancelTransientDirectInputs(); _lastActionToast = "Cursor Released (LMB/RMB to resume 1ST Look, Esc again for Pause)"; }
                    else if (_buildModeActive) SetBuildMode(false);
                    else if (_crimsonUi.ActivePanelIndex >= 0) _crimsonUi.ClosePanel();
                    else _bootFlow.HandleEscapeKey(); break;
            }
        }

        private void WireUiEvents()
        {
            _crimsonUi.BuildModeToggled += ToggleBuildMode;
            _crimsonUi.CameraModeToggled += ToggleCameraMode;
            _crimsonUi.HotbarSlotSelected += idx => SelectHotbarSlot(idx);
            _crimsonUi.ActionRequested += ExecuteSimplePlaytestAction;
            _crimsonUi.PauseRequested += () => _bootFlow.OpenPauseMenu();
            _crimsonUi.TimeSpeedChanged += speed => _bootFlow.SetTimeSpeed(speed);
            _crimsonUi.BuildPieceSelected += idx =>
            {
                _selectedPieceIdx = Math.Clamp(idx, 0, BuildPieceIds.Length - 1);
                if (!_buildModeActive) SetBuildMode(true);
                else { UpdateGhostGeometrySize(); _lastActionToast = $"Build Piece: {BuildPieceIds[_selectedPieceIdx]}"; }
            };
        }

        private void ToggleBuildMode() => SetBuildMode(!_buildModeActive);

        private void SetBuildMode(bool active)
        {
            _buildModeActive = active;
            if (active) CancelTransientDirectInputs();
            if (_ghostMesh != null) _ghostMesh.Visible = false;
            _buildGhost.SetActive(active);
            if (active)
            {
                UpdateGhostGeometrySize();
                UpdateGhostDefaultAheadOfCamera();
                _lastActionToast = $"BLUEPRINT: {_blueprintBuild.FormatSelectedPieceIngredients(BuildPieceIds[_selectedPieceIdx])} (LMB Place · RMB Cancel · R Rotate · B Exit)";
            }
            else _lastActionToast = "Exited Build Mode";
        }

        private void CycleBuildPiece()
        {
            _selectedPieceIdx = (_selectedPieceIdx + 1) % BuildPieceIds.Length;
            UpdateGhostGeometrySize();
            _lastActionToast = $"BLUEPRINT: {_blueprintBuild.FormatSelectedPieceIngredients(BuildPieceIds[_selectedPieceIdx])}";
        }

        private void ToggleCameraMode() => CycleCameraControlMode();

        private bool SelectHotbarSlot(int slotIdx)
        {
            _crimsonUi.SelectHotbarSlot(slotIdx);
            var items = _cachedPlaytest?.Inventory?.Items;
            if (items == null || _simHost == null || slotIdx >= items.Count) return false;

            var item = items[slotIdx];
            if (item.CanEquip)
            {
                DispatchPlaytest("equip_weapon", Args(("instanceId", item.InstanceId), ("itemId", item.ItemId)));
                SyncActiveWeaponStateFromSnapshot(_cachedPlaytest);
                return true;
            }
            if (item.CanConsume)
            {
                DispatchPlaytest("needs.consume", new Dictionary<string, JsonElement> { ["itemId"] = JsonSerializer.SerializeToElement(item.ItemId) });
                return true;
            }
            return false;
        }

        private void ExecuteSimplePlaytestAction(string actionSpec)
        {
            if (string.IsNullOrWhiteSpace(actionSpec)) return;
            var sep = actionSpec.IndexOf('|');
            var action = (sep >= 0 ? actionSpec.Substring(0, sep) : actionSpec).Trim();
            var arg = sep >= 0 ? actionSpec.Substring(sep + 1).Trim() : "";
            if (string.IsNullOrEmpty(action)) return;
            if (action is "vehicle.enter" or "vehicle_toggle")
            {
                if (!_driveCtrl.IsActive) { TryEnterNearestVehicleAndSync(); return; }
                if (_main?.VehiclePhysics?.State is { } vp) _driveCtrl.SyncActiveVehiclePoseToRegistry(vp.Maintenance.Fuel, vp.Kinematics.Health);
            }
            DispatchPlaytest(action, BuildTypedActionArgs(action, arg));
        }

        private void HandleInteractOrVehicleKey()
        {
            if (_driveCtrl.IsActive) { ExecuteSimplePlaytestAction("vehicle.enter"); ApplyPlayerRootVisibilityForMode(IsDirectInputBlockedByUi()); return; }
            if (TryCutPointedGrass()) return;
            if (_interactContext.TryOpenMenuAtInteractKey()) return;
            TryEnterNearestVehicleAndSync();
        }

        private bool TryCutPointedGrass()
        {
            var view = _main.GetViewport();
            var camera = view.GetCamera3D();
            var clump = _main.GetTree().GetFirstNodeInGroup("cuttable_grass");
            if (camera == null) return false;
            var anchor = ResolveActionAnchorXZ();
            var actor = new Vector3(anchor.X, SampleWalkableGroundY(anchor.X, anchor.Y), anchor.Y);
            var screen = view.GetMousePosition();
            if (!(clump?.Call("cut_at_pointer", camera, screen, actor).AsBool() ?? false) &&
                _main.TerrainGrass?.TryCutWaysideGrass(camera, screen, actor) != true) return false;
            SetInteractToast("Grass cut");
            return true;
        }

        private void TryEnterNearestVehicleAndSync()
        {
            var axz = ResolveActionAnchorXZ(); var gy = SampleWalkableGroundY(axz.X, axz.Y);
            var res = _driveCtrl.TryEnterNearestVehicle(axz, gy, 4.5f, _main?.LastFrame?.Cars, _main?.AutonomousTraffic?.Agents, (_actors as GodotRealActorSystem)?.WalkableSurface, _main, _worldRenderer.VisualRoot, _audio, _combatFeedback, _scene?.Terrain);
            FinalizeVehicleEntryOutcome(in res, axz, gy);
        }

        internal void EnterSpecificVehicleFromContext(in VehicleEnterCandidate cand)
        {
            var axz = ResolveActionAnchorXZ(); var gy = SampleWalkableGroundY(axz.X, axz.Y);
            var res = _driveCtrl.CommitVehicleEntry(in cand, _main?.LastFrame?.Cars, _main?.AutonomousTraffic?.Agents, _main, _worldRenderer.VisualRoot, _audio, _combatFeedback, _scene?.Terrain, (_actors as GodotRealActorSystem)?.WalkableSurface);
            FinalizeVehicleEntryOutcome(in res, axz, gy);
        }

        private void FinalizeVehicleEntryOutcome(in VehicleEnterOutcome res, Vector2 axz, float gy)
        {
            if (!res.Entered) { _lastActionToast = res.Toast; return; }
            _worldRenderer.PrepareEnterVehicleVisual(_driveCtrl); DispatchPlaytest("vehicle.enter", null);
            _driveCtrl.SyncMountState(_cachedPlaytest?.WorldMeta, axz, _directVisualYaw, gy); _worldRenderer.ApplyDrivenPose(_driveCtrl);
            _lastActionToast = res.Toast; _crimsonUi.Refresh(_main?.LastFrame, _cachedPlaytest, _physicsNav, _buildModeActive, _followPlayerCamera, _lastActionToast);
            ApplyPlayerRootVisibilityForMode(IsDirectInputBlockedByUi());
        }

        internal bool TryGetDesiredMoveDirXZ(out Vector2 moveDirXZ)
        {
            moveDirXZ = Vector2.Zero;
            if (_driveCtrl.IsActive || IsDirectInputBlockedByUi() || _camera == null || !IsDirectControlActive) return false;
            Vector2 fwd = _camera.ForwardXZ, right = _camera.RightXZ, mv = Vector2.Zero;
            if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) mv += fwd;
            if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) mv -= fwd;
            if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) mv += right;
            if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) mv -= right;
            if (mv.LengthSquared() <= 0.001f && _directMoveTargetXZ.HasValue) mv = _directMoveTargetXZ.Value - _directPosXZ;
            if (mv.LengthSquared() <= 0.001f) return false;
            moveDirXZ = mv.Normalized(); return true;
        }

        internal void ApplyWindowClimbPose(Vector2 xz, float liftY, bool commitSimTeleport)
        {
            _directPosXZ = xz; _directMoveTargetXZ = null; _directPoseInitialized = true;
            var y = SampleWalkableGroundY(xz.X, xz.Y) + liftY;
            if (_actors?.PlayerRoot != null) _actors.PlayerRoot.GlobalPosition = new Vector3(xz.X, y, xz.Y);
            if (_main?.LastFrame?.Player is { } pl) { pl.X = xz.X; pl.Y = y; pl.Z = xz.Y; }
            if (commitSimTeleport) _simHost?.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = xz.X, FocusZ = xz.Y, TeleportPlayerX = xz.X, TeleportPlayerZ = xz.Y });
        }

        private float ResolveInteriorFloorY(float x, float z, float baseY) =>
            (_main?.Subsystems?.InteriorSystem as GodotInteriorDresser)?.TryGetActiveInteriorFloorY(x, z, out var intFloorY) == true ? MathF.Max(baseY, intFloorY) : baseY;

        private void TickOnFootVehicleCollisionsAndDrivers(GameSimFrame frame, float dt)
        {
            if (!_driveCtrl.TickWorldOnFootVehiclesAndDrivers(frame, dt, _directPoseInitialized, ref _directPosXZ, _playerJumpOffsetY, _scene, _main, _actors, _camera, _simHost, _combatFeedback, _audio, ref _cachedPlaytest, out var rep)) return;
            if (_camera?.ControlMode == GodotCameraControlMode.FirstPerson) UpdateFollowCameraTransform(frame, dt, GodotCameraControlMode.FirstPerson);
            if (!rep.HitByMovingCar) return;
            _directMoveTargetXZ = null; _lastActionToast = rep.Toast;
            _crimsonUi.Refresh(frame, _cachedPlaytest, _physicsNav, _buildModeActive, _followPlayerCamera, _lastActionToast);
        }

        private static Dictionary<string, JsonElement> BuildTypedActionArgs(string action, string arg) => action switch
        {
            "inventory.equip" => long.TryParse(arg, out var eqId) ? Args(("instanceId", eqId)) : Args(("itemId", arg)),
            "inventory.drop" => Args(("instanceId", long.TryParse(arg, out var drId) ? drId : 0L), ("qty", 1)),
            "inventory.loot" => Args(("instanceId", long.TryParse(arg, out var ltId) ? ltId : 0L)),
            "needs.consume" => Args(("itemId", arg)),
            "craft.station" => Args(("station", arg)),
            "craft.execute" => Args(("recipeId", arg), ("autoGrant", false)),
            "power.add" => Args(("kind", string.IsNullOrEmpty(arg) ? "generator" : arg)),
            "power.toggle" => Args(("nodeId", arg)),
            "farm.plant" => Args(("cropId", string.IsNullOrEmpty(arg) ? "potato" : arg)),
            "economy.buy" or "economy.sell" => Args(("itemId", arg), ("qty", 1)),
            "meta.faction" => Args(("faction", string.IsNullOrEmpty(arg) ? "Ironhaven" : arg), ("delta", 5f)),
            "wanted.commit" => Args(("crime", string.IsNullOrEmpty(arg) ? "Assault" : arg)),
            "health.heal" => Args(("kind", string.IsNullOrEmpty(arg) ? "bandage" : arg), ("part", "LeftArm")),
            "health.damage" => Args(("damage", float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 18f), ("part", "LeftArm"), ("kind", "ZombieBite")),
            "craft_item" => Args(("recipeId", string.IsNullOrEmpty(arg) ? "med_bandage" : arg), ("autoGrant", true)),
            "equip_weapon" => string.IsNullOrEmpty(arg) ? null : Args(("itemId", arg)),
            "save_and_reload" => string.IsNullOrEmpty(arg) ? null : Args(("slot", arg)),
            "place_wall" => string.IsNullOrEmpty(arg) ? null : Args(("pieceId", arg)),
            _ => null
        };

        private static Dictionary<string, JsonElement> Args(params (string Key, object Val)[] pairs)
        {
            var dict = new Dictionary<string, JsonElement>(pairs.Length);
            for (var i = 0; i < pairs.Length; i++) dict[pairs[i].Key] = JsonSerializer.SerializeToElement(pairs[i].Val);
            return dict;
        }

        private void DispatchPlaytest(string action, Dictionary<string, JsonElement> args)
        {
            if (!string.IsNullOrEmpty(action) && action.StartsWith("combat", StringComparison.OrdinalIgnoreCase)) _interactContext.CancelAreaLootIfCombat();
            if (_simHost == null) { _lastActionToast = $"SimHost unavailable for {action}"; return; }
            try { ExecuteBridgePlaytestAction(new PlaytestActionRequest { Action = action, Args = args ?? new Dictionary<string, JsonElement>() }); }
            catch (Exception ex) { _lastActionToast = $"Action {action} failed: {ex.Message}"; }
        }

        private void SyncWorldRendererAnchor(GameSimFrame frame)
        {
            if (_actors?.PlayerRoot != null) { var p = _actors.PlayerRoot.GlobalPosition; _worldRenderer.SetAnchorPose(new Vector2(p.X, p.Z), _actors.PlayerRoot.Rotation.Y); }
            else if (frame?.Player != null) _worldRenderer.SetAnchorPose(new Vector2(frame.Player.X, frame.Player.Z), -frame.Player.Yaw);
            else if (_camera != null) _worldRenderer.SetAnchorPose(_camera.TargetXZ, _camera.YawRad + Mathf.Pi);
        }

        private void SyncCameraProfileFromMeta(PlaytestWorldMetaSnapshot meta, bool triggerBlend)
        {
            if (meta == null) return;
            var changed = meta.InVehicle != _lastInVehicle || meta.MountedHorse != _lastMountedHorse;
            _lastInVehicle = meta.InVehicle; _lastMountedHorse = meta.MountedHorse;
            if (triggerBlend && changed) ArmCameraProfileBlend(meta);
        }

        private void ArmCameraProfileBlend(PlaytestWorldMetaSnapshot meta)
        {
            _cameraProfileTargetDist = Math.Clamp(meta.CameraProfileDistance, 10f, 42f);
            _cameraProfileSmoothSpeed = Math.Clamp(meta.CameraProfileSmoothSpeed, 2f, 20f);
            _cameraProfileBlendActive = true;
        }

        private PlaytestStateSnapshot TryFetchPlaytestState()
        {
            if (_simHost == null) return null;
            try { return _simHost.GetPlaytestState(); } catch { return _cachedPlaytest; }
        }
    }
}
