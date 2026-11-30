using System.Text.Json;
using Xunit;
using Zombera.World.Population;
using Zombera.World.Roads;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter47ParkedVehicleClearanceTests
{
    private const string WbParRoot = @"A:\ZomberaTemp\wb-par";
    private const string RepoRoot = @"A:\Zombera";
    private static readonly Lazy<LoadedWorldSimScene?> CachedSeed1 = new(() => SeedExists("seed-1") ? LoadScene("seed-1") : null);
    private static readonly Lazy<LoadedWorldSimScene?> CachedSeed2 = new(() => SeedExists("seed-2") ? LoadScene("seed-2") : null);

    [Fact]
    public void Seed1Shot05StorefrontB3499_EliminatesStairAndRetainingWallClippingCars()
    {
        var s1 = CachedSeed1.Value;
        if (s1 == null) return;
        var packer = CreateRealPacker();

        var (code, body) = packer.GetBaselineDressing("seed-1", 1701.8f, 10175.6f, 120f, s1);
        Assert.Equal(200, code);

        var cars = ExtractParkedCars(body);
        int stairCarHits = cars.Count(c => MathF.Sqrt((c.X - 1696.01f) * (c.X - 1696.01f) + (c.Z - 10192.90f) * (c.Z - 10192.90f)) < 2.5f);
        int wallCarHits = cars.Count(c => MathF.Sqrt((c.X - 1707.44f) * (c.X - 1707.44f) + (c.Z - 10192.90f) * (c.Z - 10192.90f)) < 2.5f);

        var audit = AuditAllParkedCars(cars, s1, 1701.8f, 10175.6f, 120f);
        Console.WriteLine($"  [DIAG #1 Shot05 b[3499]] carsKept={cars.Count} stairCar(1696.01,10192.90)={stairCarHits} wallCar(1707.44,10192.90)={wallCarHits} bldgHits={audit.BldgHits} stairHits={audit.StairHits} sidewalkHits={audit.SidewalkHits}");

        Assert.Equal(0, stairCarHits);
        Assert.Equal(0, wallCarHits);
        Assert.Equal(0, audit.BldgHits);
        Assert.Equal(0, audit.StairHits);
        Assert.Equal(0, audit.SidewalkHits);
        Assert.True(cars.Count >= 2, $"Expected valid open-lot cars to survive near Shot 05, got {cars.Count}");
    }

    [Fact]
    public void Seed1AndSeed2CityWideParkedVehicles_ZeroObbCollisionsWithBuildingsStairsOrSidewalks()
    {
        var s1 = CachedSeed1.Value;
        var s2 = CachedSeed2.Value;
        if (s1 == null || s2 == null) return;
        var packer = CreateRealPacker();

        // Compare raw (unconditioned) vs guarded (conditioned) collision counts
        var (_, raw1Body) = packer.GetBaselineDressing("seed-1", 1583.4f, 10277.7f, 480f, null);
        var raw1Audit = AuditAllParkedCars(ExtractParkedCars(raw1Body), s1, 1583.4f, 10277.7f, 480f);

        var (c1, body1) = packer.GetBaselineDressing("seed-1", 1583.4f, 10277.7f, 480f, s1);
        Assert.Equal(200, c1);
        var cars1 = ExtractParkedCars(body1);
        var a1 = AuditAllParkedCars(cars1, s1, 1583.4f, 10277.7f, 480f);

        var (_, raw2Body) = packer.GetBaselineDressing("seed-2", 9208f, 9460f, 480f, null);
        var raw2Audit = AuditAllParkedCars(ExtractParkedCars(raw2Body), s2, 9208f, 9460f, 480f);

        var (c2, body2) = packer.GetBaselineDressing("seed-2", 9208f, 9460f, 480f, s2);
        Assert.Equal(200, c2);
        var cars2 = ExtractParkedCars(body2);
        var a2 = AuditAllParkedCars(cars2, s2, 9208f, 9460f, 480f);

        Console.WriteLine($"  [DIAG #1 seed-1 BEFORE] total={raw1Audit.Total} bldgHits={raw1Audit.BldgHits} stairHits={raw1Audit.StairHits} sidewalkHits={raw1Audit.SidewalkHits}");
        Console.WriteLine($"  [DIAG #1 seed-1 AFTER ] kept={cars1.Count} bldgHits={a1.BldgHits} stairHits={a1.StairHits} sidewalkHits={a1.SidewalkHits}");
        Console.WriteLine($"  [DIAG #1 seed-2 BEFORE] total={raw2Audit.Total} bldgHits={raw2Audit.BldgHits} stairHits={raw2Audit.StairHits} sidewalkHits={raw2Audit.SidewalkHits}");
        Console.WriteLine($"  [DIAG #1 seed-2 AFTER ] kept={cars2.Count} bldgHits={a2.BldgHits} stairHits={a2.StairHits} sidewalkHits={a2.SidewalkHits}");

        Assert.True(raw1Audit.BldgHits + raw1Audit.StairHits + raw1Audit.SidewalkHits > 0, "Expected raw seed-1 baseline to contain colliding parked cars");
        Assert.Equal(0, a1.BldgHits);
        Assert.Equal(0, a1.StairHits);
        Assert.Equal(0, a1.SidewalkHits);
        Assert.True(cars1.Count >= 40, $"Expected >=40 clean parked cars in seed-1 city, got {cars1.Count}");

        Assert.Equal(0, a2.BldgHits);
        Assert.Equal(0, a2.StairHits);
        Assert.Equal(0, a2.SidewalkHits);
        Assert.True(cars2.Count >= 12, $"Expected >=12 clean parked cars in seed-2 city, got {cars2.Count}");
    }

    private readonly record struct ParkedCarRec(string Prefab, float X, float Z, float YawDeg);

    private static List<ParkedCarRec> ExtractParkedCars(object body)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var list = new List<ParkedCarRec>();
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            if ((it.GetProperty("c").GetString() ?? "") != "parked") continue;
            list.Add(new ParkedCarRec(
                it.GetProperty("p").GetString() ?? "",
                it.GetProperty("x").GetSingle(),
                it.GetProperty("z").GetSingle(),
                it.GetProperty("yaw").GetSingle()));
        }
        return list;
    }

    private static (int Total, int BldgHits, int StairHits, int SidewalkHits) AuditAllParkedCars(
        List<ParkedCarRec> cars, LoadedWorldSimScene scene, float cx, float cz, float radius)
    {
        var roads = scene.QueryPolylinesNear(cx, cz, radius + 60f);
        var localBldgs = new List<(WorldSimBuildingMeta B, float Cos, float Sin, bool IsComm, int FaceMask)>();
        float r2 = (radius + 60f) * (radius + 60f);
        foreach (var b in scene.Buildings)
        {
            if ((b.X - cx) * (b.X - cx) + (b.Z - cz) * (b.Z - cz) > r2) continue;
            float cos = MathF.Cos(b.YawRad), sin = MathF.Sin(b.YawRad);
            bool isComm = b.Kind != HouseKind.Residential && !string.Equals(b.Use, "house", StringComparison.OrdinalIgnoreCase);
            float maxD = isComm ? 14.0f : 11.0f;
            float hw = b.Width * 0.5f, hd = b.Depth * 0.5f;
            int mask = 0;
            if (MinRoadEdge(roads, b.X + hw * cos, b.Z - hw * sin) <= maxD) mask |= 1;
            if (MinRoadEdge(roads, b.X - hw * cos, b.Z + hw * sin) <= maxD) mask |= 2;
            if (MinRoadEdge(roads, b.X + hd * sin, b.Z + hd * cos) <= maxD) mask |= 4;
            if (MinRoadEdge(roads, b.X - hd * sin, b.Z - hd * cos) <= maxD) mask |= 8;
            localBldgs.Add((b, cos, sin, isComm, mask));
        }

        int bHits = 0, sHits = 0, swHits = 0;
        Span<(float X, float Z)> pts = stackalloc (float, float)[9];
        foreach (var c in cars)
        {
            bool isMoto = c.Prefab.Contains("Harley", StringComparison.OrdinalIgnoreCase)
                || c.Prefab.Contains("Moto", StringComparison.OrdinalIgnoreCase)
                || c.Prefab.Contains("Bike", StringComparison.OrdinalIgnoreCase);
            float hw = isMoto ? 0.55f : 0.95f, hl = isMoto ? 1.20f : 2.35f;
            float yr = c.YawDeg * (MathF.PI / 180f), cv = MathF.Cos(yr), sv = MathF.Sin(yr);
            float rx = hw * cv, rz = -hw * sv, fx = hl * sv, fz = hl * cv;
            pts[0] = (c.X, c.Z);
            pts[1] = (c.X + rx + fx, c.Z + rz + fz); pts[2] = (c.X - rx + fx, c.Z - rz + fz);
            pts[3] = (c.X + rx - fx, c.Z + rz - fz); pts[4] = (c.X - rx - fx, c.Z - rz - fz);
            pts[5] = (c.X + fx, c.Z + fz); pts[6] = (c.X - fx, c.Z - fz);
            pts[7] = (c.X + rx, c.Z + rz); pts[8] = (c.X - rx, c.Z - rz);

            bool hb = false, hs = false, hsw = false;
            for (int i = 0; i < pts.Length; i++)
            {
                if (MinRoadEdge(roads, pts[i].X, pts[i].Z) < 2.20f) hsw = true;
                for (int k = 0; k < localBldgs.Count; k++)
                {
                    var (b, cos, sin, isComm, mask) = localBldgs[k];
                    float dx = pts[i].X - b.X, dz = pts[i].Z - b.Z;
                    float lx = dx * cos - dz * sin, lz = dx * sin + dz * cos;
                    float bhw = b.Width * 0.5f, bhd = b.Depth * 0.5f;
                    float wPad = isComm ? 1.60f : 1.05f, fPad = isComm ? 4.15f : 2.55f, sidePad = isComm ? 1.45f : 0.85f;
                    if (MathF.Abs(lx) <= bhw + wPad && MathF.Abs(lz) <= bhd + wPad) hb = true;
                    if ((mask & 1) != 0 && lx >= bhw - 0.5f && lx <= bhw + fPad && MathF.Abs(lz) <= bhd + sidePad) hs = true;
                    if ((mask & 2) != 0 && lx <= -bhw + 0.5f && lx >= -bhw - fPad && MathF.Abs(lz) <= bhd + sidePad) hs = true;
                    if ((mask & 4) != 0 && lz >= bhd - 0.5f && lz <= bhd + fPad && MathF.Abs(lx) <= bhw + sidePad) hs = true;
                    if ((mask & 8) != 0 && lz <= -bhd + 0.5f && lz >= -bhd - fPad && MathF.Abs(lx) <= bhw + sidePad) hs = true;
                }
            }
            if (hb) bHits++;
            if (hs) sHits++;
            if (hsw) swHits++;
        }
        return (cars.Count, bHits, sHits, swHits);
    }

    private static float MinRoadEdge(List<RoadPolyline> roads, float x, float z)
    {
        float best = float.MaxValue;
        for (int r = 0; r < roads.Count; r++)
        {
            var pts = roads[r].pointsXZ;
            float hw = MathF.Max(2.4f, roads[r].widthMeters * 0.5f);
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
        var tmpState = Path.Combine(@"A:\ZomberaTemp\ps-temp", "iter47-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpState);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: RepoRoot, stateRootOverride: tmpState);
        var viewer = new WorldViewerService(opts, wbParRootOverride: WbParRoot);
        return new WorldScenePacker(opts, viewer);
    }
}
