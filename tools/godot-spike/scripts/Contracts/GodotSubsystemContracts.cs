// GodotSubsystemContracts.cs — Frozen Phase 0 subsystem interfaces, CLI option parser,
// telemetry DTO, and partial-method bootstrap for zero-conflict 2-director development
// (Claude Track A: World/QA/Rendering vs. Antigravity Track B: Actors/Combat/Interiors/Gameplay/UI/Bridge).

using System;
using System.Globalization;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotRuntimeOptions
    {
        public bool SmokeTest { get; init; }
        public string ScreenshotPath { get; init; } = "";
        public string ShotsDir { get; init; } = "";
        public string SeedOverride { get; init; } = "";
        public float? HourOverride { get; init; }
        public WeatherPreset? WeatherOverride { get; init; }
        public float? OutbreakOverride { get; init; }
        public int? HordeOverride { get; init; }
        public string CameraSpec { get; init; } = "";
        public string Scenario { get; init; } = "";
        public int BenchmarkFrames { get; init; }
        public bool DisableVsync { get; init; }
        public int BridgePort { get; init; } = 8794;
        public bool HideHud { get; init; }
        public bool FastPlaytest { get; init; }
        public bool GameStartsLab { get; init; }
        public string GameStartsLabOut { get; init; } = "";
        public bool RedPenMode { get; init; }

        public static GodotRuntimeOptions Parse(string[] args)
        {
            args ??= Array.Empty<string>();
            return new GodotRuntimeOptions
            {
                SmokeTest = HasFlag(args, "--smoke-test"),
                ScreenshotPath = GetValue(args, "--screenshot") ?? "",
                ShotsDir = GetValue(args, "--shots-dir") ?? "",
                SeedOverride = GetValue(args, "--seed") ?? "",
                HourOverride = ParseHour(GetValue(args, "--hour")),
                WeatherOverride = ParseWeather(GetValue(args, "--weather")),
                OutbreakOverride = ParseUnitFloat(GetValue(args, "--outbreak")),
                HordeOverride = ParseNonNegativeInt(GetValue(args, "--horde")),
                CameraSpec = GetValue(args, "--cam") ?? "",
                Scenario = GetValue(args, "--scenario") ?? "",
                BenchmarkFrames = ParseNonNegativeInt(GetValue(args, "--benchmark-frames")) ?? 0,
                DisableVsync = HasFlag(args, "--disable-vsync"),
                BridgePort = ParsePort(GetValue(args, "--bridge-port"), 8794),
                HideHud = HasFlag(args, "--hide-hud"),
                FastPlaytest = HasFlag(args, "--fast-playtest"),
                GameStartsLab = HasFlag(args, "--game-starts-lab"),
                GameStartsLabOut = GetValue(args, "--game-starts-lab-out") ?? "",
                RedPenMode = HasFlag(args, "--redpen-mode")
            };
        }

        public static bool TryParseCameraSpec(string spec, out float x, out float z, out float yawDeg, out float pitchDeg, out float dist)
        {
            x = z = yawDeg = pitchDeg = dist = 0f;
            if (string.IsNullOrWhiteSpace(spec)) return false;
            var parts = spec.Split(',');
            if (parts.Length < 5) return false;
            var inv = CultureInfo.InvariantCulture;
            var ok = float.TryParse(parts[0], NumberStyles.Float, inv, out x)
                && float.TryParse(parts[1], NumberStyles.Float, inv, out z)
                && float.TryParse(parts[2], NumberStyles.Float, inv, out yawDeg)
                && float.TryParse(parts[3], NumberStyles.Float, inv, out pitchDeg)
                && float.TryParse(parts[4], NumberStyles.Float, inv, out dist);
            return ok && float.IsFinite(x) && float.IsFinite(z) && float.IsFinite(yawDeg)
                && float.IsFinite(pitchDeg) && float.IsFinite(dist) && dist > 0.1f;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static string GetValue(string[] args, string flag)
        {
            var prefix = flag + "=";
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == null) continue;
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length);
                if (i < args.Length - 1 && string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return null;
        }

        private static float? ParseFloat(string raw) =>
            float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) ? v : null;

        private static float? ParseHour(string raw)
        {
            var h = ParseFloat(raw);
            if (!h.HasValue) return null;
            var wrapped = h.Value % 24f;
            return wrapped < 0f ? wrapped + 24f : wrapped;
        }

        private static float? ParseUnitFloat(string raw)
        {
            var v = ParseFloat(raw);
            return v.HasValue ? Math.Clamp(v.Value, 0f, 1f) : null;
        }

        private static int? ParseInt(string raw) =>
            int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

        private static int? ParseNonNegativeInt(string raw)
        {
            var v = ParseInt(raw);
            return v.HasValue ? Math.Max(0, v.Value) : null;
        }

        private static int ParsePort(string raw, int fallback)
        {
            var v = ParseInt(raw);
            return v.HasValue && v.Value >= 0 && v.Value <= 65535 ? v.Value : fallback;
        }

        private static WeatherPreset? ParseWeather(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return raw.Trim().ToLowerInvariant() switch
            {
                "clear" => WeatherPreset.Clear,
                "overcast" => WeatherPreset.Overcast,
                "storm" or "rain" => WeatherPreset.Storm,
                _ => null
            };
        }
    }

    public struct GodotPerfSnapshot
    {
        public double SmoothedFps;
        public double FrameMs;
        public double SimStepMs;
        public long FixedTick;
        public int Buildings;
        public int LoadedKits;
        public int RoadTris;
        public int Cars;
        public int LoadedVehicleGlbs;
        public int Peds;
        public int Zombies;
        public int Squad;
        public int ExtraStressZombies;
        public int InteriorProps;
        public int InteriorSockets;
        public int JoltColliders;
        public double LastNavBakeMs;
        public int DrawCalls;
        public float VramMb;
        public float SimHours;
        public string ClockText;
        public int DayNumber;
        public string OutbreakPhase;
        public WeatherPreset Weather;
        public bool HighGfx;
        public bool Paused;
        public string SeedLabel;
        public bool PlayerGlbLoaded;
    }

    public interface IGodotWorldBuilder
    {
        int RoadTriangleCount { get; }
        int RoadJunctionCount { get; }
        int RenderedBuildingCount { get; }
        int LoadedKitCount { get; }
        Vector2 ComputeCityFocus(LoadedWorldSimScene scene);
        void BuildLightingAndSky(Node3D parent);
        void BuildWorld(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, Vector2 focus);
        void UpdateStreaming(Vector2 focusXZ, float dt);
        void ApplyAtmosphere(float simHours, WeatherPreset weather, Vector3? focusPos = null);
        void ApplyGraphicsPreset(bool highQuality);
        void SetBuildingRoofCutaway(int buildingIndex, int maxVisibleFloor);
        void SetBuildingProxyExcluded(int buildingIndex, bool excluded) { }
        void TriggerVfxEvent(string kind, Vector3 worldPos, float scale = 1f);
    }

    public interface IGodotActorSystem
    {
        bool PlayerGlbLoaded { get; }
        int ExtraStressZombies { get; set; }
        int LoadedVehicleGlbCount { get; }
        Node3D PlayerRoot { get; }
        void Initialize(Node3D parent, ZomberaAssetPaths paths);
        void SyncFrame(GameSimFrame frame, WorldTerrainSampler terrain, float timeSec);
    }

    public interface IGodotInteriorSystem
    {
        int ResolvedPropCount { get; }
        int ActiveSocketCount { get; }
        int ActiveCutawayBuildingIndex { get; }
        void Initialize(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, IGodotWorldBuilder world);
        void Update(Vector2 focusXZ, float cameraDist, GameSimFrame frame, float dt);
    }

    public interface IGodotCombatSystem
    {
        bool CombatAssetsLoaded { get; }
        void Initialize(Node3D parent, ZomberaAssetPaths paths, IGodotActorSystem actors, IGodotWorldBuilder world);
        void Update(GameSimFrame frame, float dt);
        void SetShowcaseScenario(string scenarioName, Vector3 anchorPos);
    }

    public interface IGodotGameplaySystem
    {
        int JoltColliderCount { get; }
        double LastNavBakeMs { get; }
        void Initialize(Node3D parent, LoadedWorldSimScene scene, GameSimWorldHost simHost, ZomberaCameraController camera, IGodotActorSystem actors);
        void HandleInput(InputEvent ev);
        void Update(GameSimFrame frame, float dt);
    }

    public interface IGodotQaHarness
    {
        bool IsActive { get; }
        void Initialize(ZomberaMain host, GodotRuntimeOptions options);
        void OnFrame(double delta, in GodotPerfSnapshot snapshot);
    }

    public interface IGodotControlBridge
    {
        void Start(ZomberaMain host, int port);
        void PollMainThread();
        void Stop();
    }

    public sealed class GodotSubsystemRegistry
    {
        public IGodotWorldBuilder WorldBuilder { get; set; } = new ZomberaSceneBuilder();
        public IGodotActorSystem ActorSystem { get; set; } = new ZomberaEntityRenderer();
        public IGodotInteriorSystem InteriorSystem { get; set; } = new NullInteriorSystem();
        public IGodotCombatSystem CombatSystem { get; set; } = new NullCombatSystem();
        public IGodotGameplaySystem GameplaySystem { get; set; } = new NullGameplaySystem();
        public IGodotQaHarness QaHarness { get; set; } = new NullQaHarness();
        public IGodotControlBridge ControlBridge { get; set; } = new NullControlBridge();
    }

    /// <summary>
    /// Partial registration hub so Claude (Track A) and Antigravity (Track B) plug in their
    /// implementations in strictly disjoint files without ever touching ZomberaMain.cs.
    /// </summary>
    public static partial class GodotSubsystemBootstrap
    {
        public static GodotSubsystemRegistry CreateDefault()
        {
            var reg = new GodotSubsystemRegistry();
            RegisterWorldAndQa(reg);
            RegisterActorsAndGameplay(reg);
            return reg;
        }

        // Implemented by Claude Marathon Director in scripts/World/GodotSubsystemBootstrap.Claude.cs
        static partial void RegisterWorldAndQa(GodotSubsystemRegistry registry);

        // Implemented by Antigravity Director in scripts/Actors/GodotSubsystemBootstrap.Antigravity.cs
        static partial void RegisterActorsAndGameplay(GodotSubsystemRegistry registry);
    }

    internal sealed class NullInteriorSystem : IGodotInteriorSystem
    {
        public int ResolvedPropCount => 0;
        public int ActiveSocketCount => 0;
        public int ActiveCutawayBuildingIndex => -1;
        public void Initialize(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, IGodotWorldBuilder world) { }
        public void Update(Vector2 focusXZ, float cameraDist, GameSimFrame frame, float dt) { }
    }

    internal sealed class NullCombatSystem : IGodotCombatSystem
    {
        public bool CombatAssetsLoaded => false;
        public void Initialize(Node3D parent, ZomberaAssetPaths paths, IGodotActorSystem actors, IGodotWorldBuilder world) { }
        public void Update(GameSimFrame frame, float dt) { }
        public void SetShowcaseScenario(string scenarioName, Vector3 anchorPos) { }
    }

    internal sealed class NullGameplaySystem : IGodotGameplaySystem
    {
        public int JoltColliderCount => 0;
        public double LastNavBakeMs => 0.0;
        public void Initialize(Node3D parent, LoadedWorldSimScene scene, GameSimWorldHost simHost, ZomberaCameraController camera, IGodotActorSystem actors) { }
        public void HandleInput(InputEvent ev) { }
        public void Update(GameSimFrame frame, float dt) { }
    }

    internal sealed class NullQaHarness : IGodotQaHarness
    {
        public bool IsActive => false;
        public void Initialize(ZomberaMain host, GodotRuntimeOptions options) { }
        public void OnFrame(double delta, in GodotPerfSnapshot snapshot) { }
    }

    internal sealed class NullControlBridge : IGodotControlBridge
    {
        public void Start(ZomberaMain host, int port) { }
        public void PollMainThread() { }
        public void Stop() { }
    }
}
