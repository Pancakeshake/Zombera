// GameSimService.Playtest.cs — Hosts the shared hot-reloadable Unity YAML/JSON catalog
// and exposes all 18 real Unity Core/SimCore gameplay playtest actions & probes per seed.

using Zombera.Building;
using Zombera.Wanted;
using ZomberaOrchHub.WorldSim.Playtest;

namespace ZomberaOrchHub.Services;

public sealed partial class GameSimService
{
    private readonly object _catalogGate = new();
    private UnityLoadedCatalog? _unityCatalog;
    private UnityUiArtManifest? _uiArtManifest;
    private UnityEnvironmentManifest? _envManifest;
    private UnityAudioManifest? _audioManifest;

    public UnityAudioManifest GetAudioManifest(bool forceReload = false)
    {
        if (!forceReload && _audioManifest != null) return _audioManifest;
        lock (_catalogGate)
        {
            if (!forceReload && _audioManifest != null) return _audioManifest;
            _audioManifest = UnityAudioCatalog.Load(_options.Config.RepoRoot);
            return _audioManifest;
        }
    }

    public StaticFileResult ResolveAudioFile(string? relPath)
    {
        if (!UnityAudioCatalog.TryResolveSafeAudioPath(_options.Config.RepoRoot, relPath ?? "", out var fullPath, out var mime))
            return new StaticFileResult(Ok: false, StatusCode: 404, Error: "audio clip not found or forbidden", Mime: null, FilePath: null, ETag: null);

        var fi = new FileInfo(fullPath);
        var etag = $"\"{fi.Length:x}-{fi.LastWriteTimeUtc.Ticks:x}\"";
        return new StaticFileResult(Ok: true, StatusCode: 200, Error: null, Mime: mime, FilePath: fullPath, ETag: etag);
    }

    public UnityEnvironmentManifest GetEnvironmentManifest(bool forceReload = false)
    {
        if (!forceReload && _envManifest != null) return _envManifest;
        lock (_catalogGate)
        {
            if (!forceReload && _envManifest != null) return _envManifest;
            _envManifest = UnityEnvironmentCatalog.Load(_options.Config.RepoRoot);
            return _envManifest;
        }
    }

    public StaticFileResult ResolveEnvironmentAssetFile(string? relPath)
    {
        if (!UnityEnvironmentCatalog.TryResolveSafeEnvAssetPath(_options.Config.RepoRoot, relPath, out var fullPath, out var mime))
            return new StaticFileResult(Ok: false, StatusCode: 404, Error: "environment texture not found or forbidden", Mime: null, FilePath: null, ETag: null);

        var fi = new FileInfo(fullPath);
        var etag = $"\"{fi.Length:x}-{fi.LastWriteTimeUtc.Ticks:x}\"";
        return new StaticFileResult(Ok: true, StatusCode: 200, Error: null, Mime: mime, FilePath: fullPath, ETag: etag);
    }

    public UnityUiArtManifest GetUiArtManifest(bool forceReload = false)
    {
        if (!forceReload && _uiArtManifest != null) return _uiArtManifest;
        lock (_catalogGate)
        {
            if (!forceReload && _uiArtManifest != null) return _uiArtManifest;
            var cat = GetOrLoadCatalog();
            _uiArtManifest = UnityUiArtCatalog.Load(_options.Config.RepoRoot, cat);
            return _uiArtManifest;
        }
    }

    public StaticFileResult ResolveUiArtFile(string? relPath)
    {
        if (!UnityUiArtCatalog.TryResolveSafeAssetPath(_options.Config.RepoRoot, relPath, out var fullPath, out var mime))
            return new StaticFileResult(Ok: false, StatusCode: 404, Error: "ui art asset not found or forbidden", Mime: null, FilePath: null, ETag: null);

        var fi = new FileInfo(fullPath);
        var etag = $"\"{fi.Length:x}-{fi.LastWriteTimeUtc.Ticks:x}\"";
        return new StaticFileResult(Ok: true, StatusCode: 200, Error: null, Mime: mime, FilePath: fullPath, ETag: etag);
    }

    public UnityLoadedCatalog GetOrLoadCatalog(bool forceReload = false)
    {
        if (!forceReload && _unityCatalog != null) return _unityCatalog;
        lock (_catalogGate)
        {
            if (!forceReload && _unityCatalog != null) return _unityCatalog;
            _unityCatalog = UnityAssetCatalogLoader.Load(_options.Config.RepoRoot);
            return _unityCatalog;
        }
    }

    public object GetCatalogResponse(string? query, string? category, int limit)
    {
        var cat = GetOrLoadCatalog();
        var q = (query ?? "").Trim();
        var c = (category ?? "").Trim();
        var max = Math.Clamp(limit <= 0 ? 120 : limit, 10, 600);

        IEnumerable<UnityItemAssetDto> items = cat.Snapshot.Items;
        if (!string.IsNullOrEmpty(c) && !string.Equals(c, "all", StringComparison.OrdinalIgnoreCase))
            items = items.Where(i => string.Equals(i.Category, c, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(q))
            items = items.Where(i =>
                i.ItemId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Tags.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase)));

        var buildPieces = BuildCatalog.All.Take(60).Select(b => new
        {
            id = b.Id, category = b.Category.ToString(), minTier = b.MinTier, maxTier = b.MaxTier,
            hp = b.BaseMaxHp, footprint = new[] { b.FootprintMeters.X, b.FootprintMeters.Y, b.FootprintMeters.Z }
        }).ToList();

        var crops = cat.Crops.All.Select(cr => new
        {
            id = cr.Id, name = cr.DisplayName, seedId = cr.SeedItemId, cropItemId = cr.CropItemId,
            growthDays = cr.GrowthGameDays, baseYield = cr.BaseYield
        }).ToList();

        var foods = cat.Foods.All.Take(60).Select(f => new
        {
            id = f.Id, kcal = f.Kcal, waterL = f.WaterL, dirty = f.Dirty
        }).ToList();

        var crimes = Enum.GetNames<CrimeKind>().Where(n => n != "None").ToList();

        return new
        {
            ok = true,
            summary = cat.Snapshot.Summary,
            items = items.Take(max).ToList(),
            weapons = cat.Snapshot.Weapons,
            armors = cat.Snapshot.Armors.Take(60).ToList(),
            recipes = cat.Snapshot.Recipes.Take(80).ToList(),
            buildPieces,
            crops,
            foods,
            crimes
        };
    }

    public object ReloadCatalog()
    {
        var cat = GetOrLoadCatalog(forceReload: true);
        _uiArtManifest = null;
        foreach (var (_, entry) in _hosts) entry.Host.AttachPlaytestCatalog(cat);
        return new { ok = true, reloaded = true, summary = cat.Snapshot.Summary };
    }

    public (int Code, object Body) GetPlaytestState(string seedId)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        return (200, new { ok = true, state = host.GetPlaytestState() });
    }

    public (int Code, object Body) ExecutePlaytestAction(string seedId, PlaytestActionRequest? req)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        var res = host.ExecutePlaytestAction(req ?? new PlaytestActionRequest());
        return (200, res);
    }

    public (int Code, object Body) RunPlaytestProbe(string seedId, PlaytestProbeRequest? req)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var host = TryGetOrCreate(seedId);
        if (host is null) return (404, new { ok = false, error = $"world scene not found for {seedId}" });
        var res = host.RunPlaytestProbe(req ?? new PlaytestProbeRequest());
        return (200, res);
    }
}
