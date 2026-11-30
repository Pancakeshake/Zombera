using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class BuildingLibraryTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _repoRoot;
    private readonly string _dataDir;
    private readonly BuildingLibraryService _svc;

    public BuildingLibraryTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-bldg-test-" + Guid.NewGuid().ToString("N")[..10]);
        _repoRoot = Path.Combine(_tempRoot, "repo");
        _dataDir = Path.Combine(_tempRoot, "data");
        var libDir = Path.Combine(_repoRoot, "artifacts", "offline-world", "building-library");
        Directory.CreateDirectory(Path.Combine(libDir, "layouts"));
        Directory.CreateDirectory(Path.Combine(libDir, "models"));
        Directory.CreateDirectory(Path.Combine(_repoRoot, "scripts", "orch", "building-viewer"));
        Directory.CreateDirectory(Path.Combine(_repoRoot, "scripts", "orch", "asset-viewer"));
        Directory.CreateDirectory(_dataDir);

        File.WriteAllText(Path.Combine(libDir, "catalog.json"), """
        {
          "schema": "zombera.offline-city-buildings/1",
          "models": {
            "ambulance-station": {
              "name": "Ambulance Station",
              "obj": "models/ambulance-station.obj",
              "layout": "layouts/ambulance-station.json",
              "source": "approved",
              "checks": { "check_overlaps": 0, "check_layout_shell": 0, "check_layout_roofs": 0, "check_part_reuse": 1 }
            }
          }
        }
        """);
        File.WriteAllText(Path.Combine(libDir, "layouts", "ambulance-station.json"), """
        {"id":"ambulance_station","storeys":1,"grid":0.5,"levels":[{"level":0,"outline":[[0,0],[12,0],[12,10],[0,10]],"rooms":[]}]}
        """);
        File.WriteAllText(Path.Combine(libDir, "models", "ambulance-station.obj"), "o test_part\nv 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
        File.WriteAllText(Path.Combine(libDir, "models", "kit-materials.mtl"), "newmtl KitSlot_wall\nKd 0.7 0.7 0.65\n");
        File.WriteAllText(Path.Combine(_repoRoot, "scripts", "orch", "building-viewer", "index.html"), "<!doctype html><title>test</title>");
        File.WriteAllText(Path.Combine(_repoRoot, "scripts", "orch", "asset-viewer", "viewport-engine.js"), "var OrchEngine={};");
        File.WriteAllText(Path.Combine(_repoRoot, "scripts", "orch", "secret.ps1"), "# nope");

        var opts = HubOptions.LoadOrCreate(repoRootOverride: _repoRoot, stateRootOverride: _dataDir);
        _svc = new BuildingLibraryService(opts);
    }

    [Fact]
    public void CatalogAndLayoutRead_WorksAndRejectsTraversal()
    {
        var catJson = JsonSerializer.Serialize(_svc.GetCatalog());
        using var catDoc = JsonDocument.Parse(catJson);
        Assert.Equal(1, catDoc.RootElement.GetProperty("count").GetInt32());
        Assert.Equal(1, catDoc.RootElement.GetProperty("cleanCount").GetInt32());

        var (okCode, _) = _svc.ReadLayout("ambulance-station");
        Assert.Equal(200, okCode);

        var (badCode, _) = _svc.ReadLayout("../catalog");
        Assert.Equal(400, badCode);
    }

    [Fact]
    public void ObjMtlAndStaticViewers_ServeCleanlyAndBlockEscape()
    {
        var obj = _svc.ResolveObjFile("ambulance-station");
        Assert.True(obj.Ok);
        Assert.NotNull(obj.ETag);

        var mtl = _svc.ResolveMtlFile();
        Assert.True(mtl.Ok);

        var bHtml = _svc.ResolveStaticViewerFile("building-viewer", "index.html");
        Assert.True(bHtml.Ok);
        Assert.Contains("text/html", bHtml.Mime);

        var engine = _svc.ResolveStaticViewerFile("asset-viewer", "viewport-engine.js");
        Assert.True(engine.Ok);

        var escape = _svc.ResolveStaticViewerFile("building-viewer", "../secret.ps1");
        Assert.False(escape.Ok);
    }

    [Fact]
    public void CustomLayout_SaveReadCatalogAndDeleteRoundTrip()
    {
        using var doc = JsonDocument.Parse("""{"id":"my_custom","storeys":2,"levels":[{"level":0,"rooms":[]}]}""");
        var (saveCode, _) = _svc.SaveCustomLayout("my-custom-house", "My Custom House", doc.RootElement, "Cody");
        Assert.Equal(200, saveCode);

        var (readCode, _) = _svc.ReadLayout("my-custom-house");
        Assert.Equal(200, readCode);

        var catJson = JsonSerializer.Serialize(_svc.GetCatalog());
        using var catDoc = JsonDocument.Parse(catJson);
        Assert.Equal(2, catDoc.RootElement.GetProperty("count").GetInt32());
        Assert.Equal(1, catDoc.RootElement.GetProperty("customCount").GetInt32());

        var (delCode, _) = _svc.DeleteCustomLayout("my-custom-house");
        Assert.Equal(200, delCode);

        var (afterDel, _) = _svc.ReadLayout("my-custom-house");
        Assert.Equal(404, afterDel);
    }

    [Fact]
    public void UmaCivilianGlb_ServesValidVariant_AndRejectsInvalid()
    {
        var umaDir = Path.Combine(_repoRoot, "artifacts", "master-body-export");
        Directory.CreateDirectory(umaDir);
        File.WriteAllBytes(Path.Combine(umaDir, "UMA_Human_Male_Body.glb"), "glTF"u8.ToArray());

        var ok = _svc.ResolveUmaCivilianGlb("male.glb");
        Assert.True(ok.Ok);
        Assert.Equal("model/gltf-binary", ok.Mime);

        var fb = _svc.ResolveUmaCivilianGlb("female.glb");
        Assert.True(fb.Ok);

        var bad = _svc.ResolveUmaCivilianGlb("../secret");
        Assert.False(bad.Ok);
        Assert.Equal(400, bad.StatusCode);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
