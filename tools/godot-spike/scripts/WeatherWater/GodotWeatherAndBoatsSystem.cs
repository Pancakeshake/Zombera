// GodotWeatherAndBoatsSystem.cs — G40 + Lane L12: water immersion/ripples, 5 playable coastal boats,
// storm rain/lightning+thunder, wet-surface darkening, and 4-season progression.
// Zero-allocation hot path governed by GodotFrameBudgetGovernor (<= 1.5 ms steady / <= 2.5 ms spike,
// <= 70 m + camera frustum culling, Visible = false when idle, .SrgbToLinear() on all MultiMesh colors).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Zombera.GodotSpike.ShadersVfx;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.WeatherWater
{
    public sealed partial class GodotWeatherAndBoatsSystem
    {
        const int RippleCap = 48;
        const int RainCap = 96;
        const int SnowCap = 64;
        const int BoatCount = 5;
        const float BoardRange = 6f;
        const float FallbackVfxCullM = 70f;

        Node3D _root, _sceneRoot, _cachedTerrainAndWater;
        ZomberaMain _host;
        WorldEnvironment _cachedWorldEnv;
        DirectionalLight3D _cachedSunLight, _cachedSkyFill;
        ShaderMaterial _cachedStormSkyMat;
        WorldTerrainSampler _terrain;
        GodotFrameBudgetGovernor _governor;
        GodotShaderVfxSuite _shadersVfx;
        readonly Random _rng = new(40);
        readonly Func<float, float, float> _groundSampler;
        readonly List<ShaderMaterial> _cachedWaterMats = new(4);
        readonly HashSet<ulong> _cachedWaterMatIds = new();

        MultiMesh _rippleMm, _rainMm, _hullMm, _cabinMm, _snowMm, _trimMm;
        MultiMeshInstance3D _rippleNode, _rainNode, _hullNode, _cabinNode, _snowNode, _trimNode;
        DirectionalLight3D _lightning;
        GodotStormChannelVfx _stormChannel;

        readonly WaterRipple[] _ripples = new WaterRipple[RippleCap];
        readonly Vector3[] _rain = new Vector3[RainCap];
        readonly Vector3[] _snow = new Vector3[SnowCap];
        GodotBoatWakeVfx _boatWake;
        readonly PlayableBoat[] _boats = new PlayableBoat[BoatCount];

        bool _spawned, _overWaterActive, _savedSdfgiCaptured, _savedSdfgiEnabled, _savedSdfgiOcclusion, _lastAtmoOverWater, _stormSkyTintedNight;
        float _rippleTimer, _strikeTimer, _elapsedDays;
        float _lastVfxCullM = -1f, _lastFarCullM = -1f, _lastAtmoHour = float.NaN, _cachedNightFactor;
        int _boarded = -1, _lastTerrainWaterChildren = -1;
        WeatherPreset _lastAtmoWeather = (WeatherPreset)(-1);
        Callable _deferredAtmoApply;

        public ImmersionState Immersion { get; private set; } = ImmersionState.Dry;
        public float Depth { get; private set; }
        public float SwimStamina { get; private set; } = 1f;
        public SeasonState Season { get; } = new();
        public LightningStrike Strike;
        public int Boats => BoatCount;
        public bool AnyBoarded => _boarded >= 0;
        public int ActiveRainDrops => _rainMm?.VisibleInstanceCount ?? 0;
        public int ActiveRipples => _rippleMm?.VisibleInstanceCount ?? 0;

        public GodotWeatherAndBoatsSystem()
        {
            _groundSampler = Ground;
        }

        public void BindFrameGovernor(GodotFrameBudgetGovernor governor) => _governor = governor;
        public void BindShaderVfxSuite(GodotShaderVfxSuite suite) => _shadersVfx = suite;

        public void Initialize(Node3D parent, WorldTerrainSampler terrain)
        {
            _terrain = terrain;
            _sceneRoot = parent;
            _host = parent as ZomberaMain;
            _deferredAtmoApply = Callable.From(ReapplyCachedAtmosphere);
            _root = new Node3D { Name = "G40WeatherWater" };
            parent.AddChild(_root);

            // Smooth 32-segment circular water ripple ring (was Rings=6 hexagon!); flattened onto water in RenderRipples.
            (_rippleNode, _rippleMm) = BuildPool("Ripples", RippleCap, new TorusMesh { InnerRadius = 0.90f, OuterRadius = 1.0f, Rings = 32, RingSegments = 8 }, alpha: true, FallbackVfxCullM);
            (_rainNode, _rainMm) = BuildPool("StormRainStreaks", RainCap, new BoxMesh { Size = new Vector3(0.03f, 0.85f, 0.03f) }, alpha: true, FallbackVfxCullM);
            (_hullNode, _hullMm) = BuildPool("BoatHulls", BoatCount, new BoxMesh { Size = new Vector3(3.6f, 0.7f, 1.5f) }, alpha: false, 520f);
            (_cabinNode, _cabinMm) = BuildPool("BoatCabins", BoatCount, new BoxMesh { Size = new Vector3(1.1f, 0.9f, 1.1f) }, alpha: false, 520f);
            (_snowNode, _snowMm) = BuildPool("Snow", SnowCap, new BoxMesh { Size = new Vector3(0.1f, 0.1f, 0.1f) }, alpha: true, FallbackVfxCullM);
            (_trimNode, _trimMm) = BuildPool("BoatTrim", BoatCount * 3, new BoxMesh { Size = new Vector3(1f, 1f, 1f) }, alpha: false, 520f);
            _coldBreath = new GodotColdBreathVfx(_root);
            _autumnLeaves = new GodotAutumnLeafVfx(_root);
            _lightning = new DirectionalLight3D { Name = "StormFlash", LightEnergy = 0f, RotationDegrees = new Vector3(-55f, 25f, 0f), ShadowEnabled = false, Visible = false };
            _root.AddChild(_lightning);
        }

        (MultiMeshInstance3D, MultiMesh) BuildPool(string name, int cap, Mesh mesh, bool alpha, float visEndM)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = mesh };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = alpha ? 0.3f : 0.6f, Metallic = 0f };
            if (alpha) mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            var node = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = visEndM,
                Visible = false
            };
            _root.AddChild(node);
            return (node, mm);
        }

        float Ground(float x, float z) => _terrain?.Sample(x, z) ?? 0f;

        public void Tick(Vector2 focus, WeatherPreset weather, float dt)
        {
            var t0 = Stopwatch.GetTimestamp();
            var clampedDt = Math.Clamp(dt, 0f, 0.25f);
            if (!_spawned) SpawnBoats(focus);
            UpdateImmersion(clampedDt);
            var play = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            float playingDt = play?.IsMenuActive == true || play?.IsTacticalPaused == true || _host?.IsSimulationPaused == true ? 0f : clampedDt;
            if (play?.IsMenuActive == true) _boatWake?.Clear();
            if (playingDt > 0f) UpdateBoats(playingDt);
            _boatWake?.Tick(playingDt, focus, _governor);
            UpdateRipples(clampedDt);
            UpdateLightning(weather, focus, clampedDt, playingDt > 0f);
            UpdateSeasons(weather, clampedDt);
            UpdateSeasonalContacts(focus, weather, playingDt, play?.IsMenuActive == true);
            SyncLiveAtmosphereAndOcean(focus, weather);
            Render(focus, weather, clampedDt);
            _governor?.RecordVfxWorkMs(GodotFrameBudgetGovernor.ElapsedMsSince(t0));
        }

        void SpawnBoats(Vector2 focus)
        {
            _spawned = true;
            for (var i = 0; i < BoatCount; i++)
            {
                var a = Mathf.Tau * i / BoatCount;
                var moor = focus + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 60f;
                _boats[i] = new PlayableBoat { BoatId = i, Name = $"Skiff-{i + 1}", Moor = moor, Yaw = a, Position = new Vector3(moor.X, WeatherWaterMath.SeaLevel, moor.Y) };
            }
        }

        void UpdateImmersion(float dt)
        {
            if (_boarded >= 0) { Immersion = ImmersionState.Dry; Depth = 0f; SwimStamina = Mathf.Min(1f, SwimStamina + dt * 0.1f); return; }
            // Evaluate immersion strictly at the actual player actor position (NEVER camera TargetXZ over empty sea!).
            var player = _host?.LastFrame?.Player;
            if (player == null) { Immersion = ImmersionState.Dry; Depth = 0f; return; }
            Depth = WeatherWaterMath.DepthAt(Ground(player.X, player.Z));
            Immersion = WeatherWaterMath.Classify(Depth);
            SwimStamina = Immersion == ImmersionState.Swimming
                ? Mathf.Max(0f, SwimStamina - dt * 0.08f)
                : Mathf.Min(1f, SwimStamina + dt * 0.15f);
            var footsteps = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (Immersion == ImmersionState.Swimming || (Immersion == ImmersionState.Wading && footsteps?.ReplacesWadingRipples != true))
            {
                _rippleTimer -= dt;
                if (_rippleTimer <= 0f) { EmitRipple(new Vector3(player.X, WeatherWaterMath.SeaLevel, player.Z)); _rippleTimer = 0.45f; }
            }
        }

        public void EmitRipple(Vector3 center)
        {
            if (_governor != null && !_governor.TryConsumeVfxBudget(0.015f, isBurstSpike: false)) return;
            for (var i = 0; i < RippleCap; i++)
                if (!_ripples[i].Active) { _ripples[i] = new WaterRipple { Center = center, Age = 0f, Life = 1.6f, Active = true }; return; }
        }

        void UpdateRipples(float dt)
        {
            for (var i = 0; i < RippleCap; i++)
            {
                if (!_ripples[i].Active) continue;
                _ripples[i].Age += dt;
                if (_ripples[i].Age >= _ripples[i].Life) _ripples[i].Active = false;
            }
        }

        void UpdateBoats(float dt)
        {
            for (var i = 0; i < BoatCount; i++)
            {
                var b = _boats[i];
                b.IsBoarded = i == _boarded;
                if (b.IsBoarded && b.Fuel > 0f)
                {
                    var previous = b.Position;
                    var (pos, speed, stopped) = WeatherWaterMath.StepBoat(b.Position, b.Yaw, b.Throttle, b.SpeedMps, dt, _groundSampler);
                    if (!stopped && _host?.Subsystems?.WorldBuilder is ZomberaSceneBuilder world && world.BoatHitsSeaStack(previous, pos))
                        (pos, speed, stopped) = (previous, 0f, true);
                    b.Position = pos; b.SpeedMps = speed;
                    if (stopped) b.Throttle = 0f;
                    b.Fuel = Mathf.Max(0f, b.Fuel - Mathf.Abs(b.Throttle) * dt * 1.5f);
                    EmitWake(b, pos - previous);
                }
                b.Position = new Vector3(b.Position.X, WeatherWaterMath.SeaLevel + Mathf.Sin((_elapsedDays + i) * 6f) * 0.08f, b.Position.Z);
            }
        }

        void EmitWake(PlayableBoat boat, Vector3 displacement)
        {
            if (MathF.Abs(boat.SpeedMps) < 0.8f || displacement.LengthSquared() < 0.000001f) return;
            float waterY = WeatherWaterMath.SeaLevel;
            bool inland = false;
            if (_host?.Subsystems?.WorldBuilder is ZomberaSceneBuilder world &&
                !world.TrySampleWaterSurface(boat.Position.X, boat.Position.Z, out waterY, out inland)) return;
            _boatWake ??= new GodotBoatWakeVfx(_root);
            _boatWake.Observe(boat.Position, displacement, boat.SpeedMps, waterY, inland);
        }

        void UpdateLightning(WeatherPreset weather, Vector2 focus, float dt, bool showChannel)
        {
            if (showChannel) _stormChannel?.Tick(dt);
            else _stormChannel?.Clear();
            if (weather == WeatherPreset.Storm)
            {
                _strikeTimer -= dt;
                if (_strikeTimer <= 0f)
                {
                    var off = new Vector2((float)(_rng.NextDouble() - 0.5), (float)(_rng.NextDouble() - 0.5)) * 400f;
                    var pos = new Vector3(focus.X + off.X, 0f, focus.Y + off.Y);
                    pos.Y = Ground(pos.X, pos.Z);
                    if (_host?.Subsystems?.WorldBuilder is ZomberaSceneBuilder world &&
                        world.TrySampleWaterSurface(pos.X, pos.Z, out var water, out _)) pos.Y = MathF.Max(pos.Y, water);
                    Strike = new LightningStrike { WorldPos = pos, FlashIntensity = 1f, ThunderDelaySec = WeatherWaterMath.ThunderDelay(off.Length()), Age = 0f, Active = true };
                    if (showChannel) (_stormChannel ??= new GodotStormChannelVfx(_root)).Strike(pos);
                    _strikeTimer = 4f + (float)_rng.NextDouble() * 6f;
                }
            }
            if (Strike.Active)
            {
                Strike.FlashIntensity = Mathf.Max(0f, Strike.FlashIntensity - dt * 6f);
                Strike.Age += dt;
                if (Strike.FlashIntensity <= 0f && Strike.Age > Strike.ThunderDelaySec) Strike.Active = false;
            }
            if (_lightning != null) { _lightning.LightEnergy = Strike.FlashIntensity * 3f; _lightning.Visible = Strike.FlashIntensity > 0.01f; }
        }

        void UpdateSeasons(WeatherPreset weather, float dt)
        {
            _elapsedDays += dt / 60f;
            Season.Current = WeatherWaterMath.SeasonForDay(_elapsedDays);
            Season.TempC = WeatherWaterMath.SeasonTempC(Season.Current);
            var wet = weather == WeatherPreset.Clear ? 0f : 1f;
            Season.Wetness = Mathf.MoveToward(Season.Wetness, wet, dt * 0.25f);
            var snowing = Season.Current == WeatherWater.Season.Winter && weather != WeatherPreset.Clear;
            Season.Snow = Mathf.Clamp(Season.Snow + (snowing ? dt * 0.1f : -dt * 0.05f), 0f, 1f);
            Season.Frost = Season.Current == WeatherWater.Season.Winter ? Mathf.Clamp(Season.Frost + dt * 0.05f, 0f, 1f) : Mathf.MoveToward(Season.Frost, 0f, dt * 0.1f);
        }



        public bool ToggleBoard(Vector2 focus)
        {
            if (_boarded >= 0) { _boats[_boarded].Throttle = 0f; _boats[_boarded].SpeedMps = 0f; _boarded = -1; return true; }
            for (var i = 0; i < BoatCount; i++)
                if (new Vector2(_boats[i].Position.X, _boats[i].Position.Z).DistanceTo(focus) <= BoardRange) { _boarded = i; return true; }
            return false;
        }

        public void Steer(float throttleDelta, float yawDelta)
        {
            if (_boarded < 0) return;
            _boats[_boarded].Throttle = Mathf.Clamp(_boats[_boarded].Throttle + throttleDelta, -1f, 1f);
            _boats[_boarded].Yaw += yawDelta;
        }

        public void Dispose()
        {
            RestoreSdfgiIfOverridden();
            _cachedWaterMats.Clear(); _cachedWaterMatIds.Clear();
            _cachedWorldEnv = null; _cachedSunLight = null; _cachedSkyFill = null; _cachedTerrainAndWater = null; _cachedStormSkyMat = null;
            ClearSeasonalContacts();
            _seasonWorld = null;
            _boatWake = null; _stormChannel = null;
            _host = null; _sceneRoot = null;
            _root?.QueueFree(); _root = null; _governor = null; _shadersVfx = null;
        }

        public SelfTestResult RunHeadlessSelfTest()
        {
            var r = new SelfTestResult();
            r.SwimOk = WeatherWaterMath.Classify(0.0f) == ImmersionState.Dry
                       && WeatherWaterMath.Classify(0.6f) == ImmersionState.Wading
                       && WeatherWaterMath.Classify(2.0f) == ImmersionState.Swimming;

            var prevGov = _governor;
            _governor = null;
            for (var i = 0; i < RippleCap; i++) _ripples[i].Active = false;
            var smoothRingOk = _rippleMm?.Mesh is TorusMesh tm && tm.Rings >= 28;
            EmitRipple(Vector3.Zero);
            r.RipplesOk = smoothRingOk && _ripples[0].Active;
            UpdateRipples(2.0f);
            r.RipplesOk &= !_ripples[0].Active;
            // Verify zero spurious idle ripples emit when no actor is actually swimming in water.
            var prevHost = _host;
            _host = null;
            _rippleTimer = 0f;
            UpdateImmersion(0.5f);
            r.RipplesOk &= !_ripples[0].Active && Immersion == ImmersionState.Dry;
            _host = prevHost;
            _governor = prevGov;

            float Sample(float x, float z) => x > 50f ? 1f : -2f;
            var (p1, s1, stop1) = WeatherWaterMath.StepBoat(new Vector3(45f, 0f, 0f), Mathf.Pi / 2f, 1f, 0f, 0.5f, Sample);
            var moved = p1.X > 45f && !stop1 && s1 > 0f;
            var (_, _, stop2) = WeatherWaterMath.StepBoat(new Vector3(49.9f, 0f, 0f), Mathf.Pi / 2f, 1f, 9f, 0.5f, Sample);
            r.BoatNavOk = moved && stop2 && Boats == 5;

            var delay = WeatherWaterMath.ThunderDelay(686f);
            r.LightningOk = Mathf.Abs(delay - 2f) < 0.01f;

            r.Seasons = WeatherWaterMath.SeasonForDay(3f) == WeatherWater.Season.Spring
                        && WeatherWaterMath.SeasonForDay(8f) == WeatherWater.Season.Summer
                        && WeatherWaterMath.SeasonForDay(16f) == WeatherWater.Season.Autumn
                        && WeatherWaterMath.SeasonForDay(24f) == WeatherWater.Season.Winter ? 4 : 0;
            var probe = new GodotBoatWakeVfx(_root);
            probe.Observe(Vector3.Zero, Vector3.Zero, 0f, 0f, false);
            probe.Tick(0.02f, Vector2.Zero);
            r.WakeOk = probe.Node.Multimesh.VisibleInstanceCount == 0;
            probe.Observe(Vector3.Zero, Vector3.Back, 5f, 0f, false);
            probe.Tick(0.02f, Vector2.Zero);
            r.WakeOk &= probe.Node.Multimesh.VisibleInstanceCount == 2;
            probe.Clear();
            probe.Node.QueueFree();
            for (var i = 0; i < RippleCap; i++) _ripples[i].Active = false;
            r.BreathOk = _coldBreath.RunResponseCheck();
            var testGov = new GodotFrameBudgetGovernor();
            bool cullOk;
            try
            {
                var snap = VfxCullSnapshot.CreateSynthetic(Vector3.Zero, Vector3.Forward, Vector3.Up, 60f, 16f / 9f, FallbackVfxCullM);
                testGov.SetCullSnapshot(in snap);
                _governor = testGov;
                cullOk = IsVfxVisible(new Vector3(0f, 0f, -20f), 1f, Vector2.Zero)
                         && !IsVfxVisible(new Vector3(0f, 0f, -75f), 1f, Vector2.Zero)
                         && !IsVfxVisible(new Vector3(0f, 0f, 12f), 1f, Vector2.Zero);
            }
            finally
            {
                _governor = prevGov;
                testGov.Free();
            }

            var atmoOk = VerifyAtmosphereCurveSelfTest();
            r.Pass = r.SwimOk && r.RipplesOk && r.BoatNavOk && r.LightningOk && r.Seasons == 4 && r.WakeOk && r.BreathOk && cullOk && atmoOk;
            return r;
        }

        private static bool VerifyAtmosphereCurveSelfTest()
        {
            var sunrise = WeatherAtmosphereCurve.Evaluate(6.5f, WeatherPreset.Clear, overWater: true);
            var noonSea = WeatherAtmosphereCurve.Evaluate(13.0f, WeatherPreset.Clear, overWater: true);
            var duskRain = WeatherAtmosphereCurve.Evaluate(18.0f, WeatherPreset.Storm, overWater: true);
            var nightRain = WeatherAtmosphereCurve.Evaluate(22.5f, WeatherPreset.Storm, overWater: true);
            var clearStreet = WeatherAtmosphereCurve.Evaluate(13.0f, WeatherPreset.Clear, overWater: false);
            var overcastStreet = WeatherAtmosphereCurve.Evaluate(15.0f, WeatherPreset.Overcast, overWater: false);

            var nightDarkerThanDusk = nightRain.AmbientEnergy < duskRain.AmbientEnergy
                && nightRain.SunEnergy < duskRain.SunEnergy
                && nightRain.WaterSkyColor.Luminance < 0.10f
                && nightRain.FogColor.Luminance < 0.08f
                && nightRain.AmbientColor.B > nightRain.AmbientColor.R
                && nightRain.FogColor.B > nightRain.FogColor.R;
            var dayOrderOk = noonSea.SunEnergy > sunrise.SunEnergy && sunrise.SunEnergy > duskRain.SunEnergy && duskRain.SunEnergy > nightRain.SunEnergy;
            var constantHazeOk = MathF.Abs(overcastStreet.FogDensity - clearStreet.FogDensity) <= 0.00010f
                && MathF.Abs(overcastStreet.VolumetricFogDensity - clearStreet.VolumetricFogDensity) <= 0.00030f
                && MathF.Abs(overcastStreet.FogSkyAffect - clearStreet.FogSkyAffect) <= 0.05f;
            return nightDarkerThanDusk && dayOrderOk && constantHazeOk;
        }

        public struct SelfTestResult
        {
            public bool Pass, SwimOk, RipplesOk, BoatNavOk, LightningOk, WakeOk, BreathOk;
            public int Seasons;
        }
    }
}
