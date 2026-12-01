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

        private ZomberaMain _main;
        private LoadedWorldSimScene _scene;
        private GameSimWorldHost _simHost;
        private ZomberaCameraController _camera;
        private IGodotActorSystem _actors;

        private MeshInstance3D _ghostMesh;
        private BoxMesh _ghostBox;
        private StandardMaterial3D _ghostValidMat, _ghostInvalidMat;

        private PlaytestStateSnapshot _cachedPlaytest;
        private bool _buildModeActive, _followPlayerCamera, _ghostValid;
        private bool _lastInVehicle, _lastMountedHorse, _cameraProfileBlendActive;
        private int _selectedPieceIdx = 1;
        private float _buildYawDeg, _uiAccum, _playtestAccum;
        private float _cameraProfileTargetDist = 14.42f, _cameraProfileSmoothSpeed = 8f;
        private Vector3 _ghostWorldPos;
        private Vector2 _lastFollowXZ;
        private string _lastActionToast = "F1-F8 Panels | B Build | Space Melee | E Veh | M Mount | K Repair | V Cam";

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
        public bool IsBuildModeActive => _buildModeActive;
        public bool IsFollowCameraActive => _followPlayerCamera;
        public bool IsMenuActive => _bootFlow.IsMenuActive;

        public void SyncWorldRendererNow() { _cachedPlaytest = TryFetchPlaytestState(); _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene); }

        public void Initialize(
            Node3D parent, LoadedWorldSimScene scene, GameSimWorldHost simHost,
            ZomberaCameraController camera, IGodotActorSystem actors)
        {
            _scene = scene;
            _simHost = simHost;
            _camera = camera;
            _actors = actors;

            var initialXZ = camera != null ? camera.TargetXZ : Vector2.Zero;
            _physicsNav.Initialize(parent, scene, initialXZ);
            _worldRenderer.Initialize(parent);
            if (actors is GodotRealActorSystem realActors)
                _worldRenderer.SetSurfaceSampler(realActors.WalkableSurface);
            _worldRenderer.SetAnchorXZ(initialXZ);
            BuildGhostPreview(parent);
            _audio.Initialize(parent);
            _rtsOverlay.Initialize(parent);
            _crimsonUi.Initialize(parent);
            _bootFlow.Initialize(parent, _crimsonUi, _audio);
            _main = parent as ZomberaMain;
            var hideHud = _main?.HideHud == true;
            _combatFeedback.Initialize(parent, hideHud);
            _squadVisuals.Initialize(parent, hideHud);
            InitializeUnitBars(parent, hideHud);
            _crimsonUi.BindOutbreakHeatmap(_main?.OutbreakHeatmap);
            _crimsonUi.BindLiveWorld(_main);
            _coopLobby.Initialize(parent, _main?.CoopSession, () => _main?.LastFrame);
            _radioFeed.Initialize(parent, _main?.WorldEvents);
            _diagHelp.Initialize(parent, _main);
            _redPen.Initialize(parent, _main, _audio, _main?.RedPenMode == true);
            _lootPanel.Initialize(parent, _main?.WorldLoot, _audio, t => _lastActionToast = t, () => _cachedPlaytest = TryFetchPlaytestState());
            _bootFlow.CoopLobbyRequested += () => _coopLobby.Open();
            WireUiEvents();
            _cachedPlaytest = TryFetchPlaytestState();
            SyncCameraProfileFromMeta(_cachedPlaytest?.WorldMeta, false);
            _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene);
        }

        public void HandleInput(InputEvent ev)
        {
            if (ev is InputEventKey rpKey && _redPen.HandleKeyInput(rpKey)) return;
            if (_redPen.IsOpen) return;
            if (ev is InputEventKey key && key.Pressed && !key.Echo)
            {
                if (_diagHelp.HandleKey(key.Keycode)) return;
                if (key.Keycode == Key.F9) { _coopLobby.Toggle(); return; }
                if (_coopLobby.IsOpen) { if (key.Keycode == Key.Escape) _coopLobby.Close(); return; }
                if (_bootFlow.IsMenuActive)
                {
                    if (key.Keycode == Key.Escape) _bootFlow.HandleEscapeKey();
                    return;
                }
                HandleKeyPress(key.Keycode);
                return;
            }

            if (_bootFlow.IsMenuActive) return;

            if (!_buildModeActive)
            {
                if (_crimsonUi.ActivePanelIndex < 0 && _rtsOverlay.TryHandleRightClick(ev, _camera, _physicsNav, SampleWalkableGroundY, out var hitPos))
                {
                    _rtsOverlay.IssueMoveOrder(hitPos, "MoveTo", _rtsOverlay.SelectedSquadIndex, _simHost, _audio);
                    _squadVisuals.NotifyWaypointPulse(hitPos, isAttack: false);
                    _lastActionToast = $"RTS Move Squad [{_rtsOverlay.SelectedSquadIndex + 1}] -> ({hitPos.X:F0}, {hitPos.Z:F0})";
                    return;
                }
                if (ev is InputEventMouseButton lmb && lmb.Pressed && lmb.ButtonIndex == MouseButton.Left && _crimsonUi.ActivePanelIndex < 0)
                    ExecuteSimplePlaytestAction(_cachedPlaytest?.Combat?.IsMelee == false ? "combat.fire" : "combat.melee");
                return;
            }

            if (ev is InputEventMouseMotion mm)
                UpdateBuildGhostFromScreenPos(mm.Position);
            else if (ev is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                UpdateBuildGhostFromScreenPos(mb.Position);
                TryPlaceBarricadeAtGhost();
            }
        }

        public void Update(GameSimFrame frame, float dt)
        {
            _bootFlow.Update(dt);
            _coopLobby.Tick(dt);
            _redPen.Tick(dt);
            _diagHelp.Update(dt, _main?.IsQaHudHidden == true);
            var showRadio = !_bootFlow.IsMenuActive && !_coopLobby.IsOpen && !_diagHelp.IsControlsOpen && _crimsonUi.ActivePanelIndex < 0 && (_main == null || !_main.IsQaHudHidden);
            _radioFeed.Refresh(dt, showRadio);
            if (_bootFlow.IsMenuActive)
            {
                _audio.Spatial3D?.UpdateEngine(false, false, Vector3.Zero, 0f, dt);
                _combatFeedback.SetHidden(true);
                _squadVisuals.SetHidden(true);
                _unitBars.SetHidden(true);
                return;
            }

            if (_camera != null)
            {
                UpdateFollowCamera(frame, dt);
                _physicsNav.UpdateStreaming(_camera.TargetXZ);
            }
            if (_buildModeActive) SyncGhostVisualTransform();
            SyncWorldRendererAnchor(frame);
            var anchorXZ = ResolveActionAnchorXZ();
            _main?.WorldEvents?.UpdateProximityPrompts(anchorXZ, showRadio);
            var anchorY = SampleWalkableGroundY(anchorXZ.X, anchorXZ.Y);
            _lootPanel.UpdateProximity(new Vector3(anchorXZ.X, anchorY, anchorXZ.Y), showRadio && !_buildModeActive && !_driveCtrl.IsActive);
            var anchorYaw = _actors?.PlayerRoot != null ? _actors.PlayerRoot.Rotation.Y : (_camera != null ? _camera.YawRad + Mathf.Pi : 0f);
            _driveCtrl.SyncMountState(_cachedPlaytest?.WorldMeta, anchorXZ, anchorYaw, SampleWalkableGroundY(anchorXZ.X, anchorXZ.Y));
            if (_camera != null) _camera.SuppressWasdPan = _driveCtrl.IsActive;
            var allowDriveInput = !_buildModeActive && _crimsonUi.ActivePanelIndex < 0;
            _driveCtrl.UpdateInteractive(dt, allowDriveInput, _simHost, _scene?.Terrain, (_actors as GodotRealActorSystem)?.WalkableSurface, _camera, _audio);
            _worldRenderer.ApplyDrivenPose(_driveCtrl);
            _worldRenderer.Update(dt);
            _rtsOverlay.Update(dt);
            var hideOverlay = _main?.HideHud == true;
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
            }
        }

        private void EnsurePlayingState()
        {
            if (_bootFlow.IsMenuActive)
                _bootFlow.EnterPlayingImmediate();
            _cachedPlaytest = TryFetchPlaytestState();
            SyncCameraProfileFromMeta(_cachedPlaytest?.WorldMeta, false);
            _worldRenderer.SyncFromSnapshot(_cachedPlaytest, _scene);
        }

        private void HandleKeyPress(Key code)
        {
            if (_lootPanel.HandleOpenKey(code)) return;
            if (code >= Key.F1 && code <= Key.F8) { _crimsonUi.TogglePanel((int)(code - Key.F1)); return; }
            if (code >= Key.Key1 && code <= Key.Key4)
            {
                var idx = (int)(code - Key.Key1);
                _lastActionToast = _rtsOverlay.SelectSquadMember(idx, _crimsonUi, _audio);
                _squadVisuals.NotifySquadSelected(idx);
                SelectHotbarSlot(idx);
                return;
            }
            if (code == Key.Key5) { SelectHotbarSlot(4); return; }

            switch (code)
            {
                case Key.B: ToggleBuildMode(); break;
                case Key.R:
                    if (_buildModeActive) _buildYawDeg = (_buildYawDeg + 45f) % 360f;
                    else ExecuteSimplePlaytestAction("combat.reload");
                    break;
                case Key.Tab: if (_buildModeActive) CycleBuildPiece(); break;
                case Key.Space:
                {
                    var paused = _crimsonUi.ToggleTacticalPause();
                    _audio.PlayCue("ui_click");
                    _lastActionToast = paused ? "Tactical Pause (||)" : "Tactical Resume (1x)";
                    break;
                }
                case Key.F:
                    if (_main?.WorldEvents?.TryClaimNearestSupplyDrop(ResolveActionAnchorXZ(), _audio, out var dropToast) == true)
                    {
                        _lastActionToast = dropToast;
                        _cachedPlaytest = TryFetchPlaytestState();
                    }
                    else ExecuteSimplePlaytestAction("inventory.loot");
                    break;
                case Key.Q: if (!_buildModeActive) ExecuteSimplePlaytestAction("combat.block"); break;
                case Key.G: if (!_buildModeActive) ExecuteSimplePlaytestAction("combat.dodge"); break;
                case Key.E:
                    if (!_buildModeActive)
                    {
                        var axz = ResolveActionAnchorXZ();
                        var p3 = new Vector3(axz.X, SampleWalkableGroundY(axz.X, axz.Y), axz.Y);
                        if (!_driveCtrl.IsActive && _lootPanel.TryOpenNearest(p3)) break;
                        ExecuteSimplePlaytestAction("vehicle.enter");
                    }
                    break;
                case Key.M: if (!_buildModeActive) ExecuteSimplePlaytestAction("riding.mount"); break;
                case Key.K: if (!_buildModeActive) ExecuteSimplePlaytestAction("vehicle.repair"); break;
                case Key.L:
                    if (_driveCtrl.IsActive)
                        _lastActionToast = _driveCtrl.ToggleHeadlights(_audio) ? "Headlights: ON" : "Headlights: OFF";
                    break;
                case Key.H: if (!_buildModeActive) ExecuteSimplePlaytestAction("health.heal|bandage"); break;
                case Key.J: _radioFeed.Toggle(); break;
                case Key.V: ToggleCameraMode(); break;
                case Key.U: _lastActionToast = ToggleUnitBars(); break;
                case Key.T: _crimsonUi.ToggleTradePanel(); break;
                case Key.Escape:
                    if (_buildModeActive) SetBuildMode(false);
                    else if (_crimsonUi.ActivePanelIndex >= 0) _crimsonUi.ClosePanel();
                    else _bootFlow.HandleEscapeKey();
                    break;
            }
        }

        private void WireUiEvents()
        {
            _crimsonUi.BuildModeToggled += ToggleBuildMode;
            _crimsonUi.CameraModeToggled += ToggleCameraMode;
            _crimsonUi.HotbarSlotSelected += SelectHotbarSlot;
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
            if (_ghostMesh != null) _ghostMesh.Visible = active;
            if (active)
            {
                UpdateGhostGeometrySize();
                UpdateGhostDefaultAheadOfCamera();
                _lastActionToast = $"BUILD MODE: {BuildPieceIds[_selectedPieceIdx]} (LMB Place, R Rotate, Tab Cycle, B Exit)";
            }
            else _lastActionToast = "Exited Build Mode";
        }

        private void CycleBuildPiece()
        {
            _selectedPieceIdx = (_selectedPieceIdx + 1) % BuildPieceIds.Length;
            UpdateGhostGeometrySize();
            _lastActionToast = $"Build Piece: {BuildPieceIds[_selectedPieceIdx]}";
        }

        private void ToggleCameraMode()
        {
            _followPlayerCamera = !_followPlayerCamera;
            if (_followPlayerCamera && _cachedPlaytest?.WorldMeta is { } meta && (meta.InVehicle || meta.MountedHorse))
                ArmCameraProfileBlend(meta);
            _lastActionToast = _followPlayerCamera ? "Camera: Follow Player" : "Camera: Tactical RTS";
        }

        private void SelectHotbarSlot(int slotIdx)
        {
            _crimsonUi.SelectHotbarSlot(slotIdx);
            var items = _cachedPlaytest?.Inventory?.Items;
            if (items == null || _simHost == null || slotIdx >= items.Count) return;

            var item = items[slotIdx];
            if (item.CanEquip)
                DispatchPlaytest("inventory.equip", new Dictionary<string, JsonElement> { ["instanceId"] = JsonSerializer.SerializeToElement(item.InstanceId) });
            else if (item.CanConsume)
                DispatchPlaytest("needs.consume", new Dictionary<string, JsonElement> { ["itemId"] = JsonSerializer.SerializeToElement(item.ItemId) });
        }

        private void ExecuteSimplePlaytestAction(string actionSpec)
        {
            if (string.IsNullOrWhiteSpace(actionSpec)) return;
            var sep = actionSpec.IndexOf('|');
            var action = (sep >= 0 ? actionSpec.Substring(0, sep) : actionSpec).Trim();
            var arg = sep >= 0 ? actionSpec.Substring(sep + 1).Trim() : "";
            if (string.IsNullOrEmpty(action)) return;
            DispatchPlaytest(action, BuildTypedActionArgs(action, arg));
        }

        private static Dictionary<string, JsonElement> BuildTypedActionArgs(string action, string arg)
        {
            return action switch
            {
                "inventory.equip" => long.TryParse(arg, out var eqId)
                    ? Args(("instanceId", eqId)) : Args(("itemId", arg)),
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
                "health.damage" => Args(
                    ("damage", float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 18f),
                    ("part", "LeftArm"), ("kind", "ZombieBite")),
                "craft_item" => Args(("recipeId", string.IsNullOrEmpty(arg) ? "med_bandage" : arg), ("autoGrant", true)),
                "equip_weapon" => string.IsNullOrEmpty(arg) ? null : Args(("itemId", arg)),
                "save_and_reload" => string.IsNullOrEmpty(arg) ? null : Args(("slot", arg)),
                "place_wall" => string.IsNullOrEmpty(arg) ? null : Args(("pieceId", arg)),
                "loot_container" or "extinguish_fire" or "combat_attack" or "vehicle_toggle"
                    or "npc_talk" or "trade_buy_sell" or "wanted_escalate_clear" or "squad_order_formation"
                    or "combat.fire" or "combat.reload" or "combat.block" or "combat.dodge"
                    or "vehicle.enter" or "vehicle.repair" or "riding.mount" => null,
                _ => null
            };
        }

        private static Dictionary<string, JsonElement> Args(params (string Key, object Val)[] pairs)
        {
            var dict = new Dictionary<string, JsonElement>(pairs.Length);
            for (var i = 0; i < pairs.Length; i++)
                dict[pairs[i].Key] = JsonSerializer.SerializeToElement(pairs[i].Val);
            return dict;
        }

        private void DispatchPlaytest(string action, Dictionary<string, JsonElement> args)
        {
            if (_simHost == null) { _lastActionToast = $"SimHost unavailable for {action}"; return; }
            try
            {
                ExecuteBridgePlaytestAction(new PlaytestActionRequest { Action = action, Args = args ?? new Dictionary<string, JsonElement>() });
            }
            catch (Exception ex) { _lastActionToast = $"Action {action} failed: {ex.Message}"; }
        }

        private void SyncWorldRendererAnchor(GameSimFrame frame)
        {
            if (_actors?.PlayerRoot != null)
            {
                var p = _actors.PlayerRoot.GlobalPosition;
                _worldRenderer.SetAnchorPose(new Vector2(p.X, p.Z), _actors.PlayerRoot.Rotation.Y);
            }
            else if (frame?.Player != null)
                _worldRenderer.SetAnchorPose(new Vector2(frame.Player.X, frame.Player.Z), -frame.Player.Yaw);
            else if (_camera != null)
                _worldRenderer.SetAnchorPose(_camera.TargetXZ, _camera.YawRad + Mathf.Pi);
        }

        private void SyncCameraProfileFromMeta(PlaytestWorldMetaSnapshot meta, bool triggerBlend)
        {
            if (meta == null) return;
            var changed = meta.InVehicle != _lastInVehicle || meta.MountedHorse != _lastMountedHorse;
            _lastInVehicle = meta.InVehicle;
            _lastMountedHorse = meta.MountedHorse;
            if (triggerBlend && changed) ArmCameraProfileBlend(meta);
        }

        private void ArmCameraProfileBlend(PlaytestWorldMetaSnapshot meta)
        {
            _cameraProfileTargetDist = Math.Clamp(meta.CameraProfileDistance, 10f, 42f);
            _cameraProfileSmoothSpeed = Math.Clamp(meta.CameraProfileSmoothSpeed, 2f, 20f);
            _cameraProfileBlendActive = true;
        }

        private void UpdateFollowCamera(GameSimFrame frame, float dt)
        {
            if (!_followPlayerCamera || _camera == null) return;
            Vector2 targetXZ;
            if (_actors?.PlayerRoot != null)
            {
                var p = _actors.PlayerRoot.GlobalPosition;
                targetXZ = new Vector2(p.X, p.Z);
            }
            else if (frame?.Player != null)
                targetXZ = new Vector2(frame.Player.X, frame.Player.Z);
            else targetXZ = _camera.TargetXZ;

            var dist = _camera.Distance;
            var distChanged = false;
            if (_cameraProfileBlendActive)
            {
                var blend = 1f - MathF.Exp(-_cameraProfileSmoothSpeed * Math.Clamp(dt, 0.001f, 0.1f));
                dist = Mathf.Lerp(dist, _cameraProfileTargetDist, blend);
                if (MathF.Abs(dist - _cameraProfileTargetDist) < 0.05f)
                {
                    dist = _cameraProfileTargetDist;
                    _cameraProfileBlendActive = false;
                }
                distChanged = true;
            }

            if (!distChanged && (targetXZ - _lastFollowXZ).LengthSquared() < 0.0025f) return;
            _lastFollowXZ = targetXZ;
            _camera.JumpTo(targetXZ, Mathf.Clamp(dist, 10f, 42f));
        }

        private PlaytestStateSnapshot TryFetchPlaytestState()
        {
            if (_simHost == null) return null;
            try { return _simHost.GetPlaytestState(); }
            catch { return _cachedPlaytest; }
        }
    }
}
