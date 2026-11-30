// GameSimService.cs — Hosts live per-seed GameSimWorldHost sessions, serves /game-sim/*
// static files, handles Unity-compatible tuning JSON export/import, and executes live G1-G6 parity gates.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Zombera.Sim;
using Zombera.Sim.Nav;
using Zombera.Sim.Runtime;
using Zombera.Sim.Squad;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Services;

public sealed partial class GameSimService
{
    private static readonly Regex SeedIdRx = new(@"^seed-\d{1,3}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static readonly Dictionary<string, string> AppMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml"
    };

    private sealed record CachedHost(string Stamp, GameSimWorldHost Host);

    private readonly HubOptions _options;
    private readonly WorldViewerService _worldViewer;
    private readonly ConcurrentDictionary<string, CachedHost> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _loadGate = new();

    public GameSimService(HubOptions options, WorldViewerService worldViewer)
    {
        _options = options;
        _worldViewer = worldViewer;
    }

    public StaticFileResult ResolveAppFile(string? relPath)
    {
        var baseRoot = Path.Combine(_options.Config.RepoRoot, "scripts", "orch", "game-sim");
        if (!Directory.Exists(baseRoot))
            return new(false, 404, "game-sim app missing", null, null, null);
        var clean = (relPath ?? "").Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(clean)) clean = "index.html";
        if (clean.Contains("..", StringComparison.Ordinal) || clean.IndexOfAny([':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "game-sim: invalid path", null, null, null);
        var full = Path.GetFullPath(Path.Combine(baseRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        var normRoot = Path.GetFullPath(baseRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            return new(false, 400, "game-sim: path outside app", null, null, null);
        if (!File.Exists(full))
            return new(false, 404, "game-sim: file not found", null, null, null);
        if (!AppMimes.TryGetValue(Path.GetExtension(full), out var mime))
            return new(false, 403, "game-sim: file type not allowed", null, null, null);
        var fi = new FileInfo(full);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
        return new(true, 200, null, mime, full, etag);
    }

    public StaticFileResult ResolveGameSimAsset(string? fileName)
    {
        var clean = (fileName ?? "").Trim();
        if (string.IsNullOrEmpty(clean) || clean.Contains("..", StringComparison.Ordinal)
            || clean.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "game-sim: invalid asset name", null, null, null);
        var isGlb = clean.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);
        var isJson = clean.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        if (!isGlb && !isJson)
            return new(false, 403, "game-sim: asset type not allowed", null, null, null);
        var root = Path.Combine(_options.Config.RepoRoot, "artifacts", "orch", "gamesim-assets");
        var full = Path.GetFullPath(Path.Combine(root, clean));
        if (!File.Exists(full))
            return new(false, 404, "game-sim: asset not found", null, null, null);
        var fi = new FileInfo(full);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
        return new(true, 200, null, isGlb ? "model/gltf-binary" : "application/json; charset=utf-8", full, etag);
    }

    public StaticFileResult ResolveVehicleGlb(string? fileName)
    {
        var clean = (fileName ?? "").Trim();
        if (string.IsNullOrEmpty(clean) || clean.Contains("..", StringComparison.Ordinal)
            || clean.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "game-sim: invalid vehicle asset name", null, null, null);
        var isGlb = clean.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);
        var isJson = string.Equals(clean, "catalog.json", StringComparison.OrdinalIgnoreCase);
        if (!isGlb && !isJson)
            return new(false, 403, "game-sim: vehicle asset type not allowed", null, null, null);
        var root = Path.Combine(_options.Config.RepoRoot, "artifacts", "orch", "gamesim-assets", "vehicles");
        var full = Path.GetFullPath(Path.Combine(root, clean));
        if (!File.Exists(full))
            return new(false, 404, "game-sim: vehicle asset not found", null, null, null);
        var fi = new FileInfo(full);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
        return new(true, 200, null, isGlb ? "model/gltf-binary" : "application/json; charset=utf-8", full, etag);
    }

    public (int Code, object Body) Step(string seedId, GameSimStepRequest? req)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        return (200, host.Step(req ?? new GameSimStepRequest()));
    }

    public (int Code, object Body) GetBuildingDetail(string seedId, int buildingIdx, float camX, float camZ)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        var b = host.GetBuildingDetail(buildingIdx, camX, camZ);
        return b is null ? (404, new { ok = false, error = "building out of range" }) : (200, new { ok = true, seedId, building = b });
    }

    public (int Code, object Body) GetTuning(string seedId)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        var tuning = host?.GetTuning() ?? new ZomberaOrchHub.WorldSim.GameSimTuning();
        return (200, BuildTuningEnvelope(seedId, tuning));
    }

