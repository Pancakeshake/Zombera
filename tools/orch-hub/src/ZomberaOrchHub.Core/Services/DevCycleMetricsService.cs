using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record DevCycleStepDto(
    string Id,
    string Kind,
    string Label,
    string Tool,
    string Icon,
    string[] Scripts,
    double AvgSec,
    string AvgText,
    bool Measured,
    string Detail,
    bool LoopsBack = false);

public sealed record DevCycleDto(
    string Id,
    string SystemId,
    string Name,
    string Env,
    string Icon,
    string Gate,
    string MatchRegex,
    double AvgLoopSec,
    string LoopSpeedText,
    bool Measured,
    int SampleCount,
    string LastRunUtc,
    string LastStatus,
    string EntryCommand,
    string DocPath,
    string[] NeverDo,
    DevCycleStepDto[] Steps,
    string[]? SubSystems = null);

public sealed record GameSystemDefDto(
    string Id,
    string Label,
    string Icon,
    string Description,
    string Keywords);

public sealed record DevCyclesPayloadDto(
    bool Ok,
    string GeneratedUtc,
    GameSystemDefDto[] Systems,
    DevCycleDto[] Cycles);

/// <summary>
/// Builds Zombera's Game Systems -> Development Cycles catalog fused with real measured step &amp; loop
/// timings from on-disk pipeline artifacts (prop-bake, world-pipeline, road-regression, jobs, assets.json).
/// Read-only; never touches Assets/ or Unity.
/// </summary>
public sealed partial class DevCycleMetricsService
{
    private readonly HubOptions _options;
    private readonly object _gate = new();
    private DevCyclesPayloadDto? _cached;
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(15);

    public DevCycleMetricsService(HubOptions options)
    {
        _options = options;
    }

    public DevCyclesPayloadDto GetSnapshot(bool forceRefresh = false)
    {
        lock (_gate)
        {
            if (!forceRefresh && _cached is not null && (DateTime.UtcNow - _cachedAtUtc) < CacheTtl)
                return _cached;

            _cached = BuildSnapshot();
            _cachedAtUtc = DateTime.UtcNow;
            return _cached;
        }
    }

    private DevCyclesPayloadDto BuildSnapshot()
    {
        var repo = _options.Config.RepoRoot;
        var propStats = ReadPropBakeStats(repo);
        var worldJob = ReadLastWorldJob(repo);
        var roadStats = ReadRoadRegressionStats(repo);
        var offlineStats = ReadOfflineLabStats();
        var recipes = ReadAssetRecipes(repo);

        var systems = BuildSystems();
        var cycles = BuildCycles(propStats, worldJob, roadStats, offlineStats, recipes);

        return new DevCyclesPayloadDto(
            Ok: true,
            GeneratedUtc: DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Systems: systems,
            Cycles: cycles);
    }

    private static GameSystemDefDto[] BuildSystems() =>
    [
        new("world", "World Gen, Roads & Terrain", "unity", "Offline 2D/3D World Lab parent (Terrain, Roads, Buildings, Props, Road QA) & Unity World Builder (203 Editor scripts)", "wb-par|wb-opt|worldbuilder|world_gen|citypipeline|cityphases|road-audit|road-probe|terrain|heightmap|highway|river|coastal|cliff|navmesh|kerb"),
        new("gamesim", "Game Sim & Playtest QA", "antigravity", "3D WebGL Game Sim, shared SimCore G1-G6 parity, DeepSeek Lab & Unity PlayMode boot/perf QA", "game-sim|game-identical|simcore|parity|playtest|playerspawner|worldmanager|pink.*shader|urp.*material"),
        new("props", "Props, Kits & Vehicles", "blender", "Prop Conversion Bakery (Decimate/Triage, NO Quad Remesher), procedural Blender kits & Blender->URP vehicles", "prop-conversion|condran_game_ready|prop_bake|run_convert|cgaxis|arch-viz|blender kits|fence-kit|wall-rail|riprap|run_car_pipeline|stylized.*vehicle"),
        new("buildings", "Modular Building Generator", "unity", "Unity Modular Building Generator (houses, hospitals, clinics, fire stations, shops), Roof Correction, room packers & Building Viewer", "house-kit|modular.*(house|building)|house.*generator|building.*generator|roof.*correction|building-viewer|indoorlayout|streamedcitycatalog|housechunk"),
        new("characters", "Characters, Garments & UMA", "blender", "Unity UMA & Item Pipeline (UmaContent/UmaExport), Fitting Blender + Quad Remesher clothes fit (UMA Hold) & 5-stage zombie retopo", "itempipeline|itemscatalog|umacontent|umaexport|umacivilian|garment|shirt|hoodie|jacket|wardrobe|outfit|complete-asset|clothes-fit|quad.*remesher|retopo|nurse|uma_male|uma_female|armature"),
        new("combat", "RTS Squads, Zombies & Combat", "claude", "RTS squad orders, zombie hordes, faction diplomacy, combat/stealth AI & UAL->UMA anim/weapons", "rts|squad|attack-move|horde|faction|diplomacy|raider|combat|melee|stealth|ual|clip.*baker|weapon"),
        new("survival", "Survival, Base Building & Save", "unity", "Player base building & power grid (07_Building), inventory/crafting/looting (06_Inventory), farming & SaveSystem", "base.*build|turret|electricity|power.*grid|barricade|inventory|backpack|craft|bandage|loot|farming|crop|save.*system|saveprovider|persistence"),
        new("ui-audio", "UI, HUD, Audio & Atmosphere", "codex", "WorldHUDController, Character Creator UI, menus (08_UI), Audio/SFX & Enviro 3 weather/lighting", "worldhud|hotbar|character.*creator|main.*menu|hud|fmod|audiomanager|sfx|gunshot|groan|enviro|weather|rain|atmosphere"),
        new("orch-dev", "Orchestrator & Tooling", "antigravity", "Grand Orchestrator Hub, Workflow Playground, Prompt Builder, Link PC & DeepSeek Bridge", "orch-dev|orchestrator|orch-hub|zomberaorchhub|playground|prompt.*builder|link pc|remoteagent|deepseek.*bridge|fleet")
    ];

