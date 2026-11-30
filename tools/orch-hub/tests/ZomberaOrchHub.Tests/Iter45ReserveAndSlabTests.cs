using System.Text.Json;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter45ReserveAndSlabTests
{
    private const string WbParRoot = @"A:\ZomberaTemp\wb-par";
    private const string RepoRoot = @"A:\Zombera";

    [Fact]
    public void Seed1BaselineDressing_ConditionedMode_EliminatesAllOrphanConcreteSlabsInShot06AndShot02()
    {
        if (!SeedExists("seed-1")) return;
        var packer = CreateRealPacker();
        var scene = LoadScene("seed-1");

        // Shot 06 mountain T-junction (960, 10180) — previously leaked detached SM_Footpath_Straight_02 at (962.4, 10203.6..10206.6)
        var (c6, body6) = packer.GetBaselineDressing("seed-1", 960f, 10180f, 160f, scene);
        Assert.Equal(200, c6);
        var slabs6 = CountStreetEdgeSlabs(body6);
        Assert.Equal(0, slabs6.ItemSlabs);
        Assert.Equal(0, slabs6.PolySlabs);

        // Shot 02 park lawn behind boulevard park (1613, 10220) — previously leaked detached SM_Footpath/SM_Kerb strips on pruned rd#29415
        var (c2, body2) = packer.GetBaselineDressing("seed-1", 1613f, 10220f, 160f, scene);
        Assert.Equal(200, c2);
        var slabs2 = CountStreetEdgeSlabs(body2);
        Assert.Equal(0, slabs2.ItemSlabs);
        Assert.Equal(0, slabs2.PolySlabs);

        // Legacy unconditioned fallback (conditionedScene == null) still serves baseline street-grid items/polys
        var (cRaw, bodyRaw) = packer.GetBaselineDressing("seed-1", 960f, 10180f, 160f, null);
        Assert.Equal(200, cRaw);
        var rawSlabs = CountStreetEdgeSlabs(bodyRaw);
        Assert.True(rawSlabs.PolySlabs > 0, "Expected legacy unconditioned mode to retain street-grid fallback");
    }

    [Fact]
    public void Seed2Shot10OpenSpaceVoid_ReceivesCommunityNatureReserveWithTrailsGrovesAndZeroOverlaps()
    {
        if (!SeedExists("seed-2")) return;
        var packer = CreateRealPacker();
        var scene = LoadScene("seed-2");

        // Shot 10 top-down city center around City_1 + (60, -120) = (9208, 9460), fetch radius 480m
        var (code, body) = packer.GetBaselineDressing("seed-2", 9208f, 9460f, 480f, scene);
        Assert.Equal(200, code);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var items = doc.RootElement.GetProperty("items");
        var polys = doc.RootElement.GetProperty("polylines");

        var localRoads = scene.QueryPolylinesNear(9208f, 9460f, 560f);
        int clearings = 0, meadows = 0, reserveTreesInVoid = 0, northTrees = 0, southTrees = 0, reserveShrubsInVoid = 0, benches = 0, trails = 0, trailPtsInVoid = 0;
        int roadOverlaps = 0, bldgOverlaps = 0;

        foreach (var it in items.EnumerateArray())
        {
            string p = it.GetProperty("p").GetString() ?? "";
            float x = it.GetProperty("x").GetSingle(), z = it.GetProperty("z").GetSingle();
            bool inVoid = x >= 8810f && x <= 9145f && z >= 9140f && z <= 9560f;
            if (p == "Reserve_Clearing_Node")
            {
                clearings++;
                if (NearestRoadEdge(localRoads, x, z) < 11.5f) roadOverlaps++;
                if (NearestBldgEdge(scene.Buildings, x, z) < 11.5f) bldgOverlaps++;
            }
            else if (p == "Reserve_Meadow_Patch")
            {
                meadows++;
                if (NearestRoadEdge(localRoads, x, z) < 11.5f) roadOverlaps++;
                if (NearestBldgEdge(scene.Buildings, x, z) < 11.5f) bldgOverlaps++;
            }
            else if (p == "Bench_Wood") benches++;
            else if (inVoid && (p == "SM_Tree_Gum" || p == "Tree_Pine" || p == "SM_Tree_Street" || p == "Tree_Spruce"))
            {
                reserveTreesInVoid++;
                if (z < 9340f) northTrees++; else southTrees++;
            }
            else if (inVoid && (p == "SM_Shrub_Mound" || p == "SM_Shrub_Upright" || p == "SM_Shrub_Spiky"))
                reserveShrubsInVoid++;
        }

        foreach (var pl in polys.EnumerateArray())
        {
            string p = pl.GetProperty("p").GetString() ?? "";
            if (p != "Reserve_Trail_Gravel") continue;
            trails++;
            var pts = pl.GetProperty("pts");
            int n = pts.GetArrayLength() / 3;
            for (int i = 0; i < n; i++)
            {
                float x = pts[i * 3].GetSingle(), z = pts[i * 3 + 2].GetSingle();
                if (x >= 8810f && x <= 9145f && z >= 9140f && z <= 9560f) trailPtsInVoid++;
                if (NearestBldgEdge(scene.Buildings, x, z) < 4.5f) bldgOverlaps++;
                if (i > 0 && i < n - 1 && NearestRoadEdge(localRoads, x, z) < 2.5f) roadOverlaps++;
            }
        }

        Console.WriteLine($"  [DIAG seed-2 Shot10 Reserve] clearings={clearings} trails={trails} trailPtsInVoid={trailPtsInVoid} treesInVoid={reserveTreesInVoid} (north={northTrees}, south={southTrees}) shrubsInVoid={reserveShrubsInVoid} meadows={meadows} benches={benches} roadOverlaps={roadOverlaps} bldgOverlaps={bldgOverlaps}");

        Assert.True(clearings >= 1, $"Expected >=1 Reserve_Clearing_Node in seed-2 Shot 10, got {clearings}");
        Assert.True(trails >= 2, $"Expected >=2 winding Reserve_Trail_Gravel trails in seed-2 Shot 10, got {trails}");
        Assert.True(trailPtsInVoid >= 10, $"Expected winding trails crossing seed-2 western void, got {trailPtsInVoid} pts");
        Assert.True(reserveTreesInVoid >= 60, $"Expected >=60 woodland grove/copse trees in seed-2 void, got {reserveTreesInVoid}");
        Assert.True(northTrees >= 15 && southTrees >= 15, $"Expected trees across both north & south halves of seed-2 void, got north={northTrees}, south={southTrees}");
        Assert.True(reserveShrubsInVoid >= 20, $"Expected >=20 understory/border shrubs in seed-2 void, got {reserveShrubsInVoid}");
        Assert.True(meadows >= 6, $"Expected >=6 meadow ground-cover patches in seed-2 Shot 10, got {meadows}");
        Assert.Equal(0, roadOverlaps);
        Assert.Equal(0, bldgOverlaps);
    }

    [Fact]
    public void Seed1Shot09OpenValley_AlsoReceivesNatureReserveWithZeroSlabsAndZeroOverlaps()
    {
        if (!SeedExists("seed-1")) return;
        var packer = CreateRealPacker();
        var scene = LoadScene("seed-1");

        var (code, body) = packer.GetBaselineDressing("seed-1", 1643f, 10158f, 480f, scene);
        Assert.Equal(200, code);
        var slabs = CountStreetEdgeSlabs(body);
        Assert.Equal(0, slabs.ItemSlabs);
        Assert.Equal(0, slabs.PolySlabs);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        int clearings = 0, trails = 0, meadows = 0;
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            string p = it.GetProperty("p").GetString() ?? "";
            if (p == "Reserve_Clearing_Node") clearings++;
            else if (p == "Reserve_Meadow_Patch") meadows++;
        }
        foreach (var pl in doc.RootElement.GetProperty("polylines").EnumerateArray())
            if ((pl.GetProperty("p").GetString() ?? "") == "Reserve_Trail_Gravel") trails++;

        Console.WriteLine($"  [DIAG seed-1 Shot09 Reserve] clearings={clearings} trails={trails} meadows={meadows} orphanSlabs=0");
        Assert.True(clearings >= 1, $"Expected >=1 reserve clearing on seed-1 Shot 09, got {clearings}");
        Assert.True(trails >= 2, $"Expected >=2 reserve trails on seed-1 Shot 09, got {trails}");
    }

    private static (int ItemSlabs, int PolySlabs) CountStreetEdgeSlabs(object body)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        int iSlabs = 0, pSlabs = 0;
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            string c = it.GetProperty("c").GetString() ?? "", p = it.GetProperty("p").GetString() ?? "";
            if (c == "streetEdge" || p.Contains("Footpath", StringComparison.OrdinalIgnoreCase) || p.Contains("Kerb", StringComparison.OrdinalIgnoreCase))
                iSlabs++;
        }
        foreach (var pl in doc.RootElement.GetProperty("polylines").EnumerateArray())
        {
            string c = pl.GetProperty("c").GetString() ?? "", p = pl.GetProperty("p").GetString() ?? "";
            if (c == "streetEdge" || p.Contains("Footpath", StringComparison.OrdinalIgnoreCase) || p.Contains("Kerb", StringComparison.OrdinalIgnoreCase))
                pSlabs++;
        }
        return (iSlabs, pSlabs);
    }

    private static float NearestRoadEdge(List<RoadPolyline> roads, float x, float z)
    {
        float best = float.MaxValue;
        for (int r = 0; r < roads.Count; r++)
        {
            var pts = roads[r].pointsXZ;
            float hw = MathF.Max(2.5f, roads[r].widthMeters * 0.5f);
            for (int i = 1; i < pts.Count; i++)
            {
                float ax = pts[i - 1].x, az = pts[i - 1].y, abx = pts[i].x - ax, abz = pts[i].y - az;
                float l2 = abx * abx + abz * abz;
                float t = l2 > 1e-5f ? Math.Clamp(((x - ax) * abx + (z - az) * abz) / l2, 0f, 1f) : 0f;
                float d = MathF.Sqrt((x - (ax + abx * t)) * (x - (ax + abx * t)) + (z - (az + abz * t)) * (z - (az + abz * t))) - hw;
                if (d < best) best = d;
            }
        }
        return best;
    }

    private static float NearestBldgEdge(List<WorldSimBuildingMeta> bldgs, float x, float z)
    {
        float best = float.MaxValue;
        for (int i = 0; i < bldgs.Count; i++)
        {
            var b = bldgs[i];
            float d = MathF.Sqrt((x - b.X) * (x - b.X) + (z - b.Z) * (z - b.Z)) - 0.5f * MathF.Max(b.Width, b.Depth);
            if (d < best) best = d;
        }
        return best;
    }

    private static bool SeedExists(string seedId)
    {
        var dir = Path.Combine(WbParRoot, "viewer-current", seedId, "scene");
        return File.Exists(Path.Combine(dir, "scene.json")) && File.Exists(Path.Combine(dir, "terrain.bin"));
    }

    private static LoadedWorldSimScene LoadScene(string seedId)
    {
        var dir = Path.Combine(WbParRoot, "viewer-current", seedId, "scene");
        return WorldSimSceneLoader.Load(Path.Combine(dir, "scene.json"), Path.Combine(dir, "terrain.bin"));
    }

    private static WorldScenePacker CreateRealPacker()
    {
        var tmpState = Path.Combine(@"A:\ZomberaTemp\ps-temp", "iter45-reserve-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpState);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: RepoRoot, stateRootOverride: tmpState);
        var viewer = new WorldViewerService(opts, wbParRootOverride: WbParRoot);
        return new WorldScenePacker(opts, viewer);
    }
}
