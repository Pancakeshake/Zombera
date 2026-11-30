using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class WorldScenePackerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly WorldScenePacker _packer;

    public WorldScenePackerTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-world-pack-" + Guid.NewGuid().ToString("N")[..10]);
        var repo = Path.Combine(_tempRoot, "repo");
        var state = Path.Combine(_tempRoot, "state");
        var wbPar = Path.Combine(_tempRoot, "wb-par");
        var sceneDir = Path.Combine(wbPar, "viewer-current", "seed-1", "scene");
        var appDir = Path.Combine(repo, "scripts", "orch", "world-viewer");
        Directory.CreateDirectory(sceneDir);
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, "index.html"), "<!doctype html><title>World Viewer</title>");

        // 5x5 Float32 terrain grid
        var heights = new float[25];
        var water = new byte[25];
        for (int i = 0; i < 25; i++) { heights[i] = 10f + i * 2f; water[i] = (byte)(i < 5 ? 1 : 0); }
        var tBytes = new byte[25 * 4];
        Buffer.BlockCopy(heights, 0, tBytes, 0, tBytes.Length);
        File.WriteAllBytes(Path.Combine(sceneDir, "terrain.bin"), tBytes);

        var sceneJson = $$"""
        {
          "version": 1,
          "seed": 1,
          "siteName": "seed-1",
          "heightsVariant": "landform-heights",
          "cellSizeMeters": 15,
          "crop": { "originXZ": [0, 0], "width": 5, "height": 5, "boundsXZ": [0, 0, 75, 75], "minY": 10, "maxY": 60 },
          "source": { "seaLevelWorldY": 5 },
          "water": { "encoding": "base64-u8", "data": "{{Convert.ToBase64String(water)}}" },
          "roads": [
            { "roadClass": "Highway", "points": [[0,12,0],[20,14,10],[40,16,20]] },
            { "roadClass": "Local", "points": [[5,11,5],[15,12,15]] }
          ],
          "buildings": [
            { "rect": [10, 10, 12, 8], "yaw": 45, "y": 14, "district": 1, "use": "store", "heightMeters": 9.5, "plinthMeters": 1.8 },
            { "rect": [30, 20, 10, 10], "yaw": -1.5708, "y": 18, "district": 0, "use": "house", "heightMeters": 6.0 }
          ],
          "lots": [
            { "rect": [8, 8, 16, 12], "y": 14 }
          ],
          "sites": [{ "name": "City_1", "kind": "Metropolis", "x": 35, "y": 20, "z": 35 }],
          "bridges": [], "rivers": [], "lakes": [], "rail": [], "tunnels": [], "viaducts": [], "pads": [],
          "counts": { "buildings": 2, "roads": 2, "lots": 1 }
        }
        """;
        File.WriteAllText(Path.Combine(sceneDir, "scene.json"), sceneJson);

        var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: state);
        var wv = new WorldViewerService(opts, wbParRootOverride: wbPar);
        _packer = new WorldScenePacker(opts, wv);
    }

    [Fact]
    public void BinaryPackingAndStaticApp_WorkAndBlockTraversal()
    {
        var (mCode, mBody) = _packer.GetManifest("seed-1");
        Assert.Equal(200, mCode);
        using var mDoc = JsonDocument.Parse(JsonSerializer.Serialize(mBody));
        Assert.Equal("seed-1", mDoc.RootElement.GetProperty("seedId").GetString());

        var (tCode, tFast, _) = _packer.GetBinaryLayer("seed-1", "terrain", step: 2);
        Assert.Equal(200, tCode);
        Assert.NotNull(tFast);
        Assert.Equal("ZWT1", Encoding.ASCII.GetString(tFast!, 0, 4));
        Assert.Equal(3u, BinaryPrimitives.ReadUInt32LittleEndian(tFast.AsSpan(4, 4))); // (5-1)/2+1 = 3

        var (rCode, rBin, _) = _packer.GetBinaryLayer("seed-1", "roads");
        Assert.Equal(200, rCode);
        Assert.Equal("ZWR1", Encoding.ASCII.GetString(rBin!, 0, 4));
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(rBin.AsSpan(4, 4))); // 2 highway segments

        var (rmCode, rmBin, _) = _packer.GetBinaryLayer("seed-1", "roads-major");
        Assert.Equal(200, rmCode);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(rmBin!.AsSpan(4, 4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(rmBin.AsSpan(16, 4))); // no local streets

        var (rlCode, rlBin, _) = _packer.GetBinaryLayer("seed-1", "roads-local");
        Assert.Equal(200, rlCode);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(rlBin!.AsSpan(4, 4)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(rlBin.AsSpan(16, 4))); // 1 local street

        var (tLanCode, tLan, _) = _packer.GetBinaryLayer("seed-1", "terrain", step: 4);
        Assert.Equal(200, tLanCode);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(tLan!.AsSpan(4, 4))); // (5-1)/4+1 = 2

        var (bCode, bBin, _) = _packer.GetBinaryLayer("seed-1", "buildings");
        Assert.Equal(200, bCode);
        Assert.Equal("ZWB2", Encoding.ASCII.GetString(bBin!, 0, 4));
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(bBin.AsSpan(4, 4)));
        Assert.Equal(10u, BinaryPrimitives.ReadUInt32LittleEndian(bBin.AsSpan(8, 4)));
        // Building 0: yaw=45 deg -> rad, use="store" (1), plinth=1.8
        Assert.InRange(BinaryPrimitives.ReadSingleLittleEndian(bBin.AsSpan(12 + 24, 4)), 0.78f, 0.79f);
        Assert.Equal(1f, BinaryPrimitives.ReadSingleLittleEndian(bBin.AsSpan(12 + 32, 4)));
        Assert.InRange(BinaryPrimitives.ReadSingleLittleEndian(bBin.AsSpan(12 + 36, 4)), 1.79f, 1.81f);
        // Building 1: yaw=-1.5708 rad kept intact, use="house" (0)
        Assert.InRange(BinaryPrimitives.ReadSingleLittleEndian(bBin.AsSpan(12 + 40 + 24, 4)), -1.58f, -1.56f);
        Assert.Equal(0f, BinaryPrimitives.ReadSingleLittleEndian(bBin.AsSpan(12 + 40 + 32, 4)));

        var (lCode, lBin, _) = _packer.GetBinaryLayer("seed-1", "lots");
        Assert.Equal(200, lCode);
        Assert.Equal("ZWL1", Encoding.ASCII.GetString(lBin!, 0, 4));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(lBin.AsSpan(4, 4)));

        Assert.Equal(400, _packer.GetManifest("../etc").Code);
        Assert.True(_packer.ResolveAppFile("index.html").Ok);
        Assert.Equal(400, _packer.ResolveAppFile("../secrets.json").StatusCode);
    }

    [Fact]
    public void BuildingKitIndex_MergesKitGlbsAndCustomLayouts()
    {
        var kitDir = Path.Combine(_tempRoot, "wb-par", "viewer-current", "kit");
        Directory.CreateDirectory(kitDir);
        File.WriteAllBytes(Path.Combine(kitDir, "house-cottage.glb"), [0x67, 0x6C, 0x54, 0x46]);
        File.WriteAllText(Path.Combine(kitDir, "index.json"),
            """[{"name":"house-cottage","width":12.2,"depth":11.8,"height":7.5,"file":"house-cottage.glb"}]""");

        var customDir = Path.Combine(_tempRoot, "state", "hub", "custom-buildings");
        Directory.CreateDirectory(customDir);
        File.WriteAllText(Path.Combine(customDir, "custom-villa.json"),
            """{"id":"custom-villa","storeyHeight":3.2,"levels":[{"level":0,"outline":[[0,0],[16,0],[16,12],[0,12]]}]}""");

        var body = _packer.GetBuildingKitIndex();
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var root = doc.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal(1, root.GetProperty("glbCount").GetInt32());
        Assert.Equal(1, root.GetProperty("customCount").GetInt32());
        Assert.Equal(2, root.GetProperty("count").GetInt32());
    }

    [Fact]
    public void CustomProps_SaveAndReadRoundTrip()
    {
        var items = new List<WorldCustomPropItem>
        {
            new("street-lamp-1", "CurvedArmStreetLamp", "Street", 120.5, 14.2, 88.0, 90, 1.1, 1200, [0.8, 5.2, 1.4])
        };
        var (sCode, _) = _packer.SaveCustomProps("seed-1", items, "Cody");
        Assert.Equal(200, sCode);

        var (gCode, body) = _packer.GetCustomProps("seed-1");
        Assert.Equal(200, gCode);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        Assert.Equal("Cody", doc.RootElement.GetProperty("actor").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("items").GetArrayLength());
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
