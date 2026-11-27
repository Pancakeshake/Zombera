using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed class WorldViewerService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);
    private static readonly Regex SeedDirRx = new(@"^(seed|small)-(\d+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SafeSlugRx = new(@"^[a-zA-Z0-9._-]{1,96}$", RegexOptions.Compiled);

    private static readonly Dictionary<string, string> ViewerMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".ndjson"] = "application/x-ndjson; charset=utf-8",
        [".bin"] = "application/octet-stream",
        [".f32"] = "application/octet-stream",
        [".glb"] = "model/gltf-binary",
        [".gltf"] = "model/gltf+json",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".svg"] = "image/svg+xml",
        [".txt"] = "text/plain; charset=utf-8",
        [".wasm"] = "application/wasm"
    };

    private readonly HubOptions _options;
    private readonly string? _wbParOverride;
    private readonly object _sync = new();
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private WorldSnapshot? _snapshot;

    public WorldViewerService(HubOptions options) : this(options, null) { }

    public WorldViewerService(HubOptions options, string? wbParRootOverride)
    {
        _options = options;
        _wbParOverride = wbParRootOverride;
    }

    public object GetCatalog(bool forceRefresh = false)
    {
        var snap = GetOrRefreshSnapshot(forceRefresh);
        var fullBaselineOrLive = snap.Seeds.Where(s => s.Scale == "full" && s.SourceGroup != "repo-chain").ToList();
        var metricPool = fullBaselineOrLive.Count > 0
            ? fullBaselineOrLive
            : snap.Seeds.Where(s => s.Scale == "full").ToList();

        long fastestMs = metricPool.Count > 0 ? metricPool.Min(s => s.TotalMs) : 0;
        long slowestMs = metricPool.Count > 0 ? metricPool.Max(s => s.TotalMs) : 0;
        var defaultSeed = snap.Seeds.FirstOrDefault(s => s.Has3dViewer) ?? snap.Seeds.FirstOrDefault();

        return new
        {
            ok = true,
            generatedUtc = snap.GeneratedUtc,
            baselineRun = snap.BaselineRun,
            latestRun = snap.LatestRun,
            defaultSeedId = defaultSeed?.Id ?? "",
            fullSeedCount = metricPool.Count,
            totalSeedCount = snap.Seeds.Count,
            fastestFullMs = fastestMs,
            slowestFullMs = slowestMs,
            viewerCurrent = new
            {
                available = snap.ViewerSeeds.Count > 0,
                sourceRun = snap.ViewerSourceRun,
                updatedUtc = snap.ViewerUpdatedUtc,
                hasKit = snap.HasKit,
                hasEdgeKit = snap.HasEdgeKit,
                seedCount = snap.ViewerSeeds.Count,
                seeds = snap.ViewerSeeds.Select(v => v.ToDto()).ToList()
            },
            savedCityViewer = new
            {
                available = snap.SavedCityAvailable,
                url = snap.SavedCityAvailable ? "/world-viewer/saved-city/index.html" : "",
                updatedUtc = snap.SavedCityUpdatedUtc
            },
            seeds = snap.Seeds.Select(s => s.ToDto()).ToList()
        };
    }

    public StaticFileResult ResolveSeedMap(string? id, string? variant)
    {
        if (string.IsNullOrWhiteSpace(id) || !SafeSlugRx.IsMatch(id))
            return new(false, 400, "world: invalid seed id", null, null, null);
        var snap = GetOrRefreshSnapshot(forceRefresh: false);
        if (!snap.SeedsById.TryGetValue(id, out var seed))
            return new(false, 404, "world: seed not found", null, null, null);
        var v = (variant ?? "").Trim().ToLowerInvariant();
        string? path = v switch
        {
            "chain" => seed.ChainMapPath ?? seed.RegionalMapPath ?? seed.TerrainMapPath,
            "terrain" => seed.TerrainMapPath ?? seed.RegionalMapPath ?? seed.ChainMapPath,
            _ => seed.RegionalMapPath ?? seed.ChainMapPath ?? seed.TerrainMapPath
        };
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return new(false, 404, "world: map image not found", null, null, null);
        return new(true, 200, null, "image/png", path, ComputeETag(path));
    }

    public (int StatusCode, object Body) ReadSeedReport(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || !SafeSlugRx.IsMatch(id))
            return (400, new { ok = false, error = "world: invalid seed id" });
        var snap = GetOrRefreshSnapshot(forceRefresh: false);
        if (!snap.SeedsById.TryGetValue(id, out var seed))
            return (404, new { ok = false, error = "world: seed not found" });
        if (string.IsNullOrEmpty(seed.ReportPath) || !File.Exists(seed.ReportPath))
            return (404, new { ok = false, error = "world: report.json not available for this seed" });
        using var doc = WorldSeedParser.TryParseFile(seed.ReportPath, 1024L * 1024L);
        if (doc is null)
            return (500, new { ok = false, error = "world: failed to parse report.json" });
        return (200, new { ok = true, id = seed.Id, seed = seed.Seed, report = doc.RootElement.Clone() });
    }

    public StaticFileResult ResolveViewerFile(string rootKind, string? relPath)
    {
        var baseRoot = ResolveViewerRoot(rootKind);
        if (string.IsNullOrEmpty(baseRoot) || !Directory.Exists(baseRoot))
            return new(false, 404, "world-viewer: root not available", null, null, null);
        var clean = (relPath ?? "").Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(clean)) clean = "index.html";
        if (clean.Contains("..", StringComparison.Ordinal) || clean.IndexOfAny([':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "world-viewer: invalid path", null, null, null);
        var full = Path.GetFullPath(Path.Combine(baseRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsSafeChildPath(full, baseRoot))
            return new(false, 400, "world-viewer: path outside root", null, null, null);
        if (Directory.Exists(full)) full = Path.Combine(full, "index.html");
        if (!File.Exists(full))
            return new(false, 404, "world-viewer: file not found", null, null, null);
        if (!ViewerMimes.TryGetValue(Path.GetExtension(full), out var mime))
            return new(false, 403, "world-viewer: file type not allowed", null, null, null);
        return new(true, 200, null, mime, full, ComputeETag(full));
    }

    public string? ResolveSeedSceneDir(string seedId)
    {
        var baseRoot = ResolveViewerRoot("current");
        if (string.IsNullOrEmpty(baseRoot) || string.IsNullOrWhiteSpace(seedId)) return null;
        if (!SeedDirRx.IsMatch(seedId.Trim())) return null;
        var full = Path.GetFullPath(Path.Combine(baseRoot, seedId.Trim(), "scene"));
        return IsSafeChildPath(full, baseRoot) && Directory.Exists(full) ? full : null;
    }

    private WorldSnapshot GetOrRefreshSnapshot(bool forceRefresh)
    {
        lock (_sync)
        {
            if (!forceRefresh && _snapshot is not null && (DateTime.UtcNow - _cachedAtUtc) < CacheTtl)
            {
                return _snapshot;
            }
            _snapshot = ScanWorldState();
            _cachedAtUtc = DateTime.UtcNow;
            return _snapshot;
        }
    }

    private WorldSnapshot ScanWorldState()
    {
        var wbPar = ResolveWbParRoot();
        var viewerSeeds = ScanViewerCurrent(wbPar, out var viewerSourceRun, out var viewerUpdatedUtc, out var hasKit, out var hasEdgeKit);
        var viewerBySeed = viewerSeeds.ToDictionary(v => v.Seed, v => v);

        var seeds = new List<DiscoveredSeedRecord>();
        string baselineRun = ReadBaselineRunName(wbPar);
        if (!string.IsNullOrEmpty(baselineRun) && !string.IsNullOrEmpty(wbPar))
        {
            var runDir = ResolveRunDirectory(wbPar, baselineRun);
            var matchesViewer = string.Equals(NormalizeRunRef(baselineRun), NormalizeRunRef(viewerSourceRun), StringComparison.OrdinalIgnoreCase);
            AppendRunSeeds(seeds, runDir, "baseline", ShortRunName(baselineRun), viewerBySeed, matchesViewer);
        }

        string latestRun = FindNewestCompletedRun(wbPar, baselineRun);
        if (!string.IsNullOrEmpty(latestRun) && !string.IsNullOrEmpty(wbPar))
        {
            var runDir = Path.Combine(wbPar, "runs", latestRun);
            var matchesViewer = string.Equals(NormalizeRunRef("runs/" + latestRun), NormalizeRunRef(viewerSourceRun), StringComparison.OrdinalIgnoreCase);
            AppendRunSeeds(seeds, runDir, "latest-run", latestRun, viewerBySeed, matchesViewer);
        }

        AppendRepoChainSeeds(seeds, viewerBySeed);

        var savedCityIndex = Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "road-kit", "20261113-saved-world-viewer", "index.html");
        bool savedAvailable = File.Exists(savedCityIndex);
        string savedUtc = savedAvailable ? File.GetLastWriteTimeUtc(savedCityIndex).ToString("o") : "";

        return new WorldSnapshot(
            GeneratedUtc: DateTime.UtcNow.ToString("o"),
            BaselineRun: ShortRunName(baselineRun),
            LatestRun: latestRun,
            ViewerSourceRun: ShortRunName(viewerSourceRun),
            ViewerUpdatedUtc: viewerUpdatedUtc,
            HasKit: hasKit,
            HasEdgeKit: hasEdgeKit,
            SavedCityAvailable: savedAvailable,
            SavedCityUpdatedUtc: savedUtc,
            ViewerSeeds: viewerSeeds,
            Seeds: seeds,
            SeedsById: seeds.ToDictionary(s => s.Id, s => s, StringComparer.OrdinalIgnoreCase));
    }

    private List<ViewerSeedInfo> ScanViewerCurrent(
        string? wbPar,
        out string sourceRun,
        out string updatedUtc,
        out bool hasKit,
        out bool hasEdgeKit)
    {
        sourceRun = "";
        updatedUtc = "";
        hasKit = false;
        hasEdgeKit = false;
        var list = new List<ViewerSeedInfo>();
        if (string.IsNullOrEmpty(wbPar)) return list;

        var viewerDir = Path.Combine(wbPar, "viewer-current");
        if (!Directory.Exists(viewerDir)) return list;

        var srcFile = Path.Combine(viewerDir, "SOURCE.txt");
        if (File.Exists(srcFile))
        {
            sourceRun = File.ReadAllLines(srcFile, Encoding.UTF8).FirstOrDefault()?.Trim() ?? "";
        }

        hasKit = File.Exists(Path.Combine(viewerDir, "kit", "index.json"));
        hasEdgeKit = File.Exists(Path.Combine(viewerDir, "edge-kit", "index.json"));
        DateTime latestDt = DateTime.MinValue;

        foreach (var dir in Directory.EnumerateDirectories(viewerDir, "seed-*").OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            var m = SeedDirRx.Match(name);
            if (!m.Success || !int.TryParse(m.Groups[2].Value, out var seedNum)) continue;

            var sceneJson = Path.Combine(dir, "scene", "scene.json");
            var viewerHtml = Path.Combine(dir, "viewer", "index.html");
            if (!File.Exists(sceneJson) || !File.Exists(viewerHtml)) continue;

            var sceneInfo = new FileInfo(sceneJson);
            if (sceneInfo.LastWriteTimeUtc > latestDt) latestDt = sceneInfo.LastWriteTimeUtc;

            var map2d = ExistingPath(Path.Combine(dir, "map2d.png"));
            var terrainPng = ExistingPath(Path.Combine(dir, "terrain.png"));
            var reportPath = ExistingPath(Path.Combine(dir, "report.json"));
            bool hasPlacements = File.Exists(Path.Combine(dir, "scene", "placements", "index.json"));

            list.Add(new ViewerSeedInfo(
                SeedDirName: name,
                Seed: seedNum,
                SourceRun: ShortRunName(sourceRun),
                UpdatedUtc: sceneInfo.LastWriteTimeUtc.ToString("o"),
                SceneBytes: sceneInfo.Length,
                HasPlacements: hasPlacements,
                Has2dMap: map2d is not null,
                HasTerrainPng: terrainPng is not null,
                Map2dPath: map2d,
                TerrainPngPath: terrainPng,
                ReportPath: reportPath,
                ReportSummary: WorldSeedParser.ParseReportSummary(reportPath)));
        }

        list.Sort((a, b) => a.Seed.CompareTo(b.Seed));
        updatedUtc = latestDt > DateTime.MinValue ? latestDt.ToString("o") : "";
        return list;
    }

    private void AppendRunSeeds(
        List<DiscoveredSeedRecord> target,
        string? runDir,
        string sourceGroup,
        string runName,
        Dictionary<int, ViewerSeedInfo> viewerBySeed,
        bool matchesViewer)
    {
        if (string.IsNullOrEmpty(runDir)) return;
        var mapsDir = Path.Combine(runDir, "maps");
        var chainDir = Path.Combine(mapsDir, "chain");
        if (!Directory.Exists(chainDir)) return;

        var prefix = sourceGroup == "baseline" ? "baseline" : "latest-" + SanitizeSlug(runName);
        foreach (var dir in Directory.EnumerateDirectories(chainDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var dirName = Path.GetFileName(dir);
            var m = SeedDirRx.Match(dirName);
            if (!m.Success) continue;

            var timingsPath = Path.Combine(dir, "timings.json");
            if (!File.Exists(timingsPath)) continue;

            bool isSmall = m.Groups[1].Value.Equals("small", StringComparison.OrdinalIgnoreCase);
            int seedNum = int.Parse(m.Groups[2].Value);
            var regionalPng = ExistingPath(Path.Combine(mapsDir, $"world-seed-{seedNum}-regional-terrain.png"));
            var chainPng = ExistingPath(Path.Combine(chainDir, $"world-seed-{seedNum}.png"));
            viewerBySeed.TryGetValue(seedNum, out var linkedViewer);

            var rec = WorldSeedParser.ParseSeedFromTimings(
                id: $"{prefix}-{dirName}",
                sourceGroup: sourceGroup,
                runName: runName,
                isSmall: isSmall,
                timingsPath: timingsPath,
                cityLayoutPath: null,
                regionalMapPath: regionalPng,
                chainMapPath: chainPng,
                linkedViewer: isSmall ? null : linkedViewer,
                viewerMatchesRun: matchesViewer);
            if (rec is not null) target.Add(rec);
        }
    }

    private void AppendRepoChainSeeds(List<DiscoveredSeedRecord> target, Dictionary<int, ViewerSeedInfo> viewerBySeed)
    {
        var chainDir = Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "chain");
        if (!Directory.Exists(chainDir)) return;

        var imgDir = Path.Combine(chainDir, "img");
        var cityDir = Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "city-layout");
        var collected = new List<DiscoveredSeedRecord>();

        foreach (var dir in Directory.EnumerateDirectories(chainDir))
        {
            var dirName = Path.GetFileName(dir);
            var m = SeedDirRx.Match(dirName);
            if (!m.Success) continue;

            var timingsPath = Path.Combine(dir, "timings.json");
            if (!File.Exists(timingsPath)) continue;

            bool isSmall = m.Groups[1].Value.Equals("small", StringComparison.OrdinalIgnoreCase);
            int seedNum = int.Parse(m.Groups[2].Value);
            var chainPng = isSmall ? null : ExistingPath(Path.Combine(imgDir, $"chain-{dirName}.png"));
            var cityLayout = isSmall ? null : ExistingPath(Path.Combine(cityDir, dirName, "layout-manifest.json"));
            viewerBySeed.TryGetValue(seedNum, out var linkedViewer);

            var rec = WorldSeedParser.ParseSeedFromTimings(
                id: $"chain-{dirName}",
                sourceGroup: "repo-chain",
                runName: "repo-archive",
                isSmall: isSmall,
                timingsPath: timingsPath,
                cityLayoutPath: cityLayout,
                regionalMapPath: null,
                chainMapPath: chainPng,
                linkedViewer: isSmall ? null : linkedViewer,
                viewerMatchesRun: false);
            if (rec is not null) collected.Add(rec);
        }

        collected.Sort((a, b) =>
        {
            int sc = string.Compare(a.Scale, b.Scale, StringComparison.OrdinalIgnoreCase);
            return sc != 0 ? sc : a.Seed.CompareTo(b.Seed);
        });
        target.AddRange(collected);
    }

    private string? ResolveWbParRoot()
    {
        if (!string.IsNullOrWhiteSpace(_wbParOverride))
        {
            return Directory.Exists(_wbParOverride) ? Path.GetFullPath(_wbParOverride) : null;
        }
        var env = Environment.GetEnvironmentVariable("ORCH_WB_PAR_ROOT");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
        {
            return Path.GetFullPath(env);
        }
        var parent = Directory.GetParent(_options.Config.RepoRoot)?.FullName;
        if (!string.IsNullOrEmpty(parent))
        {
            var sibling = Path.Combine(parent, "ZomberaTemp", "wb-par");
            if (Directory.Exists(sibling)) return Path.GetFullPath(sibling);
        }
        const string fallback = @"A:\ZomberaTemp\wb-par";
        return Directory.Exists(fallback) ? fallback : null;
    }

    private string? ResolveViewerRoot(string rootKind)
    {
        if (rootKind.Equals("current", StringComparison.OrdinalIgnoreCase))
        {
            var wbPar = ResolveWbParRoot();
            return string.IsNullOrEmpty(wbPar) ? null : Path.Combine(wbPar, "viewer-current");
        }
        if (rootKind.Equals("saved-city", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "road-kit", "20261113-saved-world-viewer");
        }
        return null;
    }

    private static string ReadBaselineRunName(string? wbPar)
    {
        if (string.IsNullOrEmpty(wbPar)) return "";
        var path = Path.Combine(wbPar, "current-baseline.txt");
        if (!File.Exists(path)) return "";
        try { return File.ReadAllLines(path, Encoding.UTF8).FirstOrDefault()?.Trim() ?? ""; }
        catch { return ""; }
    }

    private static string? ResolveRunDirectory(string wbPar, string runRef)
    {
        var clean = runRef.Replace('/', Path.DirectorySeparatorChar).Trim();
        var full = Path.GetFullPath(Path.Combine(wbPar, clean));
        return IsSafeChildPath(full, wbPar) && Directory.Exists(full) ? full : null;
    }

    private static string FindNewestCompletedRun(string? wbPar, string baselineRun)
    {
        if (string.IsNullOrEmpty(wbPar)) return "";
        var runsDir = Path.Combine(wbPar, "runs");
        if (!Directory.Exists(runsDir)) return "";

        var baselineShort = ShortRunName(baselineRun);
        var candidates = new DirectoryInfo(runsDir)
            .EnumerateDirectories()
            .Where(d => !d.Name.EndsWith("-tmp", StringComparison.OrdinalIgnoreCase)
                && !d.Name.Equals(baselineShort, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d.LastWriteTimeUtc)
            .Take(16);

        foreach (var dir in candidates)
        {
            var chain = Path.Combine(dir.FullName, "maps", "chain");
            if (!Directory.Exists(chain)) continue;
            var hasSeedTimings = Directory.EnumerateDirectories(chain, "seed-*")
                .Any(sd => File.Exists(Path.Combine(sd, "timings.json")));
            if (hasSeedTimings) return dir.Name;
        }
        return "";
    }

    private static string? ExistingPath(string path) => File.Exists(path) ? path : null;
    private static string ShortRunName(string r) => string.IsNullOrWhiteSpace(r) ? "" : r.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? r;
    private static string NormalizeRunRef(string r) => ShortRunName(r).Trim();
    private static string SanitizeSlug(string s) => Regex.Replace(s, @"[^a-zA-Z0-9_-]", "-");

    private static bool IsSafeChildPath(string fullPath, string rootDir)
    {
        var normRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normFull = Path.GetFullPath(fullPath);
        return normFull.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string ComputeETag(string path)
    {
        var info = new FileInfo(path);
        var raw = $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        return "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16] + "\"";
    }

    private sealed record WorldSnapshot(
        string GeneratedUtc,
        string BaselineRun,
        string LatestRun,
        string ViewerSourceRun,
        string ViewerUpdatedUtc,
        bool HasKit,
        bool HasEdgeKit,
        bool SavedCityAvailable,
        string SavedCityUpdatedUtc,
        IReadOnlyList<ViewerSeedInfo> ViewerSeeds,
        IReadOnlyList<DiscoveredSeedRecord> Seeds,
        Dictionary<string, DiscoveredSeedRecord> SeedsById);
}
