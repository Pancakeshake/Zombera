// WorldSimService.cs — Hosts live per-seed Zombera WorldSimEngine instances and serves
// real Zombera vehicle LOD2 FBX/texture assets for close-range traffic LOD swapping.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Services;

public sealed class WorldSimService
{
    private static readonly Regex SeedIdRx = new(@"^seed-\d{1,3}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Dictionary<string, (string Folder, string Prefix)> VehicleMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sedan"] = ("Sedan", "Sedan"),
        ["white_ute"] = ("White_Ute", "White_Ute"),
        ["black_jeep"] = ("Black_Jeep", "Black_Jeep"),
        ["white_jeep"] = ("White_Jeep", "White_Jeep"),
        ["police"] = ("Police_Interceptor", "Police_Interceptor"),
        ["harley"] = ("Harley", "Harley")
    };

    private sealed record CachedEngine(string Stamp, WorldSimEngine Engine);

    private readonly HubOptions _options;
    private readonly WorldViewerService _worldViewer;
    private readonly ConcurrentDictionary<string, CachedEngine> _engines = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _loadGate = new();

    public WorldSimService(HubOptions options, WorldViewerService worldViewer)
    {
        _options = options;
        _worldViewer = worldViewer;
    }

    public (int Code, object Body) Step(string seedId, WorldSimStepRequest? req)
    {
        if (!IsValidSeedId(seedId))
            return (400, new { ok = false, error = "invalid seed id" });
        var engine = TryGetOrCreateEngine(seedId);
        if (engine is null)
            return (404, new { ok = false, error = $"world scene not found for {seedId}" });

        var frame = engine.Step(req ?? new WorldSimStepRequest());
        return (200, frame);
    }

    public (int Code, object Body) GetBuildingDetail(string seedId, int buildingIdx, float camX, float camZ)
    {
        if (!IsValidSeedId(seedId))
            return (400, new { ok = false, error = "invalid seed id" });
        var engine = TryGetOrCreateEngine(seedId);
        if (engine is null)
            return (404, new { ok = false, error = $"world scene not found for {seedId}" });

        var b = engine.GetBuildingDetail(buildingIdx, camX, camZ);
        if (b is null)
            return (404, new { ok = false, error = "building index out of range" });

        return (200, new { ok = true, seedId, building = b });
    }

    public StaticFileResult ResolveVehicleAsset(string kind, string assetType)
    {
        var key = (kind ?? "").Trim().ToLowerInvariant();
        if (!VehicleMap.TryGetValue(key, out var spec))
            return new(false, 404, "unknown vehicle kind", null, null, null);

        var root = Path.Combine(_options.Config.RepoRoot, "Assets", "02_Shared", "Meshes", "Vehicles", spec.Folder);
        string full;
        string mime;
        if (string.Equals(assetType, "fbx", StringComparison.OrdinalIgnoreCase))
        {
            full = Path.Combine(root, spec.Prefix + "_LOD2.fbx");
            if (!File.Exists(full)) full = Path.Combine(root, spec.Prefix + "_LOD1.fbx");
            mime = "application/octet-stream";
        }
        else if (string.Equals(assetType, "texture", StringComparison.OrdinalIgnoreCase))
        {
            full = Path.Combine(root, "Textures", spec.Prefix + "_BaseColor.png");
            mime = "image/png";
        }
        else
        {
            return new(false, 400, "invalid vehicle asset type", null, null, null);
        }

        if (!File.Exists(full))
            return new(false, 404, "vehicle asset missing", null, null, null);

        var fi = new FileInfo(full);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
        return new(true, 200, null, mime, full, etag);
    }

    private WorldSimEngine? TryGetOrCreateEngine(string seedId)
    {
        var sceneDir = _worldViewer.ResolveSeedSceneDir(seedId);
        if (string.IsNullOrEmpty(sceneDir)) return null;
        var sceneJson = Path.Combine(sceneDir, "scene.json");
        var terrainBin = Path.Combine(sceneDir, "terrain.bin");
        if (!File.Exists(sceneJson) || !File.Exists(terrainBin)) return null;

        var fi = new FileInfo(sceneJson);
        var stamp = $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}";
        if (_engines.TryGetValue(seedId, out var cached) && cached.Stamp == stamp)
            return cached.Engine;

        lock (_loadGate)
        {
            if (_engines.TryGetValue(seedId, out cached) && cached.Stamp == stamp)
                return cached.Engine;

            var loaded = WorldSimSceneLoader.Load(sceneJson, terrainBin);
            var engine = new WorldSimEngine(seedId, loaded);
            _engines[seedId] = new CachedEngine(stamp, engine);
            return engine;
        }
    }

    private static bool IsValidSeedId(string? id) => !string.IsNullOrWhiteSpace(id) && SeedIdRx.IsMatch(id.Trim());
}