    public (int Code, object Body) SetTuning(string seedId, ZomberaOrchHub.WorldSim.GameSimTuning? tuning)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        var updated = host.UpdateTuning(tuning ?? new ZomberaOrchHub.WorldSim.GameSimTuning());
        return (200, BuildTuningEnvelope(seedId, updated));
    }

    private bool TryComputeSeedStamp(string seedId, out string stamp, out string updatedUtc, out int errCode, out object errBody)
    {
        stamp = ""; updatedUtc = ""; errCode = 200; errBody = new { ok = true };
        if (!IsValidSeedId(seedId)) { errCode = 400; errBody = new { ok = false, error = "invalid seed id" }; return false; }
        var dir = _worldViewer.ResolveSeedSceneDir(seedId);
        if (string.IsNullOrEmpty(dir)) { errCode = 404; errBody = new { ok = false, error = $"world scene not found for {seedId}" }; return false; }
        var scenePath = Path.Combine(dir, "scene.json");
        var terrainPath = Path.Combine(dir, "terrain.bin");
        if (!File.Exists(scenePath)) { errCode = 404; errBody = new { ok = false, error = "scene.json missing" }; return false; }
        var sfi = new FileInfo(scenePath);
        var tfi = File.Exists(terrainPath) ? new FileInfo(terrainPath) : null;
        stamp = $"{sfi.Length}:{sfi.LastWriteTimeUtc.Ticks}:{(tfi?.Length ?? 0)}:{(tfi?.LastWriteTimeUtc.Ticks ?? 0)}";
        updatedUtc = sfi.LastWriteTimeUtc.ToString("o");
        return true;
    }

    public (int Code, object Body) GetSeedStamp(string seedId)
    {
        return TryComputeSeedStamp(seedId, out var stamp, out var updatedUtc, out var errCode, out var errBody)
            ? (200, new { ok = true, seedId, stamp, updatedUtc })
            : (errCode, errBody);
    }

    public (int Code, object Body) ReloadSeed(string seedId, WorldScenePacker? packer)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        packer?.InvalidateSeed(seedId);
        _hosts.TryRemove(seedId, out _);
        if (!TryComputeSeedStamp(seedId, out var stamp, out var updatedUtc, out var errCode, out var errBody))
            return (errCode, errBody);
        var host = TryGetOrCreate(seedId);
        return host is null
            ? (404, new { ok = false, error = $"world scene not found for {seedId}" })
            : (200, new { ok = true, reloaded = true, seedId, stamp, updatedUtc, roads = host.Scene.Polylines.Count, buildings = host.Scene.Buildings.Count });
    }

    public (int Code, object Body) RunRoadAudit(string seedId, float? focusX, float? focusZ, float radiusMeters)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        ResolveDefaultFocus(host.Scene, focusX, focusZ, out var fx, out var fz);
        var rpt = RoadAuditEngine.Analyze(seedId, host.Scene, fx, fz, radiusMeters);
        return (200, rpt);
    }

    public (int Code, object Body) RunRoadProbe(string seedId, float? focusX, float? focusZ, float radiusMeters, int ticks)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        ResolveDefaultFocus(host.Scene, focusX, focusZ, out var fx, out var fz);
        var rpt = RoadDrivabilityProbe.Run(seedId, host.Scene, fx, fz, radiusMeters, ticks);
        return (200, rpt);
    }

    public (int Code, byte[]? Bytes, int Tris, int Junctions, int Roads) BuildRoadMeshBinary(
        string seedId, float? focusX, float? focusZ, float radiusMeters)
    {
        if (!IsValidSeedId(seedId)) return (400, null, 0, 0, 0);
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, null, 0, 0, 0);
        ResolveDefaultFocus(host.Scene, focusX, focusZ, out var fx, out var fz);
        var bytes = RoadMeshStreamBuilder.BuildBinary(host.Scene, fx, fz, radiusMeters, out var tris, out var junc, out var rds);
        return (200, bytes, tris, junc, rds);
    }

    private static void ResolveDefaultFocus(LoadedWorldSimScene scene, float? fx, float? fz, out float outX, out float outZ)
    {
        if (fx.HasValue && fz.HasValue && float.IsFinite(fx.Value) && float.IsFinite(fz.Value))
        {
            outX = fx.Value; outZ = fz.Value; return;
        }
        var namedCity = scene.Cities
            .FirstOrDefault(c => c.Settlement.Name != null && c.Settlement.Name.StartsWith("City_", StringComparison.OrdinalIgnoreCase))
            ?? scene.Cities.FirstOrDefault(c => c.Settlement.Name != null && c.Settlement.Name.StartsWith("Metropolis", StringComparison.OrdinalIgnoreCase))
            ?? scene.Cities.OrderByDescending(c => c.ResidentCount).FirstOrDefault();
        if (namedCity != null) { outX = namedCity.Settlement.CenterX; outZ = namedCity.Settlement.CenterZ; return; }
        outX = 0f; outZ = 0f;
    }

    public object GetParityGates()
    {
        var repo = _options.Config.RepoRoot;
        var simDir = Path.Combine(repo, "Assets", "01_Game", "00_Framework", "Sim");
        var simAsmdefs = Directory.Exists(simDir) ? Directory.GetFiles(simDir, "*.asmdef", SearchOption.AllDirectories) : [];
        var simFiles = Directory.Exists(simDir) ? Directory.GetFiles(simDir, "*.cs", SearchOption.AllDirectories).Length : 0;
        var g1Pass = simAsmdefs.Length > 0 && simAsmdefs.All(f => File.ReadAllText(f).Contains("\"noEngineReferences\": true", StringComparison.OrdinalIgnoreCase));

        var simHostProj = Path.Combine(repo, "tools", "offline-world", "simhost", "SimCore.csproj");
        var g2Txt = File.Exists(simHostProj) ? File.ReadAllText(simHostProj) : "";
        var g2Pass = g2Txt.Contains("netstandard2.1", StringComparison.OrdinalIgnoreCase) && g2Txt.Contains("<LangVersion>9</LangVersion>", StringComparison.OrdinalIgnoreCase);

        var g3Script = Path.Combine(repo, "tools", "offline-world", "simhost", "Test-G3Lint.ps1");
        var shimsGone = !File.Exists(Path.Combine(repo, "tools", "offline-world", "sandbox", "Sim", "ProductShims.cs"))
            && !File.Exists(Path.Combine(repo, "tools", "offline-world", "sandbox", "Sim", "UnityShims.cs"))
            && !File.Exists(Path.Combine(repo, "tools", "offline-world", "sandbox", "Squad", "FormationRules.cs"));
        var g3Pass = File.Exists(g3Script) && shimsGone;

        var (g4Pass, g4Hash) = RunGateG4DeterminismCheck();
        var (g5Pass, g5Hash, g5Ports) = RunGateG5ReplayCheck();
        var (g6Pass, g6Report) = RunGateG6NavCheck();

        var sandboxDll = Path.Combine(repo, "tools", "offline-world", "sandbox", ".build", "current", "Sandbox.dll");

        return new
        {
            ok = true,
            checkedUtc = DateTime.UtcNow.ToString("o"),
            sharedSimRootExists = Directory.Exists(simDir),
            sharedSimFileCount = simFiles,
            gates = new object[]
            {
                new { id = "G1", name = "Unity Compiler Wall", status = g1Pass ? "pass" : "pending", detail = g1Pass ? $"{simAsmdefs.Length} Sim asmdef ({simFiles} .cs files) with noEngineReferences: true" : "Sim asmdef missing" },
                new { id = "G2", name = "Same Toolchain (netstandard2.1 / C# 9)", status = g2Pass ? "pass" : "pending", detail = g2Pass ? "SimCore.csproj globs Sim/**/*.cs at netstandard2.1 / C# 9" : "SimCore.csproj mismatch" },
                new { id = "G3", name = "Zero Copies / Zero Shims Lint", status = g3Pass ? "pass" : "pending", detail = g3Pass ? "Test-G3Lint.ps1 active; ProductShims, UnityShims, and Squad mirror retired" : "Shims still present" },
                new { id = "G4", name = "Same-Host Golden Hash Parity", status = g4Pass ? "pass" : "fail", detail = $"Twin-run deterministic StateHash #{g4Hash} (seed 42, 40 ticks, EditMode pair ready)" },
                new { id = "G5", name = "Recorded-Port Playtest Replay", status = g5Pass ? "pass" : "fail", detail = $"Recorded {g5Ports} LOS port calls -> byte-identical replay IntentHash #{g5Hash}" },
                new { id = "G6", name = "Nav & Occlusion Tolerance", status = g6Pass ? "pass" : "fail", detail = $"ZnmNavQuery A* + funnel: {g6Report.ReachabilityMatches}/{g6Report.TotalPairs} reach match, mean err {g6Report.MeanLengthErrorRatio:P1}" }
            },
            sandboxLauncherPresent = File.Exists(sandboxDll)
        };
    }

    private static (bool Pass, string Hash) RunGateG4DeterminismCheck()
    {
        static uint RunOnce()
        {
            var mesh = ZnmNavMesh.BuildFromGrid(-30f, -30f, 6f, 10, 10, null, null);
            var w = new GameSimWorld(42, null, new ZnmNavQuery(mesh));
            w.SetPlayerPosition(new SimVec3(0f, 0f, 0f));
            w.SpawnDefaultSquad(3);
            w.Doors.RegisterDoor(1, "house:1", 0, new SimVec3(4f, 0f, 4f), true, 60f);
            w.SpawnZombie(new SimVec3(12f, 0f, 8f), 180f);
            w.ScheduleTurn("g4-civ-1", new SimVec3(-6f, 0f, 5f), 0f, 7);
            w.SetOutbreakOverride(0.45f);
            w.IssueSquadOrder(SimSquadOrderKind.AttackMove, new SimVec3(6f, 0f, 4f), SimFormationType.Wedge);
            GameSimTickSummary last = default;
            for (var i = 0; i < 40; i++) last = w.StepOneTick();
            return last.StateHash;
        }
        var a = RunOnce();
        var b = RunOnce();
        return (a == b && a != 0, a.ToString("x8"));
    }

    private static (bool Pass, string IntentHash, int Ports) RunGateG5ReplayCheck()
    {
        var trace = new RecordedPortTrace();
        static GameSimWorld MakeWorld()
        {
            var mesh = ZnmNavMesh.BuildFromGrid(-24f, -24f, 6f, 8, 8, null, null);
            var w = new GameSimWorld(77, null, new ZnmNavQuery(mesh));
            w.SetPlayerPosition(new SimVec3(0f, 0f, 0f));
            w.SpawnDefaultSquad(2);
            w.SpawnZombie(new SimVec3(8f, 0f, 2f), 270f);
            w.SetOutbreakOverride(0.5f);
            return w;
        }
        var recWorld = MakeWorld();
        recWorld.AttachPortRecorder(trace);
        GameSimTickSummary recLast = default;
        for (var i = 0; i < 20; i++) recLast = recWorld.StepOneTick();

        trace.Rewind();
        var repWorld = MakeWorld();
        repWorld.AttachPortReplayer(trace);
        GameSimTickSummary repLast = default;
        for (var i = 0; i < 20; i++) repLast = repWorld.StepOneTick();

        return (recLast.IntentHash == repLast.IntentHash && trace.Count > 0, repLast.IntentHash.ToString("x8"), trace.Count);
    }

    private static (bool Pass, NavParityReport Report) RunGateG6NavCheck()
    {
        var fine = ZnmNavMesh.BuildFromGrid(-30f, -30f, 5f, 12, 12, null, (x, z) => x > -4f && x < 4f && z > -2f && z < 8f);
        var coarse = ZnmNavMesh.BuildFromGrid(-30f, -30f, 6f, 10, 10, null, (x, z) => x > -4f && x < 4f && z > -2f && z < 8f);
        var pairs = new (SimVec3, SimVec3)[]
        {
            (new SimVec3(-16f, 0f, 2f), new SimVec3(16f, 0f, 2f)),
            (new SimVec3(-20f, 0f, -18f), new SimVec3(18f, 0f, 18f)),
            (new SimVec3(0f, 0f, -15f), new SimVec3(0f, 0f, 18f)),
            (new SimVec3(-12f, 0f, 14f), new SimVec3(14f, 0f, -12f))
        };
        var report = NavParityEvaluator.Evaluate(new ZnmNavQuery(fine), new ZnmNavQuery(coarse), pairs, -1, 0.15f);
        return (report.Passed, report);
    }

    private static object BuildTuningEnvelope(string seedId, ZomberaOrchHub.WorldSim.GameSimTuning tuning)
    {
        var json = JsonSerializer.Serialize(tuning, JsonOpts);
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..12].ToLowerInvariant();
        return new { ok = true, seedId, contentHash = sha, tuning };
    }

    public LoadedWorldSimScene? GetConditionedScene(string seedId) =>
        IsValidSeedId(seedId) ? TryGetOrCreate(seedId)?.Scene : null;

    private GameSimWorldHost? TryGetOrCreate(string seedId)
    {
        var sceneDir = _worldViewer.ResolveSeedSceneDir(seedId);
        if (string.IsNullOrEmpty(sceneDir)) return null;
        var sceneJson = Path.Combine(sceneDir, "scene.json");
        var terrainBin = Path.Combine(sceneDir, "terrain.bin");
        if (!File.Exists(sceneJson) || !File.Exists(terrainBin)) return null;

        var fi = new FileInfo(sceneJson);
        var stamp = $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}";
        if (_hosts.TryGetValue(seedId, out var cached) && cached.Stamp == stamp) return cached.Host;

        lock (_loadGate)
        {
            if (_hosts.TryGetValue(seedId, out cached) && cached.Stamp == stamp) return cached.Host;
            var loaded = WorldSimSceneLoader.Load(sceneJson, terrainBin);
            var host = new GameSimWorldHost(seedId, loaded);
            host.AttachPlaytestCatalog(GetOrLoadCatalog());
            _hosts[seedId] = new CachedHost(stamp, host);
            return host;
        }
    }

    private static bool IsValidSeedId(string? id) => !string.IsNullOrWhiteSpace(id) && SeedIdRx.IsMatch(id.Trim());
}
