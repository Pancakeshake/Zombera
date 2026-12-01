// ZomberaMain.cs — Thin frozen Phase 0 entry point for the Godot 4.7.2 (.NET 10 / C#) Zombera Spike.
// Composes World, Actor, Interior, Combat, Gameplay, QA, and Bridge subsystems through
// GodotSubsystemBootstrap so Claude (Track A) and Antigravity (Track B) evolve disjointly with zero conflicts.

using System;
using System.Diagnostics;
using System.Globalization;
using Godot;
using Zombera.GodotSpike.Crowd;
using Zombera.GodotSpike.Networking;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain : Node3D
    {
        private const float SimStepIntervalSec = 0.05f;

        private readonly ZomberaCameraController _camera = new();
        private readonly ZomberaHud _hud = new();
        private readonly GodotLandscapingController _landscaping = new();
        private readonly GodotBaseFortificationSystem _fortifications = new();
        private readonly GodotCoopSessionManager _coop = new();
        private readonly GodotMegaHordeDriver _megaHorde = new();
        private readonly GodotOutbreakHeatmapBridge _outbreakHeatmap = new();
        private readonly GodotWorldSaveArchive _worldSaveArchive = new();
        private readonly GodotWorldEventDirector _worldEvents = new();
        private readonly GodotGameStartApplier _gameStartApplier = new();
        private readonly GodotDestructibleBuildingSystem _destruction = new();
        private readonly GodotWorldLootSystem _worldLoot = new();
        private readonly GodotWorldRouteLandmarks _routeLandmarks = new();
        private readonly GodotWaypointSystem _waypoints = new();
        private GodotTacticalMinimap _tacticalMinimap;
        private GodotCompassBarWidget _compassBar;

        private GodotSubsystemRegistry _subsystems;
        private GodotRuntimeOptions _options;
        private ZomberaAssetPaths _paths;
        private LoadedWorldSimScene _worldScene;
        private GameSimWorldHost _simHost;
        private GameSimFrame _lastFrame;

        private Vector2 _cityCenter;
        private float _simAccum;
        private float _elapsedSec;
        private float _hudAccum;
        private float _simHourOverride = 10.5f;
        private bool _hourDirty = true;
        private float _outbreakLevel = 0.18f;
        private WeatherPreset _weather = WeatherPreset.Clear;
        private bool _highGfx = true;
        private bool _paused;
        private bool _hudVisible = true;
        private float? _pendingTargetX;
        private float? _pendingTargetZ;
        private int _frameCounter;
        private double _smoothedFps = 60.0;
        private long _worldSimLoadMs;
        private long _buildWorldMs;
        private long _simHostMs;

        public LoadedWorldSimScene WorldScene => _worldScene;
        public GameSimWorldHost SimHost => _simHost;
        public GameSimFrame LastFrame => _lastFrame;
        public ZomberaAssetPaths AssetPaths => _paths;
        public ZomberaCameraController CameraController => _camera;
        public Vector2 CityCenter => _cityCenter;
        public GodotSubsystemRegistry Subsystems => _subsystems;
        public GodotLandscapingController Landscaping => _landscaping;
        public GodotBaseFortificationSystem Fortifications => _fortifications;
        public GodotCoopSessionManager CoopSession => _coop;
        public GodotMegaHordeDriver MegaHorde => _megaHorde;
        public GodotOutbreakHeatmapBridge OutbreakHeatmap => _outbreakHeatmap;
        public GodotWorldSaveArchive WorldSaveArchive => _worldSaveArchive;
        public GodotWorldEventDirector WorldEvents => _worldEvents;
        public GodotGameStartApplier GameStartApplier => _gameStartApplier;
        public GodotDestructibleBuildingSystem DestructibleBuildings => _destruction;
        public GodotWorldLootSystem WorldLoot => _worldLoot;
        public GodotWorldRouteLandmarks RouteLandmarks => _routeLandmarks;
        public GodotWaypointSystem Waypoints => _waypoints;
        public GodotTacticalMinimap TacticalMinimap => _tacticalMinimap;
        public GodotCompassBarWidget CompassBar => _compassBar;
        public WeatherPreset CurrentWeather => _weather;
        public bool HideHud => _options?.HideHud == true;
        public bool RedPenMode => _options?.RedPenMode == true;
        public void SetPausedFromOverlay(bool paused) => _paused = paused;
        public bool IsHudVisible => _hudVisible;
        public bool IsQaHudHidden => _options != null && (_options.HideHud || !string.IsNullOrWhiteSpace(_options.ShotsDir) || _options.BenchmarkFrames > 0);

        public override void _Ready()
        {
            var readySw = Stopwatch.StartNew();
            var stageSw = Stopwatch.StartNew();
            _options = GodotRuntimeOptions.Parse(OS.GetCmdlineUserArgs());
            if (_options.GameStartsLab)
            {
                _paths = ZomberaWorldLocator.Resolve(_options.SeedOverride);
                RunGameStartsLabAndQuit(readySw);
                return;
            }
            if (_options.DisableVsync) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            if (_options.HourOverride.HasValue) _simHourOverride = _options.HourOverride.Value;
            if (_options.WeatherOverride.HasValue) _weather = _options.WeatherOverride.Value;
            if (_options.OutbreakOverride.HasValue) _outbreakLevel = _options.OutbreakOverride.Value;

            _subsystems = GodotSubsystemBootstrap.CreateDefault();
            var locateMs = TimeStage(stageSw, () => _paths = ZomberaWorldLocator.Resolve(_options.SeedOverride));
            GD.Print($"[ZomberaGodotSpike] Mode={(_paths.IsStandalone ? "Standalone" : "Dev")} RepoRoot={_paths.RepoRoot} DataDir={_paths.DataDir} Seed={_paths.SeedLabel} HasWorld={_paths.HasWorldSeed} CacheDir={_paths.WorldSimCacheDir}");
            var lightingMs = TimeStage(stageSw, () => _subsystems.WorldBuilder.BuildLightingAndSky(this));

            var bootMode = _options.FastPlaytest ? "fast-playtest" : (_paths.HasWorldSeed ? "real-world" : "fallback");
            if (_options.FastPlaytest) LoadFastPlaytestWorld();
            else if (_paths.HasWorldSeed) LoadRealZomberaWorld(_paths);
            else LoadFallbackWorld();

            _camera.Initialize(this, _cityCenter, _worldScene.Terrain);
            _camera.GroundClicked += OnGroundClicked;
            if (GodotRuntimeOptions.TryParseCameraSpec(_options.CameraSpec, out var cx, out var cz, out var cyaw, out var cpitch, out var cdist))
                _camera.ApplyCameraSpec(cx, cz, cyaw, cpitch, cdist);

            var actorsMs = TimeStage(stageSw, () => {
                _subsystems.ActorSystem.Initialize(this, _paths);
                if (_options.HordeOverride.HasValue) _subsystems.ActorSystem.ExtraStressZombies = Math.Max(0, _options.HordeOverride.Value);
            });
            var interiorsMs = TimeStage(stageSw, () => _subsystems.InteriorSystem.Initialize(this, _worldScene, _paths, _subsystems.WorldBuilder));
            var combatMs = TimeStage(stageSw, () => _subsystems.CombatSystem.Initialize(this, _paths, _subsystems.ActorSystem, _subsystems.WorldBuilder));
            var gameplayMs = TimeStage(stageSw, () => {
                _worldSaveArchive.Initialize(this);
                _gameStartApplier.Initialize(this);
                _worldLoot.Initialize(this);
                _waypoints.Initialize(this);
                if (!_options.FastPlaytest) _routeLandmarks.Initialize(this, _worldScene, _paths);
                _subsystems.GameplaySystem.Initialize(this, _worldScene, _simHost, _camera, _subsystems.ActorSystem);
                var ptCtrl = _subsystems.GameplaySystem as GodotPlaytestController;
                _destruction.Initialize(this, _worldScene, _subsystems.WorldBuilder, ptCtrl?.PhysicsAndNav, ptCtrl?.AudioBridge?.Spatial3D);
                _landscaping.Initialize(
                    this, _worldScene, _camera,
                    ptCtrl?.PhysicsAndNav,
                    (_subsystems.ActorSystem as GodotRealActorSystem)?.WalkableSurface);
                _fortifications.Initialize(this, _simHost, _landscaping);
                _coop.Initialize(_simHost);
                _megaHorde.Initialize(this, _worldScene, _paths, _cityCenter);
                _outbreakHeatmap.Initialize(_worldScene, _cityCenter, _megaHorde);
                _tacticalMinimap = new GodotTacticalMinimap();
                _tacticalMinimap.Initialize(this);
                _compassBar = new GodotCompassBarWidget();
                _compassBar.Initialize(this);
                _worldEvents.Initialize(
                    this, _worldScene, _simHost, _outbreakHeatmap, _fortifications,
                    (_subsystems.ActorSystem as GodotRealActorSystem)?.WalkableSurface,
                    _cityCenter, w => SetAtmosphereControl(null, w, null));
            });

            if (!string.IsNullOrWhiteSpace(_options.Scenario)) SetScenario(_options.Scenario);
            _hud.Initialize(this, _paths.SeedLabel, _subsystems.ActorSystem.PlayerGlbLoaded);
            if (_options.HideHud) SetHudVisible(false);
            WireHudEvents();

            StepSimulation(4);
            _subsystems.WorldBuilder.ApplyAtmosphere(_simHourOverride, _weather, new Vector3(_cityCenter.X, 0f, _cityCenter.Y));
            _subsystems.QaHarness.Initialize(this, _options);
            var bridgeMs = TimeStage(stageSw, () => { if (!_options.SmokeTest && _options.BridgePort > 0) _subsystems.ControlBridge.Start(this, _options.BridgePort); });
            readySw.Stop();

            GD.Print($"[BOOT_PROFILE] Mode={bootMode} TotalReadyMs={readySw.ElapsedMilliseconds} LocateMs={locateMs} LightingMs={lightingMs} " +
                $"WorldSimLoadMs={_worldSimLoadMs} BuildWorldMs={_buildWorldMs} SimHostMs={_simHostMs} " +
                $"ActorsMs={actorsMs} InteriorsMs={interiorsMs} CombatMs={combatMs} GameplayMs={gameplayMs} BridgeMs={bridgeMs}");

            if (_options.SmokeTest) RunHeadlessSmokeTestAndQuit();
        }

        private static long TimeStage(Stopwatch sw, Action step) { sw.Restart(); step(); return sw.ElapsedMilliseconds; }

        public override void _ExitTree()
        {
            FlushPendingPngSaves();
            _coop.Dispose();
            _subsystems?.ControlBridge.Stop();
        }

        public override void _UnhandledInput(InputEvent @event)
        {
            var ptCtrl = _subsystems?.GameplaySystem as GodotPlaytestController;
            if (ptCtrl?.RedPen?.IsOpen == true) { ptCtrl.HandleInput(@event); return; }
            var isPlaying = ptCtrl?.IsMenuActive != true;
            if (isPlaying && @event is InputEventKey key && key.Pressed && !key.Echo && key.Keycode == Key.X)
            {
                var p = _lastFrame?.Player;
                var px = p?.X ?? _camera.TargetXZ.X; var pz = p?.Z ?? _camera.TargetXZ.Y;
                var py = (_worldScene?.Terrain.Sample(px, pz) ?? 0f) + 1.2f;
                var hit = _destruction.DamageBuildingAtPoint(new Vector3(px, py, pz), 140f, BuildingDamageSource.PlayerMelee);
                if (hit.HasValue) return;
            }
            if (_tacticalMinimap != null && _tacticalMinimap.HandleInput(@event, isPlaying)) return;
            if (_landscaping.HandleInput(@event, isPlaying)) return;
            _camera.HandleInput(@event);
            _subsystems?.GameplaySystem.HandleInput(@event);
        }

        public override void _Process(double delta)
        {
            if (_subsystems == null) return;
            var dt = (float)delta;
            if (delta > 0.0001 && delta < 0.25)
                _smoothedFps = _smoothedFps * 0.90 + (1.0 / delta) * 0.10;
            _elapsedSec += dt;
            _camera.Update(dt);
            _subsystems.ControlBridge.PollMainThread();

            if (!_paused && _simHost != null)
            {
                _simAccum += dt;
                if (_simAccum >= SimStepIntervalSec)
                {
                    var ticks = Math.Clamp((int)(_simAccum / SimStepIntervalSec), 1, 4);
                    _simAccum -= ticks * SimStepIntervalSec;
                    StepSimulation(ticks);
                }
            }

            var focusY = _worldScene?.Terrain.Sample(_camera.TargetXZ.X, _camera.TargetXZ.Y) ?? 0f;
            if (!_options.FastPlaytest)
                _subsystems.WorldBuilder.UpdateStreaming(_camera.TargetXZ, dt);
            _subsystems.ActorSystem.SyncFrame(_lastFrame, _worldScene?.Terrain, _elapsedSec);
            _subsystems.InteriorSystem.Update(_camera.TargetXZ, _camera.Distance, _lastFrame, dt);
            _subsystems.CombatSystem.Update(_lastFrame, dt);
            _subsystems.GameplaySystem.Update(_lastFrame, dt);
            _coop.Poll(dt, _lastFrame);
            _megaHorde.Update(dt, _elapsedSec);
            _outbreakHeatmap.Update(dt, _lastFrame);
            _worldEvents.Update(dt, _lastFrame, _weather, w => SetAtmosphereControl(null, w, null));
            _destruction.Update(_camera.TargetXZ, dt);
            _worldLoot.Update(dt);
            _subsystems.WorldBuilder.ApplyAtmosphere(
                _lastFrame?.SimHours ?? _simHourOverride, _weather, new Vector3(_camera.TargetXZ.X, focusY, _camera.TargetXZ.Y));
            _landscaping.SetRainWetness(_weather == WeatherPreset.Storm ? 0.92f : _weather == WeatherPreset.Overcast ? 0.28f : 0f);
            _landscaping.Update(_camera.TargetXZ, _camera.Distance);
            _tacticalMinimap?.Tick(dt);
            _compassBar?.Tick(dt);

            _hudAccum += dt;
            if (_hudAccum >= 0.15f)
            {
                _hudAccum = 0f;
                _hud.UpdateTelemetry(
                    _lastFrame, _subsystems.WorldBuilder.RenderedBuildingCount, _subsystems.WorldBuilder.RoadTriangleCount,
                    _subsystems.ActorSystem.ExtraStressZombies, _weather, _highGfx, _paused, _smoothedFps);
            }

            _frameCounter++;
            if (_subsystems.QaHarness.IsActive)
            {
                var snap = GetPerfSnapshot();
                _subsystems.QaHarness.OnFrame(delta, in snap);
            }
            else if (!string.IsNullOrEmpty(_options.ScreenshotPath) && _frameCounter == 45)
            {
                CaptureViewportPng(_options.ScreenshotPath);
                GetTree().Quit(0);
            }
        }

        public void SetAtmosphereControl(float? simHour, WeatherPreset? weather, float? outbreak)
        {
            if (simHour.HasValue) { _simHourOverride = simHour.Value; _hourDirty = true; }
            if (weather.HasValue) _weather = weather.Value;
            if (outbreak.HasValue) _outbreakLevel = Math.Clamp(outbreak.Value, 0f, 1f);
        }

        public void SetCameraControl(float x, float z, float yawDeg, float pitchDeg, float dist) =>
            _camera.ApplyCameraSpec(x, z, yawDeg, pitchDeg, dist);

        public void SetHordeCount(int count) =>
            _subsystems.ActorSystem.ExtraStressZombies = Math.Max(0, count);

        public void SetHudVisible(bool visible) { _hudVisible = visible; _hud.SetVisible(visible); }

        public void SetScenario(string scenarioName)
        {
            var y = _worldScene?.Terrain.Sample(_camera.TargetXZ.X, _camera.TargetXZ.Y) ?? 0f;
            _subsystems.CombatSystem.SetShowcaseScenario(scenarioName, new Vector3(_camera.TargetXZ.X, y, _camera.TargetXZ.Y));
        }

        public GodotPerfSnapshot GetPerfSnapshot()
        {
            var fps = _smoothedFps > 1.0 ? _smoothedFps : Engine.GetFramesPerSecond();
            var vram = (float)(RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) / (1024.0 * 1024.0));
            var draws = (int)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            return new GodotPerfSnapshot
            {
                SmoothedFps = fps,
                FrameMs = fps > 0.1 ? 1000.0 / fps : 0.0,
                SimStepMs = _lastFrame?.StepMs ?? 0.0,
                FixedTick = _lastFrame?.FixedTick ?? 0L,
                Buildings = _subsystems.WorldBuilder.RenderedBuildingCount,
                LoadedKits = _subsystems.WorldBuilder.LoadedKitCount,
                RoadTris = _subsystems.WorldBuilder.RoadTriangleCount,
                Cars = _lastFrame?.Cars?.Count ?? 0,
                LoadedVehicleGlbs = _subsystems.ActorSystem.LoadedVehicleGlbCount,
                Peds = _lastFrame?.Pedestrians?.Count ?? 0,
                Zombies = (_lastFrame?.Zombies?.Count ?? 0) + _subsystems.ActorSystem.ExtraStressZombies,
                Squad = _lastFrame?.Squad?.Count ?? 0,
                ExtraStressZombies = _subsystems.ActorSystem.ExtraStressZombies,
                InteriorProps = _subsystems.InteriorSystem.ResolvedPropCount,
                InteriorSockets = _subsystems.InteriorSystem.ActiveSocketCount,
                JoltColliders = _subsystems.GameplaySystem.JoltColliderCount,
                LastNavBakeMs = _subsystems.GameplaySystem.LastNavBakeMs,
                DrawCalls = draws,
                VramMb = vram,
                SimHours = _lastFrame?.SimHours ?? _simHourOverride,
                ClockText = _lastFrame?.ClockText ?? "08:30",
                DayNumber = _lastFrame?.DayNumber ?? 1,
                OutbreakPhase = _lastFrame?.OutbreakPhase ?? "incipient",
                Weather = _weather,
                HighGfx = _highGfx,
                Paused = _paused,
                SeedLabel = _paths?.SeedLabel ?? "",
                PlayerGlbLoaded = _subsystems.ActorSystem.PlayerGlbLoaded
            };
        }

        private void LoadRealZomberaWorld(ZomberaAssetPaths paths)
        {
            var sw = Stopwatch.StartNew();
            _worldSimLoadMs = TimeStage(sw, () => _worldScene = WorldSimSceneLoader.Load(paths.SceneJsonPath, paths.TerrainBinPath));
            _buildWorldMs = TimeStage(sw, () => { _cityCenter = _subsystems.WorldBuilder.ComputeCityFocus(_worldScene); _subsystems.WorldBuilder.BuildWorld(this, _worldScene, paths, _cityCenter); });
            _simHostMs = TimeStage(sw, () => _simHost = new GameSimWorldHost(paths.SeedLabel, _worldScene));
        }

        private void LoadFallbackWorld()
        {
            var sw = Stopwatch.StartNew();
            _worldSimLoadMs = TimeStage(sw, () => _worldScene = CreateEmptyWorldScene());
            _buildWorldMs = TimeStage(sw, () => { _cityCenter = Vector2.Zero; _subsystems.WorldBuilder.BuildWorld(this, _worldScene, _paths, Vector2.Zero); });
            _simHostMs = TimeStage(sw, () => _simHost = new GameSimWorldHost("fallback", _worldScene));
        }

        private void LoadFastPlaytestWorld()
        {
            var sw = Stopwatch.StartNew();
            _worldSimLoadMs = TimeStage(sw, () => _worldScene = CreateEmptyWorldScene());
            _buildWorldMs = TimeStage(sw, () => {
                _cityCenter = Vector2.Zero;
                AddChild(new MeshInstance3D { Name = "FastPlaytestGround", Mesh = new PlaneMesh { Size = new Vector2(512f, 512f) },
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.24f, 0.30f, 0.21f), Roughness = 0.92f } });
            });
            _simHostMs = TimeStage(sw, () => _simHost = new GameSimWorldHost("fast-playtest", _worldScene));
            GD.Print("[ZomberaGodotSpike] FastPlaytestMode=True (skipped heavy world dress)");
        }

        private static LoadedWorldSimScene CreateEmptyWorldScene() => new()
        {
            Seed = 1, Terrain = new WorldTerrainSampler(new float[64 * 64], 64, 64, 8f, -256f, -256f),
            Polylines = new(), RoadGrid = new(), Buildings = new(), Cities = new()
        };

        private void StepSimulation(int ticks)
        {
            if (_simHost == null) return;
            var req = new GameSimStepRequest
            {
                Ticks = ticks,
                FocusMode = "camera",
                FocusX = _camera.TargetXZ.X,
                FocusZ = _camera.TargetXZ.Y,
                CamX = _camera.Camera?.GlobalPosition.X ?? _cityCenter.X,
                CamY = _camera.Camera?.GlobalPosition.Y ?? 80f,
                CamZ = _camera.Camera?.GlobalPosition.Z ?? _cityCenter.Y,
                Outbreak = _outbreakLevel,
                SetHour = _hourDirty ? _simHourOverride : null,
                PlayerTargetX = _pendingTargetX,
                PlayerTargetZ = _pendingTargetZ
            };
            _hourDirty = false;
            _pendingTargetX = null;
            _pendingTargetZ = null;
            _lastFrame = _simHost.Step(req);
        }

        private void WireHudEvents()
        {
            _hud.TimeOfDayChanged += h => { _simHourOverride = h; _hourDirty = true; };
            _hud.OutbreakChanged += o => _outbreakLevel = o;
            _hud.WeatherCycled += () => _weather = (WeatherPreset)(((int)_weather + 1) % 3);
            _hud.HordeStressToggled += () => _subsystems.ActorSystem.ExtraStressZombies = _subsystems.ActorSystem.ExtraStressZombies > 0 ? 0 : 260;
            _hud.GraphicsPresetToggled += () => { _highGfx = !_highGfx; _subsystems.WorldBuilder.ApplyGraphicsPreset(_highGfx); };
            _hud.PauseToggled += () => _paused = !_paused;
            _hud.JumpCityPressed += () => _camera.JumpTo(_cityCenter);
        }

        private void OnGroundClicked(float x, float z)
        {
            _pendingTargetX = x;
            _pendingTargetZ = z;
        }

        public ResolvedGameStart ApplyNewWorldGameStart(GodotNewWorldConfig cfg)
        {
            var resolved = GodotGameStartContract.Resolve(cfg, _worldScene);
            return _gameStartApplier.Apply(resolved, this, _subsystems?.GameplaySystem as GodotPlaytestController);
        }

        private void RunGameStartsLabAndQuit(Stopwatch readySw)
        {
            SetProcess(false);
            var loadSw = Stopwatch.StartNew();
            _worldScene = _paths.HasWorldSeed
                ? WorldSimSceneLoader.Load(_paths.SceneJsonPath, _paths.TerrainBinPath)
                : CreateEmptyWorldScene();
            loadSw.Stop();
            var rep = GodotGameStartsLab.RunAndWriteReports(_worldScene, _options.GameStartsLabOut, _paths.SeedLabel);
            readySw.Stop();
            GD.Print(
                $"[GAME_STARTS_LAB] Verdict={(rep.Ok ? "PASS" : "FAIL")} Combos={rep.CombosPassed}/{rep.CombosTotal} " +
                $"Assertions={rep.AssertionsPassed}/{rep.AssertionsTotal} DistinctLocations={rep.DistinctLocations} " +
                $"MinSepM={rep.MinPairwiseLocationDistM.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"SceneLoadMs={loadSw.ElapsedMilliseconds} LabMs={rep.ElapsedMs} TotalMs={readySw.ElapsedMilliseconds}");
            GetTree().Quit(rep.Ok ? 0 : 1);
        }

        private void RunHeadlessSmokeTestAndQuit()
        {
            for (var i = 0; i < 5; i++) StepSimulation(2);
            _landscaping.RunHeadlessSelfTest(_cityCenter);
            _fortifications.RunHeadlessSelfTest(_cityCenter);
            var s = GetPerfSnapshot();
            var coop = _coop.RunLoopbackSelfTest(_lastFrame);
            var rttText = coop.RttMs.ToString("F2", CultureInfo.InvariantCulture);
            GD.Print(
                $"[Coop] SelfTest={(coop.Ok ? "PASS" : "FAIL")} Backend={coop.Backend} " +
                $"SteamPresent={coop.SteamPresent} RttMs={rttText} SyncedEntities={coop.SyncedEntities}" +
                (coop.Ok ? "" : $" Error={coop.Error}"));
            var horde = GodotHordeStressBenchmark.Run(_worldScene, _cityCenter, ticksPerTier: 60);
            GD.Print(horde.FormatSmokeLine());
            var mega = _megaHorde.RunSmokeCheck(1500);
            GD.Print(mega.FormatSmokeLine());
            var outbreakTest = _outbreakHeatmap.RunSelfTest(_worldScene);
            GD.Print(outbreakTest.FormatSmokeLine());
            var saveTest = _worldSaveArchive.RunHeadlessSelfTest();
            GD.Print(saveTest.FormatSmokeLine());
            var minimapTest = _tacticalMinimap.RunHeadlessSelfTest();
            GD.Print(minimapTest.FormatSmokeLine());
            var compassTest = _compassBar.RunHeadlessSelfTest();
            GD.Print(compassTest.FormatSmokeLine());
            var combatFbOk = true;
            var unitBarsOk = true;
            if (_subsystems.GameplaySystem is GodotPlaytestController playtestCtrl)
            {
                var fbReport = playtestCtrl.RunCombatFeedbackSelfTest(_cityCenter);
                GD.Print(fbReport.FormatSmokeLine());
                combatFbOk = fbReport.Ok;
                var barsReport = playtestCtrl.RunUnitBarsSelfTest(_cityCenter);
                GD.Print(barsReport.FormatSmokeLine());
                unitBarsOk = barsReport.Ok;
            }
            var pathsTest = ZomberaWorldLocator.RunPathResolutionSelfTest(_paths);
            GD.Print(pathsTest.FormatSmokeLine());
            var streetCacheTest = GodotStreetscapeDiskCache.RunHeadlessSelfTest();
            GD.Print(streetCacheTest.FormatSmokeLine());
            var kitCacheTest = GodotKitAssignDiskCache.RunHeadlessSelfTest();
            GD.Print(kitCacheTest.FormatSmokeLine());
            var terrainFastTest = GodotTerrainFastBuild.RunHeadlessSelfTest();
            GD.Print(terrainFastTest.FormatSmokeLine());
            var roadCacheTest = GodotRoadMeshDiskCache.RunHeadlessSelfTest();
            GD.Print(roadCacheTest.FormatSmokeLine());
            var eventsTest = _worldEvents.RunHeadlessSelfTest();
            GD.Print(eventsTest.FormatSmokeLine());
            var diagTest = (_subsystems.GameplaySystem as GodotPlaytestController)?.DiagHelp.RunHeadlessSelfTest();
            if (diagTest != null) GD.Print(diagTest.FormatSmokeLine());
            var startsTest = GodotGameStartsLab.RunSmokeSelfTest(_worldScene, _paths.SeedLabel);
            GD.Print(startsTest.FormatSmokeLine());
            var redPenTest = GodotRedPenExporter.RunHeadlessSelfTest();
            GD.Print(redPenTest.FormatSmokeLine());
            var destructTest = _destruction.RunHeadlessSelfTest();
            GD.Print(destructTest.FormatSmokeLine());
            var lootTest = _worldLoot.RunHeadlessSelfTest();
            GD.Print(lootTest.FormatSmokeLine());
            var routeTest = _routeLandmarks.RunHeadlessSelfTest();
            GD.Print(routeTest.FormatSmokeLine());
            var mapRoutesTest = GodotSeedMapControl.RunHeadlessSelfTest(_paths?.RepoRoot ?? @"A:\Zombera", _paths?.SeedLabel ?? "wb-par-seed-1", _worldScene);
            GD.Print(mapRoutesTest.FormatSmokeLine());
            var wpTest = _waypoints.RunHeadlessSelfTest(); GD.Print(wpTest.FormatSmokeLine());
            var menuFxTest = GodotMainMenuView.RunHeadlessSelfTest(); GD.Print(menuFxTest.FormatSmokeLine());
            GD.Print(
                $"[SMOKE_OK] Tick={s.FixedTick} StepMs={s.SimStepMs:F2} " +
                $"Buildings={s.Buildings} Kits={s.LoadedKits} RoadTris={s.RoadTris} " +
                $"Cars={s.Cars} VehGlbs={s.LoadedVehicleGlbs} Peds={s.Peds} Zombies={s.Zombies} " +
                $"Props={s.InteriorProps} Sockets={s.InteriorSockets} Jolt={s.JoltColliders} " +
                $"NavMs={s.LastNavBakeMs:F1} PlayerGlb={s.PlayerGlbLoaded}");
            _coop.Dispose();
            GetTree().Quit(coop.Ok && saveTest.Ok && minimapTest.Ok && compassTest.Ok && combatFbOk && unitBarsOk && pathsTest.Ok && streetCacheTest.Ok && kitCacheTest.Ok && terrainFastTest.Ok && roadCacheTest.Ok && eventsTest.Ok && destructTest.Ok && lootTest.Ok && routeTest.Ok && mapRoutesTest.Ok && wpTest.Ok && menuFxTest.Ok && (diagTest?.Ok != false) && startsTest.Ok && redPenTest.Ok ? 0 : 1);
        }
    }
}
