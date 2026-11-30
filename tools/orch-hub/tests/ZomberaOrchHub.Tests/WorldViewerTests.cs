using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class WorldViewerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _repoRoot;
    private readonly string _dataDir;
    private readonly string _wbParRoot;
    private readonly WorldViewerService _svc;

    public WorldViewerTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-world-test-" + Guid.NewGuid().ToString("N")[..10]);
        _repoRoot = Path.Combine(_tempRoot, "repo");
        _dataDir = Path.Combine(_tempRoot, "data");
        _wbParRoot = Path.Combine(_tempRoot, "wb-par");

        // 1. Adopted baseline run: runs/P3-R186fl
        var blMaps = Path.Combine(_wbParRoot, "runs", "P3-R186fl", "maps");
        var blSeed1 = Path.Combine(blMaps, "chain", "seed-1");
        Directory.CreateDirectory(blSeed1);
        File.WriteAllText(Path.Combine(_wbParRoot, "current-baseline.txt"), "runs/P3-R186fl\n");
        File.WriteAllText(Path.Combine(blSeed1, "timings.json"), """
        {
          "seed": 1, "scaleDivisor": 1, "grid": {"width": 801, "height": 801, "cellSizeMeters": 15},
          "rivers": 31, "lakes": 8, "pads": 46, "citySites": 46, "landmarkSites": 0, "biomeCount": 8,
          "validateClean": true, "validate": "clean",
          "highways": {"count": 52, "lengthMeters": 122444.39},
          "roads": {"crossings": 79, "tunnels": 3},
          "totalMs": 225079,
          "steps": [
            {"name": "6-landforms", "ms": 600, "allocBytes": 3145728, "nested": false},
            {"name": "10c-nested", "ms": 20, "allocBytes": 1024, "nested": true}
          ]
        }
        """);
        var pngBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jU4sAAAAASUVORK5CYII=");
        File.WriteAllBytes(Path.Combine(blMaps, "world-seed-1-regional-terrain.png"), pngBytes);
        File.WriteAllBytes(Path.Combine(blMaps, "chain", "world-seed-1.png"), pngBytes);

        // 2. Latest completed experimental run: runs/P22-R3s
        var latMaps = Path.Combine(_wbParRoot, "runs", "P22-R3s", "maps");
        var latSeed1 = Path.Combine(latMaps, "chain", "seed-1");
        Directory.CreateDirectory(latSeed1);
        File.WriteAllText(Path.Combine(latSeed1, "timings.json"), """
        {"seed":1,"grid":{"width":801,"height":801,"cellSizeMeters":15},"rivers":31,"lakes":8,"pads":46,"citySites":46,"biomeCount":8,"validateClean":true,"validate":"clean","highways":{"count":52,"lengthMeters":120000},"roads":{"crossings":79,"tunnels":3},"totalMs":117065,"steps":[{"name":"6-landforms","ms":500,"allocBytes":2097152,"nested":false}]}
        """);
        File.WriteAllBytes(Path.Combine(latMaps, "world-seed-1-regional-terrain.png"), pngBytes);

        // 3. viewer-current/seed-1 + kit + edge-kit
        var vc = Path.Combine(_wbParRoot, "viewer-current");
        var vcSeed1 = Path.Combine(vc, "seed-1");
        Directory.CreateDirectory(Path.Combine(vcSeed1, "viewer"));
        Directory.CreateDirectory(Path.Combine(vcSeed1, "scene", "placements"));
        Directory.CreateDirectory(Path.Combine(vc, "kit"));
        Directory.CreateDirectory(Path.Combine(vc, "edge-kit"));
        File.WriteAllText(Path.Combine(vc, "SOURCE.txt"), "runs/P3-R186fl\n");
        File.WriteAllText(Path.Combine(vcSeed1, "index.html"), "<!doctype html><title>Seed 1</title>");
        File.WriteAllText(Path.Combine(vcSeed1, "viewer", "index.html"), "<!doctype html><title>3D</title>");
        File.WriteAllText(Path.Combine(vcSeed1, "viewer", "viewer.js"), "console.log('ok');");
        File.WriteAllText(Path.Combine(vcSeed1, "scene", "scene.json"), "{\"seed\":1}");
        File.WriteAllBytes(Path.Combine(vcSeed1, "scene", "terrain.bin"), [0, 0, 0, 0]);
        File.WriteAllText(Path.Combine(vcSeed1, "scene", "placements", "index.json"), "{\"files\":[]}");
        File.WriteAllBytes(Path.Combine(vcSeed1, "map2d.png"), pngBytes);
        File.WriteAllBytes(Path.Combine(vcSeed1, "terrain.png"), pngBytes);
        File.WriteAllText(Path.Combine(vcSeed1, "report.json"), """
        {"checks":[{"name":"rail grade > 3%","count":0,"worst":0,"examples":[]},{"name":"pad range","count":4,"worst":12.5,"examples":[{"x":4140.5,"z":8857.5,"value":12.5}]}]}
        """);
        File.WriteAllText(Path.Combine(vc, "kit", "index.json"), "{}");
        File.WriteAllBytes(Path.Combine(vc, "kit", "house.glb"), [0x67, 0x6C, 0x54, 0x46]);
        File.WriteAllText(Path.Combine(vc, "edge-kit", "index.json"), "{}");
        File.WriteAllBytes(Path.Combine(vc, "edge-kit", "lamp.glb"), [0x67, 0x6C, 0x54, 0x46]);
        File.WriteAllText(Path.Combine(_wbParRoot, "secret.sh"), "#!/bin/sh");

        // 4. Legacy repo archive chain + saved Unity city
        var repoChain1 = Path.Combine(_repoRoot, "artifacts", "offline-world", "chain", "seed-1");
        Directory.CreateDirectory(repoChain1);
        Directory.CreateDirectory(Path.Combine(_repoRoot, "artifacts", "offline-world", "chain", "img"));
        File.WriteAllText(Path.Combine(repoChain1, "timings.json"), """
        {"seed":1,"grid":{"width":801,"height":801,"cellSizeMeters":15},"rivers":1,"lakes":1,"pads":13,"citySites":13,"biomeCount":8,"validateClean":false,"validate":"old","highways":{"count":17,"lengthMeters":30513},"roads":{"crossings":3,"tunnels":7},"totalMs":25154,"steps":[]}
        """);
        File.WriteAllBytes(Path.Combine(_repoRoot, "artifacts", "offline-world", "chain", "img", "chain-seed-1.png"), pngBytes);

        var savedDir = Path.Combine(_repoRoot, "artifacts", "offline-world", "road-kit", "20261113-saved-world-viewer");
        Directory.CreateDirectory(savedDir);
        File.WriteAllText(Path.Combine(savedDir, "index.html"), "<!doctype html><title>Saved</title>");

        Directory.CreateDirectory(_dataDir);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: _repoRoot, stateRootOverride: _dataDir);
        _svc = new WorldViewerService(opts, _wbParRoot);
    }

    [Fact]
    public void Catalog_DiscoversBaselineLatestViewerAndRepoSeeds()
    {
        var json = JsonSerializer.Serialize(_svc.GetCatalog(forceRefresh: true));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal("P3-R186fl", root.GetProperty("baselineRun").GetString());
        Assert.Equal("P22-R3s", root.GetProperty("latestRun").GetString());
        Assert.Equal("baseline-seed-1", root.GetProperty("defaultSeedId").GetString());

        var vc = root.GetProperty("viewerCurrent");
        Assert.True(vc.GetProperty("available").GetBoolean());
        Assert.True(vc.GetProperty("hasKit").GetBoolean());
        Assert.True(vc.GetProperty("hasEdgeKit").GetBoolean());
        Assert.Equal(1, vc.GetProperty("seedCount").GetInt32());

        var saved = root.GetProperty("savedCityViewer");
        Assert.True(saved.GetProperty("available").GetBoolean());

        var seeds = root.GetProperty("seeds");
        Assert.Equal(3, seeds.GetArrayLength());
        var first = seeds[0];
        Assert.Equal("baseline-seed-1", first.GetProperty("id").GetString());
        Assert.True(first.GetProperty("has3dViewer").GetBoolean());
        Assert.True(first.GetProperty("viewerMatchesRun").GetBoolean());
        Assert.Equal(1, first.GetProperty("steps").GetArrayLength());
        Assert.Equal(2, first.GetProperty("report").GetProperty("checkCount").GetInt32());
    }

    [Fact]
    public void MapsReportsAndViewerAssets_ServeCleanlyAndBlockEscape()
    {
        var regMap = _svc.ResolveSeedMap("baseline-seed-1", "regional");
        Assert.True(regMap.Ok);
        Assert.Equal("image/png", regMap.Mime);
        Assert.NotNull(regMap.ETag);

        var badMap = _svc.ResolveSeedMap("../etc", "regional");
        Assert.False(badMap.Ok);
        Assert.Equal(400, badMap.StatusCode);

        var (repCode, _) = _svc.ReadSeedReport("baseline-seed-1");
        Assert.Equal(200, repCode);

        var html = _svc.ResolveViewerFile("current", "seed-1/viewer/index.html");
        Assert.True(html.Ok);
        Assert.Contains("text/html", html.Mime);

        var glb = _svc.ResolveViewerFile("current", "kit/house.glb");
        Assert.True(glb.Ok);
        Assert.Equal("model/gltf-binary", glb.Mime);

        var bin = _svc.ResolveViewerFile("current", "seed-1/scene/terrain.bin");
        Assert.True(bin.Ok);
        Assert.Equal("application/octet-stream", bin.Mime);

        var saved = _svc.ResolveViewerFile("saved-city", "index.html");
        Assert.True(saved.Ok);

        var escape = _svc.ResolveViewerFile("current", "../secret.sh");
        Assert.False(escape.Ok);
        Assert.Equal(400, escape.StatusCode);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
