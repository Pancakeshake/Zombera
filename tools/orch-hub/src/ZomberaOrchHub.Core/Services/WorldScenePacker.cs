using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record WorldCustomPropItem(
    string PropId,
    string AssetName,
    string Category,
    double X,
    double Y,
    double Z,
    double YawDeg,
    double Scale,
    int Tris,
    double[]? SizeM);

public sealed record WorldCustomPropsPayload(
    string? UpdatedUtc,
    string? Actor,
    List<WorldCustomPropItem> Items);

public sealed partial class WorldScenePacker
{
    private static readonly Regex SeedIdRx = new(@"^seed-\d{1,3}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Dictionary<string, string> AppMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".txt"] = "text/plain; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png"
    };

    private readonly HubOptions _options;
    private readonly WorldViewerService _worldViewer;
    private readonly ConcurrentDictionary<string, PackedSeedScene> _cache = new(StringComparer.OrdinalIgnoreCase);

    public WorldScenePacker(HubOptions options, WorldViewerService worldViewer)
    {
        _options = options;
        _worldViewer = worldViewer;
    }

    public void WarmUpInBackground()
    {
        _ = Task.Run(() =>
        {
            try { TryGetPacked("seed-1"); }
            catch { /* non-fatal */ }
        });
    }

    public bool InvalidateSeed(string seedId)
    {
        if (string.IsNullOrWhiteSpace(seedId)) return false;
        var key = seedId.Trim();
        _reserveCache.TryRemove(key, out _);
        return _cache.TryRemove(key, out _);
    }

    public StaticFileResult ResolveAppFile(string? relPath)
    {
        var baseRoot = Path.Combine(_options.Config.RepoRoot, "scripts", "orch", "world-viewer");
        if (!Directory.Exists(baseRoot))
            return new(false, 404, "world-viewer app missing", null, null, null);
        var clean = (relPath ?? "").Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(clean)) clean = "index.html";
        if (clean.Contains("..", StringComparison.Ordinal) || clean.IndexOfAny([':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "world-viewer: invalid path", null, null, null);
        var full = Path.GetFullPath(Path.Combine(baseRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        var normRoot = Path.GetFullPath(baseRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            return new(false, 400, "world-viewer: path outside app", null, null, null);
        if (!File.Exists(full))
            return new(false, 404, "world-viewer: file not found", null, null, null);
        if (!AppMimes.TryGetValue(Path.GetExtension(full), out var mime))
            return new(false, 403, "world-viewer: file type not allowed", null, null, null);
        var fi = new FileInfo(full);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
        return new(true, 200, null, mime, full, etag);
    }

    public (int Code, object Body) GetManifest(string seedId)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var packed = TryGetPacked(seedId);
        return packed is null ? (404, new { ok = false, error = $"scene not found for {seedId}" }) : (200, packed.Manifest);
    }

    public (int Code, object Body) GetOverlays(string seedId)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var packed = TryGetPacked(seedId);
        return packed is null ? (404, new { ok = false, error = $"scene not found for {seedId}" }) : (200, packed.Overlays);
    }

    public (int Code, byte[]? Bytes, string? ETag) GetBinaryLayer(string seedId, string layer, int step = 2)
    {
        if (!IsValidSeedId(seedId)) return (400, null, null);
        var packed = TryGetPacked(seedId);
        if (packed is null) return (404, null, null);
        byte[]? data = layer.ToLowerInvariant() switch
        {
            "terrain" => step >= 4 ? packed.TerrainLanBin : (step <= 1 ? packed.TerrainFullBin : packed.TerrainFastBin),
            "roads" => packed.RoadsBin,
            "roads-major" => packed.RoadsMajorBin,
            "roads-local" => packed.RoadsLocalBin,
            "roads-ribbons" => packed.RoadsRibbonsBin,
            "buildings" => packed.BuildingsBin,
            "lots" => packed.LotsBin,
            _ => null
        };
        return data is null ? (404, null, null) : (200, data, packed.ETag);
    }

    public StaticFileResult ResolveSeedTerrainPng(string seedId)
    {
        if (!IsValidSeedId(seedId)) return new(false, 400, "invalid seed id", null, null, null);
        return _worldViewer.ResolveViewerFile("current", $"{seedId.Trim()}/terrain.png");
    }

    public (int Code, object Body) GetCustomProps(string seedId)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var path = CustomPropsPath(seedId);
        if (!File.Exists(path))
            return (200, new { ok = true, seedId, updatedUtc = "", actor = "", items = Array.Empty<WorldCustomPropItem>() });
        try
        {
            var doc = JsonSerializer.Deserialize<WorldCustomPropsPayload>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
            return (200, new { ok = true, seedId, updatedUtc = doc?.UpdatedUtc ?? "", actor = doc?.Actor ?? "", items = doc?.Items ?? [] });
        }
        catch
        {
            return (200, new { ok = true, seedId, updatedUtc = "", actor = "", items = Array.Empty<WorldCustomPropItem>() });
        }
    }

    public (int Code, object Body) SaveCustomProps(string seedId, List<WorldCustomPropItem>? items, string actor)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var list = items ?? [];
        if (list.Count > 5000) return (400, new { ok = false, error = "max 5000 custom props per seed" });
        var clean = new List<WorldCustomPropItem>(list.Count);
        foreach (var it in list)
        {
            if (string.IsNullOrWhiteSpace(it.PropId)) continue;
            if (!double.IsFinite(it.X) || !double.IsFinite(it.Y) || !double.IsFinite(it.Z)) continue;
            clean.Add(it with
            {
                Scale = double.IsFinite(it.Scale) ? Math.Clamp(it.Scale, 0.1, 20.0) : 1.0,
                YawDeg = double.IsFinite(it.YawDeg) ? it.YawDeg : 0.0
            });
        }
        var nowUtc = DateTime.UtcNow.ToString("o");
        var path = CustomPropsPath(seedId);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(new WorldCustomPropsPayload(nowUtc, actor, clean), JsonOpts) + "\n", new UTF8Encoding(false));
        return (200, new { ok = true, seedId, count = clean.Count, updatedUtc = nowUtc, actor });
    }

