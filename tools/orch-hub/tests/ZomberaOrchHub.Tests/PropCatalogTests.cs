using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class PropCatalogTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _repoRoot;
    private readonly string _dataDir;
    private readonly string _condranRoot;
    private readonly string _propConvRoot;
    private readonly string _sharedWorkRoot;
    private readonly PropCatalogService _svc;

    public PropCatalogTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-prop-test-" + Guid.NewGuid().ToString("N")[..10]);
        _repoRoot = Path.Combine(_tempRoot, "repo");
        _dataDir = Path.Combine(_tempRoot, "data");
        _condranRoot = Path.Combine(_tempRoot, "condran");
        _propConvRoot = Path.Combine(_tempRoot, "prop-conv");
        _sharedWorkRoot = Path.Combine(_tempRoot, "shared-work");

        var pngBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jU4sAAAAASUVORK5CYII=");

        // Prop 1: Over 1000/m budget (4498 tris / 1.393m = 3229/m), missing LODs, dry-run mapped to shared lib
        var p1Dir = Path.Combine(_condranRoot, "Condran_Game_Ready", "Props", "Bathroom", "Accessories", "DarkHeatedTowelRail");
        Directory.CreateDirectory(p1Dir);
        File.WriteAllBytes(Path.Combine(p1Dir, "preview.png"), pngBytes);
        File.WriteAllBytes(Path.Combine(p1Dir, "SM_DarkHeatedTowelRail.fbx"), [0x4B, 0x61, 0x79, 0x64]);
        File.WriteAllBytes(Path.Combine(p1Dir, "T_DarkHeatedTowelRail_1_BaseColor.png"), pngBytes);
        File.WriteAllText(Path.Combine(p1Dir, "DarkHeatedTowelRail.json"), """
        {
          "status": "PASS", "tool": "publish_converted", "asset_name": "DarkHeatedTowelRail",
          "source": {"relpath": "Models\\Bathroom\\dark-heated-towel-rail-024.fbx"},
          "published": {"category": "Bathroom", "subcategory": "Accessories"},
          "tris": {"source": 8284, "final": 4498, "helpers_removed": 0},
          "bbox_m": {"size": [0.6, 0.05, 1.393], "diagonal_m": 1.518},
          "textures": [{"role": "BaseColor", "file": "T_DarkHeatedTowelRail_1_BaseColor.png"}],
          "flags": ["user_accepted", "converted"],
          "outputs": {"fbx": "SM_DarkHeatedTowelRail.fbx", "preview": "preview.png"},
          "publish_time": "2026-11-24T14:51:13",
          "provenance": {"texture_policy": "legacy_four_atlas"}
        }
        """);

        // Dryrun map for Prop 1
        var dryDir = Path.Combine(_sharedWorkRoot, "dryrun", "library-map");
        Directory.CreateDirectory(dryDir);
        File.WriteAllText(Path.Combine(dryDir, "DarkHeatedTowelRail.json"), """
        {
          "asset": "DarkHeatedTowelRail",
          "materials": [
            {"slot": "flat_paint", "group": "Other", "id": "FP-01", "tint": "charcoal", "tint_rgb": [50,52,55], "dE_after": 1.8, "close": true, "source": "M_Rail", "surface": "metal", "cannot_carry": null, "kept_original": false, "textured": false}
          ]
        }
        """);

        // Prop 2: Passes 1000/m rule (1200 tris / 2.0m = 600/m), has LOD1+LOD2, CONVERTED to shared lib
        var p2Dir = Path.Combine(_condranRoot, "Condran_Game_Ready", "Props", "Furniture", "Seating", "ConcreteBench");
        Directory.CreateDirectory(p2Dir);
        File.WriteAllBytes(Path.Combine(p2Dir, "preview.png"), pngBytes);
        File.WriteAllBytes(Path.Combine(p2Dir, "SM_ConcreteBench.fbx"), [0x4B, 0x61, 0x79, 0x64]);
        File.WriteAllBytes(Path.Combine(p2Dir, "SM_ConcreteBench_LOD1.fbx"), [0x4B, 0x61]);
        File.WriteAllBytes(Path.Combine(p2Dir, "SM_ConcreteBench_LOD2.fbx"), [0x4B]);
        File.WriteAllText(Path.Combine(p2Dir, "ConcreteBench.json"), """
        {
          "status": "PASS", "tool": "publish_converted", "asset_name": "ConcreteBench",
          "source": {"relpath": "Models\\Furniture\\concrete-bench-001.fbx"},
          "published": {"category": "Furniture", "subcategory": "Seating"},
          "tris": {"source": 5000, "final": 1200},
          "bbox_m": {"size": [2.0, 0.6, 0.5], "diagonal_m": 2.15},
          "flags": ["converted"],
          "outputs": {"fbx": "SM_ConcreteBench.fbx", "preview": "preview.png"},
          "publish_time": "2026-11-26T04:00:00",
          "provenance": {"texture_policy": "shared_surface_library"}
        }
        """);
        File.WriteAllText(Path.Combine(p2Dir, "library-map.json"), """
        {
          "asset": "ConcreteBench",
          "materials": [
            {"slot": "brick_common", "group": "Walls", "id": "BR-18", "tint": "white", "tint_rgb": [235,232,225], "dE_after": 2.1, "close": true, "source": "M_Bench", "surface": "concrete", "cannot_carry": null, "kept_original": false, "textured": true}
          ]
        }
        """);

        // Unconverted Blender source render
        var renDir = Path.Combine(_propConvRoot, "catalog-coverage", "renders");
        Directory.CreateDirectory(renDir);
        File.WriteAllBytes(Path.Combine(renDir, "bathroom__unconverted-soap-dish-001.png"), pngBytes);

        // Shared Surface Library
        var sslDir = Path.Combine(_condranRoot, "Condran_Material_Texture", "Shared_Surface_Library");
        var brickDir = Path.Combine(sslDir, "slots", "Walls", "brick_common");
        Directory.CreateDirectory(brickDir);
        File.WriteAllBytes(Path.Combine(brickDir, "brick_common_albedo.png"), pngBytes);
        File.WriteAllBytes(Path.Combine(brickDir, "brick_common_normal.png"), pngBytes);
        File.WriteAllBytes(Path.Combine(brickDir, "brick_common_mask.png"), pngBytes);
        File.WriteAllText(Path.Combine(sslDir, "slots.json"), """
        [
          {"slice":3,"slot":"brick_common","group":"Walls","id":"BR-18","tints":["white","red"],"tileMetres":2.0,"files":{"albedo":"slots/Walls/brick_common/brick_common_albedo.png","normal":"slots/Walls/brick_common/brick_common_normal.png","mask":"slots/Walls/brick_common/brick_common_mask.png"},"stats":{"metalShare":0.0,"tintShare":0.86,"smoothP5":0.36,"smoothP95":0.59,"albedoLumMedian":0.75}}
        ]
        """);
        File.WriteAllText(Path.Combine(sslDir, "palette.json"), """
        [{"name":"white","rgb":[235,232,225],"source":"base","uses":6}]
        """);

        // Static prop-catalog UI file
        Directory.CreateDirectory(Path.Combine(_repoRoot, "scripts", "orch", "prop-catalog"));
        File.WriteAllText(Path.Combine(_repoRoot, "scripts", "orch", "prop-catalog", "index.html"), "<!doctype html><title>Props</title>");
        File.WriteAllText(Path.Combine(_repoRoot, "scripts", "orch", "secret.ps1"), "# no");
        Directory.CreateDirectory(_dataDir);

        var opts = HubOptions.LoadOrCreate(repoRootOverride: _repoRoot, stateRootOverride: _dataDir);
        _svc = new PropCatalogService(opts, _condranRoot, _propConvRoot, _sharedWorkRoot);
    }

    [Fact]
    public void CatalogQuery_Computes1000RuleLodAndSharedMaterialStatus()
    {
        var json = JsonSerializer.Serialize(_svc.QueryProps(new PropQueryArgs("", "all", "all", "all", "all", "all", "", "ratio-desc", 1, 48, true)));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("ok").GetBoolean());
        var sum = root.GetProperty("summary");
        Assert.Equal(3, sum.GetProperty("totalProps").GetInt32());
        Assert.Equal(2, sum.GetProperty("gameReadyCount").GetInt32());
        Assert.Equal(1, sum.GetProperty("renderOnlyCount").GetInt32());
        Assert.Equal(1, sum.GetProperty("pass1000Count").GetInt32());
        Assert.Equal(1, sum.GetProperty("over1000Count").GetInt32());
        Assert.Equal(1, sum.GetProperty("lodOkCount").GetInt32());
        Assert.Equal(1, sum.GetProperty("lodMissingCount").GetInt32());
        Assert.Equal(1, sum.GetProperty("sharedConvertedCount").GetInt32());
        Assert.Equal(1, sum.GetProperty("sharedMappedCount").GetInt32());

        var items = root.GetProperty("items");
        Assert.Equal("DarkHeatedTowelRail", items[0].GetProperty("assetName").GetString());
        Assert.Equal("over", items[0].GetProperty("rule1000Status").GetString());
        Assert.Equal("missing", items[0].GetProperty("lodStatus").GetString());
        Assert.Equal("mapped", items[0].GetProperty("sharedMatStatus").GetString());

        Assert.Equal("ConcreteBench", items[1].GetProperty("assetName").GetString());
        Assert.Equal("pass", items[1].GetProperty("rule1000Status").GetString());
        Assert.Equal("ok", items[1].GetProperty("lodStatus").GetString());
        Assert.Equal("converted", items[1].GetProperty("sharedMatStatus").GetString());
    }

    [Fact]
    public void SharedMaterialsPreviewTexturesAndSecurityGuards_WorkCleanly()
    {
        var matJson = JsonSerializer.Serialize(_svc.GetSharedMaterialLibrary(forceRefresh: true));
        using var doc = JsonDocument.Parse(matJson);
        Assert.Equal(1, doc.RootElement.GetProperty("slotCount").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("paletteCount").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("slots")[0].GetProperty("convertedPropCount").GetInt32());

        Assert.True(_svc.ResolveSharedMaterialTexture("Walls", "brick_common", "albedo").Ok);
        Assert.True(_svc.ResolvePropPreview("bathroom-accessories-darkheatedtowelrail").Ok);
        Assert.True(_svc.ResolvePropFbx("furniture-seating-concretebench").Ok);
        Assert.True(_svc.ResolvePropTexture("bathroom-accessories-darkheatedtowelrail", "T_DarkHeatedTowelRail_1_BaseColor.png").Ok);
        Assert.False(_svc.ResolvePropTexture("bathroom-accessories-darkheatedtowelrail", "../secret.json").Ok);
        Assert.True(_svc.ResolveStaticViewerFile("index.html").Ok);
        Assert.False(_svc.ResolveStaticViewerFile("../secret.ps1").Ok);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