    private static DevCycleDto BuildCycle(
        string id, string sysId, string name, string env, string icon, string gate, string matchRx,
        bool measured, int samples, string lastUtc, string lastStatus,
        string entryCmd, string docPath, string[] neverDo, DevCycleStepDto[] steps,
        string[]? subSystems = null)
    {
        var loopSec = 0.0;
        for (var i = 0; i < steps.Length; i++) loopSec += Math.Max(0.0, steps[i].AvgSec);
        return new DevCycleDto(
            id, sysId, name, env, icon, gate, matchRx,
            Math.Round(loopSec, 2), FormatDuration(loopSec),
            measured, samples, lastUtc, lastStatus,
            entryCmd, docPath, neverDo, steps, subSystems ?? []);
    }

    private static DevCycleStepDto Step(
        string id, string kind, string label, string tool, string icon,
        string[] scripts, double avgSec, bool measured, string detail, bool loopsBack = false) =>
        new(id, kind, label, tool, icon, scripts, Math.Round(avgSec, 2), FormatDuration(avgSec), measured, detail, loopsBack);

    public static string FormatDuration(double sec)
    {
        if (!double.IsFinite(sec) || sec <= 0.001) return "0s";
        if (sec < 1.0) return $"{Math.Round(sec * 1000.0).ToString("0", CultureInfo.InvariantCulture)}ms";
        if (sec < 60.0) return sec < 10.0
            ? $"{sec.ToString("0.0", CultureInfo.InvariantCulture)}s"
            : $"{Math.Round(sec).ToString("0", CultureInfo.InvariantCulture)}s";
        if (sec < 3600.0)
        {
            var mins = sec / 60.0;
            return mins < 10.0
                ? $"{mins.ToString("0.0", CultureInfo.InvariantCulture)}m"
                : $"{Math.Round(mins).ToString("0", CultureInfo.InvariantCulture)}m";
        }
        var hrs = Math.Floor(sec / 3600.0);
        var remM = Math.Round((sec % 3600.0) / 60.0);
        return $"{hrs.ToString("0", CultureInfo.InvariantCulture)}h {remM.ToString("0", CultureInfo.InvariantCulture)}m";
    }

    private sealed record PropBakeStats(double MeanSec, int TotalCount, int PassCount, string LastUtc);
    private sealed record WorldJobStats(double TotalSec, bool Ok, string LastUtc, int StageCount, bool Found);
    private sealed record RoadRegStats(double AuditSec, double ProbeSec, double PackSec, int RunCount, int LastHealth, int LastDrivability, string LastUtc);
    private sealed record OfflineLabStats(bool Active, int RunCount, double EstCycleSec, string LastUtc);
    private sealed record RecipeInfo(string Entry, string[] NeverDo);