    private string CustomPropsPath(string seedId) =>
        Path.Combine(_options.HubDataDir, "world-custom-props", seedId.ToLowerInvariant() + ".json");

    private static bool IsValidSeedId(string? id) => !string.IsNullOrWhiteSpace(id) && SeedIdRx.IsMatch(id.Trim());

    private PackedSeedScene? TryGetPacked(string seedId)
    {
        var sceneDir = _worldViewer.ResolveSeedSceneDir(seedId);
        if (string.IsNullOrEmpty(sceneDir)) return null;
        var sceneJsonPath = Path.Combine(sceneDir, "scene.json");
        var terrainBinPath = Path.Combine(sceneDir, "terrain.bin");
        if (!File.Exists(sceneJsonPath) || !File.Exists(terrainBinPath)) return null;

        var fi = new FileInfo(sceneJsonPath);
        var stamp = $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}";
        if (_cache.TryGetValue(seedId, out var existing) && existing.Stamp == stamp)
            return existing;

        var packed = PackFromDisk(seedId, sceneJsonPath, terrainBinPath, stamp);
        if (packed is not null) _cache[seedId] = packed;
        return packed;
    }

    private static PackedSeedScene? PackFromDisk(string seedId, string sceneJsonPath, string terrainBinPath, string stamp)
    {
        var sw = Stopwatch.StartNew();
        using var fs = File.OpenRead(sceneJsonPath);
        using var doc = JsonDocument.Parse(fs);
        var root = doc.RootElement;

        var crop = root.GetProperty("crop");
        int w = WorldSeedParser.GetInt(crop, "width");
        int h = WorldSeedParser.GetInt(crop, "height");
        float cell = (float)WorldSeedParser.GetDouble(root, "cellSizeMeters");
        var orig = crop.GetProperty("originXZ");
        float ox = orig[0].GetSingle(), oz = orig[1].GetSingle();
        float minY = (float)WorldSeedParser.GetDouble(crop, "minY");
        float maxY = (float)WorldSeedParser.GetDouble(crop, "maxY");
        float seaLevel = root.TryGetProperty("source", out var srcEl)
            ? (float)WorldSeedParser.GetDouble(srcEl, "seaLevelWorldY") : 0f;

        var rawHeights = File.ReadAllBytes(terrainBinPath);
        var heights = new float[w * h];
        Buffer.BlockCopy(rawHeights, 0, heights, 0, Math.Min(rawHeights.Length, heights.Length * 4));
        var graded = ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.GradeFromSceneJson(root, heights, w, h, cell, ox, oz);

        byte[]? waterMask = null;
        if (root.TryGetProperty("water", out var waterEl) && waterEl.TryGetProperty("data", out var wData) && wData.ValueKind == JsonValueKind.String)
        {
            try { waterMask = Convert.FromBase64String(wData.GetString() ?? ""); } catch { }
        }

        var terrainLan = BuildTerrainBin(heights, waterMask, w, h, cell, ox, oz, minY, maxY, seaLevel, step: 4);
        var terrainFast = BuildTerrainBin(heights, waterMask, w, h, cell, ox, oz, minY, maxY, seaLevel, step: 2);
        var terrainFull = BuildTerrainBin(heights, waterMask, w, h, cell, ox, oz, minY, maxY, seaLevel, step: 1);
        var (roadsBin, roadsMajorBin, roadsLocalBin) = BuildRoadsBins(root);
        var terrainSampler = new ZomberaOrchHub.WorldSim.WorldTerrainSampler(heights, w, h, cell, ox, oz);
        var conditionedRoads = ZomberaOrchHub.WorldSim.WorldSimSceneLoader.LoadConditionedRoads(root, terrainSampler);
        var roadsRibbonsBin = BuildRoadRibbonsBin(conditionedRoads, graded ? heights : null, w, h, cell, ox, oz);
        var buildingsBin = BuildBuildingsBin(root, graded ? heights : null, w, h, cell, ox, oz, out var bldgCenter);
        var lotsBin = BuildLotsBin(root, graded ? heights : null, w, h, cell, ox, oz);
        var overlays = BuildOverlays(root);
        sw.Stop();

        var sites = ExtractSites(root);
        double[] bounds = crop.TryGetProperty("boundsXZ", out var bEl) && bEl.ValueKind == JsonValueKind.Array && bEl.GetArrayLength() >= 4
            ? [bEl[0].GetDouble(), bEl[1].GetDouble(), bEl[2].GetDouble(), bEl[3].GetDouble()]
            : [ox, oz, ox + w * cell, oz + h * cell];

        var counts = root.TryGetProperty("counts", out var cEl) ? cEl.Clone() : default;
        var manifest = new
        {
            ok = true,
            seedId,
            seed = WorldSeedParser.GetInt(root, "seed"),
            siteName = WorldSeedParser.GetStr(root, "siteName"),
            heightsVariant = WorldSeedParser.GetStr(root, "heightsVariant"),
            cellSizeMeters = cell,
            crop = new { originXZ = new[] { ox, oz }, width = w, height = h, boundsXZ = bounds, minY, maxY },
            seaLevel,
            focusXZ = bldgCenter ?? [(bounds[0] + bounds[2]) * 0.5, (bounds[1] + bounds[3]) * 0.5],
            counts,
            sites,
            packMs = sw.ElapsedMilliseconds,
            sizes = new
            {
                terrainLanKb = Math.Round(terrainLan.Length / 1024.0, 1),
                terrainFastKb = Math.Round(terrainFast.Length / 1024.0, 1),
                terrainFullKb = Math.Round(terrainFull.Length / 1024.0, 1),
                roadsKb = Math.Round(roadsBin.Length / 1024.0, 1),
                roadsMajorKb = Math.Round(roadsMajorBin.Length / 1024.0, 1),
                roadsLocalKb = Math.Round(roadsLocalBin.Length / 1024.0, 1),
                buildingsKb = Math.Round(buildingsBin.Length / 1024.0, 1),
                lotsKb = Math.Round(lotsBin.Length / 1024.0, 1)
            }
        };

        var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp + ":v2-cond")))[..16] + "\"";
        var waterGrid = new SeedWaterGrid(waterMask, w, h, cell, ox, oz, seaLevel);
        return new PackedSeedScene(stamp, etag, manifest, overlays, terrainLan, terrainFast, terrainFull, roadsBin, roadsMajorBin, roadsLocalBin, roadsRibbonsBin, buildingsBin, lotsBin, waterGrid);
    }

    private static object BuildOverlays(JsonElement root) => new
    {
        ok = true,
        sites = ExtractSites(root),
        bridges = CloneOrEmpty(root, "bridges"),
        rivers = CloneOrEmpty(root, "rivers"),
        lakes = CloneOrEmpty(root, "lakes"),
        rail = CloneOrEmpty(root, "rail"),
        tunnels = CloneOrEmpty(root, "tunnels"),
        viaducts = CloneOrEmpty(root, "viaducts"),
        pads = ExtractPadsSlim(root)
    };

    private static List<object> ExtractSites(JsonElement root)
    {
        var list = new List<object>();
        if (!root.TryGetProperty("sites", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var s in arr.EnumerateArray())
        {
            list.Add(new
            {
                name = WorldSeedParser.GetStr(s, "name"),
                kind = WorldSeedParser.GetStr(s, "kind"),
                x = Math.Round(WorldSeedParser.GetDouble(s, "x"), 1),
                y = Math.Round(WorldSeedParser.GetDouble(s, "y"), 1),
                z = Math.Round(WorldSeedParser.GetDouble(s, "z"), 1)
            });
        }
        return list;
    }

    private static List<object> ExtractPadsSlim(JsonElement root)
    {
        var list = new List<object>();
        if (!root.TryGetProperty("pads", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in arr.EnumerateArray())
        {
            if (!p.TryGetProperty("rect", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4) continue;
            list.Add(new
            {
                siteIndex = WorldSeedParser.GetInt(p, "siteIndex"),
                y = Math.Round(WorldSeedParser.GetDouble(p, "y"), 2),
                rect = new[] { r[0].GetDouble(), r[1].GetDouble(), r[2].GetDouble(), r[3].GetDouble() }
            });
        }
        return list;
    }

    private static JsonElement CloneOrEmpty(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Array
            ? el.Clone()
            : JsonDocument.Parse("[]").RootElement.Clone();

    private sealed record SeedWaterGrid(byte[]? Mask, int W, int H, float Cell, float Ox, float Oz, float SeaLevel);

    private sealed record PackedSeedScene(
        string Stamp,
        string ETag,
        object Manifest,
        object Overlays,
        byte[] TerrainLanBin,
        byte[] TerrainFastBin,
        byte[] TerrainFullBin,
        byte[] RoadsBin,
        byte[] RoadsMajorBin,
        byte[] RoadsLocalBin,
        byte[] RoadsRibbonsBin,
        byte[] BuildingsBin,
        byte[] LotsBin,
        SeedWaterGrid Water);
}
