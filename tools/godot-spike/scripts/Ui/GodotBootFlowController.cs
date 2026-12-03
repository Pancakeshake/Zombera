// GodotBootFlowController.cs — Milestone G7 full Crimson Containment game boot state machine:
// MainMenu <-> 3-Step New World (01 Scenario -> 02 Seed Map -> 03 Live 3D Character Creator)
// -> LoadingWorld -> Playing <-> Esc Pause / Save-Load / 6-Tab Settings.
// Keeps CLI benchmarks (--smoke-test / --shots-dir / --screenshot) direct-to-world while
// supporting --ui-screen <name> for deterministic real-GPU visual QA of every G7 screen.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotBootFlowController
    {
        private static readonly Vector2I[] Resolutions =
            { new(1280, 720), new(1600, 900), new(1920, 1080), new(2560, 1440) };

        private readonly GodotNewWorldConfig _worldConfig = new();
        private readonly GodotSettingsState _settings = new();

        private ZomberaMain _host;
        private GodotCrimsonUiController _hud;
        private GodotAudioBridge _audio;
        private CanvasLayer _menuLayer;
        private Control _menuRoot;

        private GodotMainMenuView _mainMenu;
        private GodotPauseAndLoadView _pauseAndLoad;
        private GodotSettingsView _settingsView;
        private GodotScenarioPickerView _scenarioView;
        private GodotSeedPickerView _seedView;
        private GodotCharacterCreatorView _creatorView;

        private GodotGameScreen _screen = GodotGameScreen.Playing;
        private GodotGameScreen _settingsReturn = GodotGameScreen.MainMenu;
        private bool _loadReturnToPause;
        private static readonly (string Key, string File)[] UiSweepPlan =
        {
            ("main", "01-main-menu.png"),
            ("scenario", "02-scenario-picker.png"),
            ("seed", "03-seed-world-map.png"),
            ("creator", "04-character-creator-3d.png"),
            ("settings", "05-settings-6tab.png"),
            ("pause", "06-pause-safehouse.png"),
            ("hud", "07-gameplay-flush-hud.png"),
            ("f1", "08-panel-f1-squad.png"),
            ("f4", "09-panel-f4-world-map.png")
        };

        private float _loadingClock;
        private bool _isLoading;
        private bool _syncedDebugHud;
        private string _uiSweepDir;
        private int _uiSweepIdx = -1;
        private int _uiSweepFrames;
        private ulong _uiSweepStartMsec;
        private string _activeSeedId = "seed-1";
        private string _repoRoot = @"A:\Zombera";
        private Vector2? _pendingLoadedFocusXZ, _pendingDeployedSpawnXZ;
        private GodotTacticalSaveState _pendingLoadedTactical;

        public GodotGameScreen CurrentScreen => _screen;
        public bool IsMenuActive => _screen != GodotGameScreen.Playing;
        public GodotNewWorldConfig WorldConfig => _worldConfig;
        public GodotSettingsState Settings => _settings;
        public event Action CoopLobbyRequested;
        public event Action<Vector2> DeployedIntoWorld;

        public void Initialize(Node3D parent, GodotCrimsonUiController hud, GodotAudioBridge audio = null)
        {
            _host = parent as ZomberaMain;
            _hud = hud;
            _audio = audio;
            _settings.Fullscreen = parent.GetWindow().Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen;
            _repoRoot = _host?.AssetPaths?.RepoRoot ?? @"A:\Zombera";
            _activeSeedId = !string.IsNullOrWhiteSpace(_host?.AssetPaths?.SeedLabel)
                ? _host.AssetPaths.SeedLabel : "seed-1";

            _menuLayer = new CanvasLayer { Name = "CrimsonBootMenuLayer", Layer = 10 };
            parent.AddChild(_menuLayer);

            _menuRoot = new Control { Name = "CrimsonBootMenuRoot" };
            _menuRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _menuLayer.AddChild(_menuRoot);

            BuildAllViews();
            WireEvents();
            ApplyInitialBootRoute();
        }

        public bool HandleEscapeKey()
        {
            switch (_screen)
            {
                case GodotGameScreen.Playing: OpenPauseMenu(); return true;
                case GodotGameScreen.Paused: TransitionTo(GodotGameScreen.Playing); return true;
                case GodotGameScreen.Settings: TransitionTo(_settingsReturn); return true;
                case GodotGameScreen.LoadWorld: CloseLoadSaveBrowser(); return true;
                case GodotGameScreen.NewWorldScenario: TransitionTo(GodotGameScreen.MainMenu); return true;
                case GodotGameScreen.NewWorldSeed: TransitionTo(GodotGameScreen.NewWorldScenario); return true;
                case GodotGameScreen.CharacterCreator: TransitionTo(GodotGameScreen.NewWorldSeed); return true;
                default: return true;
            }
        }

        public void OpenPauseMenu()
        {
            var f = _host?.LastFrame;
            _pauseAndLoad.ShowPause(_activeSeedId, f?.ClockText ?? "10:30", f?.DayNumber ?? 1);
            TransitionTo(GodotGameScreen.Paused);
        }

        public void OpenCharacterCreator()
        {
            _creatorView?.SyncFromConfig(_worldConfig);
            TransitionTo(GodotGameScreen.CharacterCreator);
        }

        public void OpenLoadSaveBrowser(bool returnToPause = true)
        {
            _loadReturnToPause = returnToPause;
            _pauseAndLoad.ShowLoadWorld(returnToPause);
            TransitionTo(GodotGameScreen.LoadWorld);
        }

        private void CloseLoadSaveBrowser()
        {
            if (_loadReturnToPause) OpenPauseMenu();
            else TransitionTo(GodotGameScreen.MainMenu);
        }

        public void EnterPlayingImmediate()
        {
            _isLoading = false;
            TransitionTo(GodotGameScreen.Playing);
        }

        public void SetTimeSpeed(float scale)
        {
            if (IsMenuActive) return;
            Engine.TimeScale = Mathf.Clamp(scale, 0.0f, 4.0f);
        }

        public void Update(float dt)
        {
            if (!_syncedDebugHud && _host != null)
            {
                _syncedDebugHud = true;
                _host.SetHudVisible(_settings.ShowDebugTelemetry);
            }
            var unscaledDt = Mathf.Clamp(dt, 0.001f, 0.05f);
            if (_screen == GodotGameScreen.MainMenu)
                _mainMenu?.TickGlitch(unscaledDt, _settings.ReducedGlitch);
            else if (_screen == GodotGameScreen.CharacterCreator)
                _creatorView?.TickTurntable(unscaledDt);
            else if (_isLoading)
                TickLoadingTransition(unscaledDt);

            if (_uiSweepIdx >= 0)
                TickUiSweepCapture();
        }

        private void TickUiSweepCapture()
        {
            if (++_uiSweepFrames < 10) return;
            var entry = UiSweepPlan[_uiSweepIdx];
            var outPath = System.IO.Path.Combine(_uiSweepDir, entry.File);
            _host?.CaptureViewportPng(outPath);
            _uiSweepIdx++;
            _uiSweepFrames = 0;
            if (_uiSweepIdx >= UiSweepPlan.Length)
            {
                var elapsed = Time.GetTicksMsec() - _uiSweepStartMsec;
                GD.Print($"[UI_SWEEP_OK] Count={UiSweepPlan.Length} ElapsedMs={elapsed} Dir={_uiSweepDir}");
                _uiSweepIdx = -1;
                _host?.GetTree().Quit(0);
                return;
            }
            _hud?.ClosePanel();
            OpenCliUiScreen(UiSweepPlan[_uiSweepIdx].Key);
        }

        private void BuildAllViews()
        {
            _mainMenu = AddFullView(new GodotMainMenuView { Name = "MainMenuView" });
            _pauseAndLoad = AddFullView(new GodotPauseAndLoadView { Name = "PauseAndLoadView" });
            _settingsView = AddFullView(new GodotSettingsView { Name = "SettingsView" });
            _scenarioView = AddFullView(new GodotScenarioPickerView { Name = "ScenarioPickerView" });
            _seedView = AddFullView(new GodotSeedPickerView { Name = "SeedPickerView" });
            _creatorView = AddFullView(new GodotCharacterCreatorView { Name = "CharacterCreatorView" });

            _pauseAndLoad.Initialize(_repoRoot);
            _pauseAndLoad.BindWorldSaveArchive(_host?.WorldSaveArchive);
            _pauseAndLoad.BindArtCatalog(_host?.ArtAndPortraits);
            _mainMenu.Initialize(_repoRoot, _pauseAndLoad.HasAnySavedWorld(), _settings.ReducedGlitch);
            _settingsView.Initialize(_repoRoot, _settings);
            _scenarioView.Initialize(_repoRoot, _worldConfig);
            _seedView.Initialize(_repoRoot, _worldConfig);
            _seedView.BindLiveWorld(_host?.WorldScene, _host?.AssetPaths?.SeedLabel);
            _creatorView.Initialize(_repoRoot, _host?.AssetPaths, _worldConfig);
            _hud?.ConfigureAssets(_repoRoot, _worldConfig.SeedId, _worldConfig);
        }

        private T AddFullView<T>(T view) where T : Control
        {
            view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            view.Visible = false;
            _menuRoot.AddChild(view);
            return view;
        }

        private void WireEvents()
        {
            _mainMenu.ContinueRequested += () => LoadFromSaveOrDefault(_activeSeedId, _pauseAndLoad.GetLatestSaveFilePath(), "Resuming survival sector...");
            _mainMenu.NewWorldRequested += () => TransitionTo(GodotGameScreen.NewWorldScenario);
            _mainMenu.LoadWorldRequested += () => { _loadReturnToPause = false; _pauseAndLoad.ShowLoadWorld(false); TransitionTo(GodotGameScreen.LoadWorld); };
            _mainMenu.SettingsRequested += () => { _settingsReturn = GodotGameScreen.MainMenu; _settingsView.RefreshFromState(_settings); TransitionTo(GodotGameScreen.Settings); };
            _mainMenu.QuitRequested += () => _host?.GetTree().Quit(0);

            _scenarioView.BackRequested += () => TransitionTo(GodotGameScreen.MainMenu);
            _scenarioView.NextSeedRequested += cfg => { _creatorView.SyncFromConfig(cfg); TransitionTo(GodotGameScreen.NewWorldSeed); };

            _seedView.BackScenarioRequested += () => TransitionTo(GodotGameScreen.NewWorldScenario);
            _seedView.NextCreatorRequested += cfg => { _creatorView.SyncFromConfig(cfg); TransitionTo(GodotGameScreen.CharacterCreator); };

            _creatorView.BackSeedRequested += () => TransitionTo(GodotGameScreen.NewWorldSeed);
            _creatorView.DeployWorldRequested += cfg =>
            {
                _pendingLoadedFocusXZ = null; _pendingLoadedTactical = null;
                _activeSeedId = cfg.SeedId;
                _hud?.ConfigureAssets(_repoRoot, cfg.SeedId, cfg);
                ApplyPlayerDraftFromConfig(cfg);
                var applied = _host?.ApplyNewWorldGameStart(cfg);
                _pendingDeployedSpawnXZ = applied != null ? new Vector2(applied.SpawnX, applied.SpawnZ) : null;
                BeginDeployIntoWorld($"Deploying {cfg.ScenarioTitle} into {cfg.SpawnPinName} ({cfg.SeedId})...", _scenarioView.GetSelectedArt());
            };

            _pauseAndLoad.ResumeRequested += () => TransitionTo(GodotGameScreen.Playing);
            _pauseAndLoad.SaveRequested += HandleSaveWorld;
            _pauseAndLoad.OpenLoadRequested += () => { _loadReturnToPause = true; _pauseAndLoad.ShowLoadWorld(true); TransitionTo(GodotGameScreen.LoadWorld); };
            _pauseAndLoad.OpenCoopLobbyRequested += () => CoopLobbyRequested?.Invoke();
            _pauseAndLoad.OpenSettingsRequested += () => { _settingsReturn = GodotGameScreen.Paused; _settingsView.RefreshFromState(_settings); TransitionTo(GodotGameScreen.Settings); };
            _pauseAndLoad.MainMenuRequested += () => { _mainMenu.SetContinueEnabled(_pauseAndLoad.HasAnySavedWorld()); TransitionTo(GodotGameScreen.MainMenu); };
            _pauseAndLoad.QuitRequested += () => _host?.GetTree().Quit(0);
            _pauseAndLoad.CloseLoadRequested += CloseLoadSaveBrowser;
            _pauseAndLoad.LoadSlotRequested += (seedId, saveFile) => LoadFromSaveOrDefault(seedId, saveFile, $"Loading saved world ({seedId})...");
            _pauseAndLoad.LoadArchiveSlotRequested += slot =>
            {
                var res = _host?.WorldSaveArchive?.LoadSlot(slot);
                if (res is not { Ok: true }) return;
                var lp = _host?.LastFrame?.Player;
                var xz = lp != null ? new Vector2(lp.X, lp.Z) : (_host?.CameraController?.TargetXZ ?? Vector2.Zero);
                SyncPlayerAndCameraAtDeploy(xz);
                TransitionTo(GodotGameScreen.Playing);
                DeployedIntoWorld?.Invoke(xz);
            };

            _settingsView.BackRequested += () => TransitionTo(_settingsReturn);
            _settingsView.SettingsApplied += ApplySettingsLive;
        }

        private void ApplyInitialBootRoute()
        {
            var args = OS.GetCmdlineUserArgs();
            var uiSweepDir = ParseArgValue(args, "--ui-shots-dir");
            if (!string.IsNullOrWhiteSpace(uiSweepDir))
            {
                System.IO.Directory.CreateDirectory(uiSweepDir);
                _uiSweepDir = uiSweepDir;
                _uiSweepIdx = 0;
                _uiSweepFrames = 0;
                _uiSweepStartMsec = Time.GetTicksMsec();
                _host?.SetHudVisible(false);
                OpenCliUiScreen(UiSweepPlan[0].Key);
                return;
            }

            var uiScreen = ParseArgValue(args, "--ui-screen");
            var skipMenu = HasFlag(args, "--skip-menu");
            var opts = GodotRuntimeOptions.Parse(args);

            if (!string.IsNullOrEmpty(uiScreen))
            {
                _host?.SetHudVisible(false);
                OpenCliUiScreen(uiScreen);
                return;
            }

            var isAutomatedRun = opts.SmokeTest || opts.HideHud || skipMenu
                || !string.IsNullOrWhiteSpace(opts.ShotsDir)
                || !string.IsNullOrWhiteSpace(opts.ScreenshotPath)
                || opts.BenchmarkFrames > 0;
            if (isAutomatedRun)
            {
                TransitionTo(GodotGameScreen.Playing);
                return;
            }

            _host?.SetHudVisible(false);
            TransitionTo(GodotGameScreen.MainMenu);
        }

        private void OpenCliUiScreen(string screenKey)
        {
            switch (screenKey.Trim().ToLowerInvariant())
            {
                case "main": TransitionTo(GodotGameScreen.MainMenu); break;
                case "scenario": TransitionTo(GodotGameScreen.NewWorldScenario); break;
                case "seed": TransitionTo(GodotGameScreen.NewWorldSeed); break;
                case "creator": _creatorView.SyncFromConfig(_worldConfig); TransitionTo(GodotGameScreen.CharacterCreator); break;
                case "settings": _settingsView.RefreshFromState(_settings); TransitionTo(GodotGameScreen.Settings); break;
                case "pause": OpenPauseMenu(); break;
                case "load": case "load_save": OpenLoadSaveBrowser(false); break;
                case "hud": TransitionTo(GodotGameScreen.Playing); _hud?.SetVisible(true); break;
                case "coop_lobby": case "coop": TransitionTo(GodotGameScreen.Playing); _hud?.SetVisible(true); CoopLobbyRequested?.Invoke(); break;
                case "trade": TransitionTo(GodotGameScreen.Playing); _hud?.SetVisible(true); _hud?.ToggleTradePanel(); break;
                default:
                    if (screenKey.StartsWith("f", StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(screenKey.Substring(1), out var fn) && fn >= 1 && fn <= 8)
                    {
                        TransitionTo(GodotGameScreen.Playing);
                        _hud?.SetVisible(true);
                        _hud?.TogglePanel(fn - 1);
                    }
                    else TransitionTo(GodotGameScreen.MainMenu);
                    break;
            }
        }

        private void TransitionTo(GodotGameScreen next)
        {
            _screen = next;
            if (next == GodotGameScreen.MainMenu) _audio?.StopAllGameplayAudio();
            else if (next == GodotGameScreen.Playing) _audio?.ResumeGameplayAudio();
            _isLoading = next == GodotGameScreen.LoadingWorld;
            var inMenu = next != GodotGameScreen.Playing;

            _menuLayer.Visible = inMenu;
            if (next == GodotGameScreen.MainMenu) _mainMenu.EnsureArtLoaded();
            _mainMenu.Visible = next == GodotGameScreen.MainMenu;
            if (next == GodotGameScreen.NewWorldScenario) _scenarioView.EnsureArtLoaded();
            _scenarioView.Visible = next == GodotGameScreen.NewWorldScenario;
            if (next == GodotGameScreen.NewWorldSeed) _seedView.EnsureMapLoaded();
            _seedView.Visible = next == GodotGameScreen.NewWorldSeed;
            if (next == GodotGameScreen.CharacterCreator) _creatorView.EnsurePreviewLoaded();
            _creatorView.Visible = next == GodotGameScreen.CharacterCreator;
            if (next == GodotGameScreen.Settings) _settingsView.EnsureArtLoaded();
            _settingsView.Visible = next == GodotGameScreen.Settings;
            _pauseAndLoad.Visible = next is GodotGameScreen.Paused or GodotGameScreen.LoadWorld or GodotGameScreen.LoadingWorld;

            if (inMenu)
            {
                _host?.CameraController?.ReleaseMouseCapture();
                if (_host?.Subsystems?.ActorSystem?.PlayerRoot != null) _host.Subsystems.ActorSystem.PlayerRoot.Visible = true;
            }
            if (_hud != null)
            {
                var opts = GodotRuntimeOptions.Parse(OS.GetCmdlineUserArgs());
                var hideForQa = opts.HideHud || opts.SmokeTest || !string.IsNullOrWhiteSpace(opts.ShotsDir) || opts.BenchmarkFrames > 0;
                _hud.SetVisible(!inMenu && !hideForQa);
            }
            if (_host != null && !inMenu) _host.SetHudVisible(_settings.ShowDebugTelemetry);
        }

        private void BeginDeployIntoWorld(string subtitle, Texture2D scenarioArt = null)
        {
            _loadingClock = 0f; _isLoading = true;
            _pauseAndLoad.BeginLoading("DEPLOYING SURVIVAL SECTOR", subtitle, scenarioArt);
            TransitionTo(GodotGameScreen.LoadingWorld);
        }

        private void TickLoadingTransition(float dt)
        {
            _loadingClock += dt;
            var p = Mathf.Clamp(_loadingClock / 0.85f, 0f, 1f);
            var stage = p < 0.35f ? "Streaming terrain, roads & building kits..."
                : (p < 0.70f ? "Initializing Jolt Physics, NavMesh & in-process simulation..."
                    : "Spawning household squad & active threat sectors...");
            _pauseAndLoad.ShowLoading("DEPLOYING SURVIVAL SECTOR", stage, p);
            if (p < 1f) return;
            _isLoading = false;
            ApplyPlayerDraftFromConfig(_worldConfig);
            if (_pendingLoadedTactical != null) { _hud?.ApplyTacticalState(_pendingLoadedTactical); _pendingLoadedTactical = null; }
            var focusXZ = ResolveDeployFocusXZ();
            _pendingLoadedFocusXZ = null; _pendingDeployedSpawnXZ = null;
            SyncPlayerAndCameraAtDeploy(focusXZ);
            TransitionTo(GodotGameScreen.Playing);
            DeployedIntoWorld?.Invoke(focusXZ);
        }

        public bool QuickSaveWorld()
        {
            var f = _host?.LastFrame;
            var xz = f?.Player != null ? new Vector2(f.Player.X, f.Player.Z) : (_host?.CameraController?.TargetXZ ?? Vector2.Zero);
            var tactical = _hud?.CaptureTacticalState() ?? new GodotTacticalSaveState();
            tactical.CameraFocusX = xz.X; tactical.CameraFocusZ = xz.Y; tactical.HasCameraFocus = true;
            if (!_pauseAndLoad.SaveCurrentWorld(_activeSeedId, _worldConfig.ScenarioTitle, f?.DayNumber ?? 1, f?.ClockText ?? "10:30", xz, out var file, tactical)) return false;
            _pauseAndLoad.ShowPause(_activeSeedId, f?.ClockText ?? "10:30", f?.DayNumber ?? 1, $"Saved -> {file}");
            return true;
        }

        private void LoadFromSaveOrDefault(string seedId, string saveFile, string subtitle)
        {
            _pendingLoadedFocusXZ = null; _pendingDeployedSpawnXZ = null; _pendingLoadedTactical = null;
            if (!string.IsNullOrWhiteSpace(saveFile) && _pauseAndLoad.TryRestoreSaveState(saveFile, out var loaded, out var savedSeed, out var savedScenario))
            {
                _activeSeedId = savedSeed; _worldConfig.SeedId = savedSeed; _worldConfig.ScenarioTitle = savedScenario;
                _pendingLoadedTactical = loaded;
                if (loaded.HasCameraFocus) _pendingLoadedFocusXZ = new Vector2(loaded.CameraFocusX, loaded.CameraFocusZ);
                _hud?.ConfigureAssets(_repoRoot, _activeSeedId, _worldConfig); _hud?.ApplyTacticalState(loaded);
                BeginDeployIntoWorld($"Restoring {savedScenario} ({savedSeed})...");
                return;
            }
            _activeSeedId = string.IsNullOrWhiteSpace(seedId) ? "seed-1" : seedId;
            _worldConfig.SeedId = _activeSeedId;
            if (string.IsNullOrWhiteSpace(saveFile)) _host?.ResetNewWorldState();
            _hud?.ConfigureAssets(_repoRoot, _activeSeedId, _worldConfig);
            BeginDeployIntoWorld(subtitle);
        }

        private void ApplyPlayerDraftFromConfig(GodotNewWorldConfig cfg)
        {
            if (cfg?.Household == null || cfg.Household.Count == 0) return;
            GodotCharacterCreatorBridge.ApplyDraftToLiveRig(cfg.Household[0], _host?.Subsystems?.ActorSystem, cfg, _hud);
        }

        private Vector2 ResolveDeployFocusXZ()
        {
            if (_pendingLoadedFocusXZ.HasValue) return _pendingLoadedFocusXZ.Value;
            if (_pendingDeployedSpawnXZ.HasValue) return _pendingDeployedSpawnXZ.Value;
            var lp = _host?.LastFrame?.Player;
            if (lp != null && (MathF.Abs(lp.X) > 0.01f || MathF.Abs(lp.Z) > 0.01f)) return new Vector2(lp.X, lp.Z);
            return ComputeDeployFocusXZ(_worldConfig);
        }

        private void SyncPlayerAndCameraAtDeploy(Vector2 focusXZ)
        {
            if (_host == null) return;
            _host.SimHost?.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = focusXZ.X, FocusZ = focusXZ.Y, TeleportPlayerX = focusXZ.X, TeleportPlayerZ = focusXZ.Y });
            if (_host.LastFrame?.Player is { } lp) { lp.X = focusXZ.X; lp.Z = focusXZ.Y; }
            _host.Subsystems?.WorldBuilder?.UpdateStreaming(focusXZ, 0f);
            if (_host.Subsystems?.ActorSystem?.PlayerRoot is { } pr)
            {
                var y = (_host.Subsystems.ActorSystem as GodotRealActorSystem)?.WalkableSurface?.SampleGroundY(_host.WorldScene?.Terrain, focusXZ.X, focusXZ.Y)
                    ?? (_host.WorldScene?.Terrain?.Sample(focusXZ.X, focusXZ.Y) ?? 0f);
                pr.GlobalPosition = new Vector3(focusXZ.X, y, focusXZ.Y);
                pr.Visible = true;
            }
            _host.CameraController?.SetControlMode(GodotCameraControlMode.DirectThirdPerson, focusXZ, 13.5f, 28f);
        }

        private Vector2 ComputeDeployFocusXZ(GodotNewWorldConfig cfg)
        {
            var center = _host?.CityCenter ?? Vector2.Zero;
            if (cfg == null) return center;
            var dx = Mathf.Clamp((cfg.SpawnNormXZ.X - 0.5f) * 280f, -140f, 140f);
            var dz = Mathf.Clamp((cfg.SpawnNormXZ.Y - 0.5f) * 280f, -140f, 140f);
            return center + new Vector2(dx, dz);
        }

        private void HandleSaveWorld() => QuickSaveWorld();

        private void ApplySettingsLive(GodotSettingsState st)
        {
            _settings.HighGraphics = st.HighGraphics; _settings.Vsync = st.Vsync; _settings.Fullscreen = st.Fullscreen;
            _settings.ResolutionIndex = Math.Clamp(st.ResolutionIndex, 0, Resolutions.Length - 1);
            _settings.MasterVolume = st.MasterVolume; _settings.SfxVolume = st.SfxVolume; _settings.MusicVolume = st.MusicVolume;
            _settings.CameraSensitivity = st.CameraSensitivity; _settings.EdgeScroll = st.EdgeScroll;
            _settings.ShowDebugTelemetry = st.ShowDebugTelemetry; _settings.ReducedGlitch = st.ReducedGlitch; _settings.UiScale = st.UiScale;

            _host?.Subsystems?.WorldBuilder?.ApplyGraphicsPreset(_settings.HighGraphics);
            DisplayServer.WindowSetVsyncMode(_settings.Vsync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
            DisplayServer.WindowSetMode(_settings.Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
            if (!_settings.Fullscreen) DisplayServer.WindowSetSize(Resolutions[_settings.ResolutionIndex]);
            if (_audio != null) _audio.ApplySettings(_settings);
            else if (AudioServer.BusCount > 0) AudioServer.SetBusVolumeDb(0, _settings.MasterVolume <= 0.01f ? -80f : Mathf.LinearToDb(_settings.MasterVolume));
        }

        private static string ParseArgValue(string[] args, string flag)
        {
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return "";
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