    private static PropBakeStats ReadPropBakeStats(string repo)
    {
        var path = Path.Combine(repo, "artifacts", "prop-bake", "_pipeline-pilot", "convert-progress.json");
        if (!File.Exists(path)) return new(55.0, 0, 0, "");
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            double sum = 0; int timed = 0, total = 0, passed = 0; double maxFin = 0;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                total++;
                if (prop.Value.TryGetProperty("pass", out var pEl) && pEl.ValueKind == JsonValueKind.True) passed++;
                if (prop.Value.TryGetProperty("seconds", out var sEl) && sEl.TryGetDouble(out var sec) && sec > 0.1 && sec < 3600)
                { sum += sec; timed++; }
                if (prop.Value.TryGetProperty("finished", out var fEl) && fEl.TryGetDouble(out var fin) && fin > maxFin)
                    maxFin = fin;
            }
            var mean = timed > 0 ? sum / timed : 55.0;
            var fi = new FileInfo(path);
            return new(mean, total, passed, fi.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        }
        catch { return new(55.0, 0, 0, ""); }
    }

    private static WorldJobStats ReadLastWorldJob(string repo)
    {
        var path = Path.Combine(repo, "artifacts", "jobs", "last-job.txt");
        if (!File.Exists(path)) return new(840.0, true, "", 0, false);
        try
        {
            var lines = File.ReadAllLines(path);
            string job = "", finished = ""; bool ok = false; double totalMs = 0; int stages = 0;
            var inDetails = false;
            foreach (var raw in lines)
            {
                var line = raw.Trim().TrimStart('\uFEFF');
                if (line.StartsWith("---", StringComparison.Ordinal)) { inDetails = true; continue; }
                if (!inDetails)
                {
                    if (line.StartsWith("job=", StringComparison.OrdinalIgnoreCase)) job = line[4..];
                    else if (line.StartsWith("ok=", StringComparison.OrdinalIgnoreCase)) ok = line.EndsWith("true", StringComparison.OrdinalIgnoreCase);
                    else if (line.StartsWith("totalMs=", StringComparison.OrdinalIgnoreCase)) double.TryParse(line[8..], NumberStyles.Float, CultureInfo.InvariantCulture, out totalMs);
                    else if (line.StartsWith("finishedUtc=", StringComparison.OrdinalIgnoreCase)) finished = line[12..];
                }
                else if (line.Contains("stage=", StringComparison.OrdinalIgnoreCase)) stages++;
            }
            var isWorld = job.Contains("world", StringComparison.OrdinalIgnoreCase);
            var sec = (isWorld && totalMs > 1000) ? totalMs / 1000.0 : 840.0;
            return new(sec, ok, finished, stages, isWorld && totalMs > 1000);
        }
        catch { return new(840.0, true, "", 0, false); }
    }

    private static RoadRegStats ReadRoadRegressionStats(string repo)
    {
        var dir = Path.Combine(repo, "artifacts", "orch", "road-regression");
        if (!Directory.Exists(dir)) return new(0.2, 0.38, 12.0, 0, 0, 0, "");
        try
        {
            var files = Directory.GetFiles(dir, "scorecard.json", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).Take(20).ToArray();
            if (files.Length == 0) return new(0.2, 0.38, 12.0, 0, 0, 0, "");
            double auditSum = 0, probeSum = 0; int n = 0, lastH = 0, lastD = 0; string lastUtc = "";
            foreach (var f in files)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var root = doc.RootElement;
                if (root.TryGetProperty("audit", out var a))
                {
                    if (a.TryGetProperty("computeMs", out var cm) && cm.TryGetDouble(out var ms)) auditSum += ms / 1000.0;
                    if (n == 0 && a.TryGetProperty("healthScore", out var hs)) lastH = hs.GetInt32();
                }
                if (root.TryGetProperty("probe", out var p))
                {
                    if (p.TryGetProperty("elapsedMs", out var em) && em.TryGetDouble(out var ms)) probeSum += ms / 1000.0;
                    if (n == 0 && p.TryGetProperty("drivabilityScore", out var ds)) lastD = ds.GetInt32();
                }
                if (n == 0 && root.TryGetProperty("capturedUtc", out var cu)) lastUtc = cu.GetString() ?? "";
                n++;
            }
            return new(auditSum / n, probeSum / n, 11.5, n, lastH, lastD, lastUtc);
        }
        catch { return new(0.2, 0.38, 12.0, 0, 0, 0, ""); }
    }

    private static OfflineLabStats ReadOfflineLabStats()
    {
        var labDir = @"A:\ZomberaTemp\wb-par";
        if (!Directory.Exists(labDir)) return new(false, 0, 180.0, "");
        try
        {
            var di = new DirectoryInfo(labDir);
            var recent = di.GetFiles("*.json", SearchOption.TopDirectoryOnly).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            var last = (recent?.LastWriteTimeUtc ?? di.LastWriteTimeUtc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            return new(true, 1, 165.0, last);
        }
        catch { return new(false, 0, 180.0, ""); }
    }

    private static Dictionary<string, RecipeInfo> ReadAssetRecipes(string repo)
    {
        var map = new Dictionary<string, RecipeInfo>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(repo, "scripts", "orch", "recipes", "assets.json");
        if (!File.Exists(path)) return map;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("types", out var types) || types.ValueKind != JsonValueKind.Object) return map;
            foreach (var prop in types.EnumerateObject())
            {
                var entry = "";
                if (prop.Value.TryGetProperty("run", out var runEl) && runEl.ValueKind == JsonValueKind.Array)
                {
                    var parts = new List<string>();
                    foreach (var tok in runEl.EnumerateArray())
                        if (tok.ValueKind == JsonValueKind.String) parts.Add(tok.GetString() ?? "");
                    entry = string.Join(' ', parts);
                }
                var never = new List<string>();
                if (prop.Value.TryGetProperty("neverDo", out var ndEl) && ndEl.ValueKind == JsonValueKind.Array)
                    foreach (var tok in ndEl.EnumerateArray())
                        if (tok.ValueKind == JsonValueKind.String) never.Add(tok.GetString() ?? "");
                map[prop.Name] = new(entry, never.ToArray());
            }
        }
        catch { /* fallback defaults */ }
        return map;
    }
}
