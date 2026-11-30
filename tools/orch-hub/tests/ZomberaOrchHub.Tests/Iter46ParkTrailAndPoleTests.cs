using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter46ParkTrailAndPoleTests
{
    private const string WbParRoot = @"A:\ZomberaTemp\wb-par";
    private const string RepoRoot = @"A:\Zombera";
    private static readonly Lazy<LoadedWorldSimScene?> CachedSeed1 = new(() => SeedExists("seed-1") ? LoadScene("seed-1") : null);
    private static readonly Lazy<LoadedWorldSimScene?> CachedSeed2 = new(() => SeedExists("seed-2") ? LoadScene("seed-2") : null);

    [Fact]
    public void Seed1Shot02PocketParkAndReservePaths_HaveZeroIntrudingTrailsTreesOrPlanters()
    {
        var s1 = CachedSeed1.Value;
        var s2 = CachedSeed2.Value;
        if (s1 == null || s2 == null) return;
        var packer = CreateRealPacker();

        // Shot 02 pocket park center cell(36, 233) using unity-street-furnishings.js hash01
        float pkX = 36 * 44f + 22f + (JsHash01(36, 233) - 0.5f) * 14f;
        float pkZ = 233 * 44f + 22f + (JsHash01(242, 32) - 0.5f) * 14f;

        var (c1, b1) = packer.GetBaselineDressing("seed-1", 1583f, 10278f, 240f, s1);
        Assert.Equal(200, c1);
        var m1 = AuditPathClearance(b1, pkX, pkZ, 20f);

        var (c2, b2) = packer.GetBaselineDressing("seed-2", 9208f, 9460f, 480f, s2);
        Assert.Equal(200, c2);
        var m2 = AuditPathClearance(b2, -1e9f, -1e9f, 0f);

        Console.WriteLine($"  [DIAG #4] seed1Shot02PocketParkIntrusions={m1.PocketIntrusions} seed1PathHits={m1.PathHits} seed1MouthHits={m1.MouthHits} seed2PathHits={m2.PathHits} seed2MouthHits={m2.MouthHits} seed1Trails={m1.Trails} seed2Trails={m2.Trails}");

        Assert.Equal(0, m1.PocketIntrusions);
        Assert.Equal(0, m1.PathHits);
        Assert.Equal(0, m1.MouthHits);
        Assert.Equal(0, m2.PathHits);
        Assert.Equal(0, m2.MouthHits);
    }

    [Fact]
    public void Seed2Shot10AndSeed1ReserveTrails_AreDenseContinuousAndPassEvalFenceSlot()
    {
        var s1 = CachedSeed1.Value;
        var s2 = CachedSeed2.Value;
        if (s1 == null || s2 == null) return;
        var packer = CreateRealPacker();

        var (c2, b2) = packer.GetBaselineDressing("seed-2", 9208f, 9460f, 480f, s2);
        Assert.Equal(200, c2);
        var a2 = AuditTrailContinuity(b2, s2.Terrain, 9208f, 9460f, 465f);

        var (c1, b1) = packer.GetBaselineDressing("seed-1", 1643f, 10158f, 480f, s1);
        Assert.Equal(200, c1);
        var a1 = AuditTrailContinuity(b1, s1.Terrain, 1643f, 10158f, 465f);

        Console.WriteLine($"  [DIAG #6 seed-2 Shot10] trails={a2.Trails} segs={a2.Segs} maxStep={a2.MaxStep:F2}m evalDrops={a2.EvalDrops} crownViol={a2.CrownViolations} poleHits={a2.PoleHits} orphanGaps={a2.OrphanCenterGaps}");
        Console.WriteLine($"  [DIAG #6 seed-1 Shot09] trails={a1.Trails} segs={a1.Segs} maxStep={a1.MaxStep:F2}m evalDrops={a1.EvalDrops} crownViol={a1.CrownViolations} poleHits={a1.PoleHits} orphanGaps={a1.OrphanCenterGaps}");

        Assert.True(a2.Trails >= 2, $"Expected >=2 reserve trails in seed-2 Shot 10, got {a2.Trails}");
        Assert.True(a2.MaxStep <= 3.45f, $"Expected dense step <= 3.45m on seed-2, got {a2.MaxStep:F2}m");
        Assert.Equal(0, a2.EvalDrops);
        Assert.Equal(0, a2.CrownViolations);
        Assert.Equal(0, a2.PoleHits);
        Assert.Equal(0, a2.OrphanCenterGaps);

        Assert.True(a1.Trails >= 2, $"Expected >=2 reserve trails in seed-1 Shot 09, got {a1.Trails}");
        Assert.True(a1.MaxStep <= 3.45f, $"Expected dense step <= 3.45m on seed-1, got {a1.MaxStep:F2}m");
        Assert.Equal(0, a1.EvalDrops);
        Assert.Equal(0, a1.CrownViolations);
        Assert.Equal(0, a1.PoleHits);
        Assert.Equal(0, a1.OrphanCenterGaps);
    }

    [Fact]
    public void Seed1Shot06AndCityWideUtilityPoles_HaveZeroTwinPairsUnder14mAndRemappedWires()
    {
        var s1 = CachedSeed1.Value;
        var s2 = CachedSeed2.Value;
        if (s1 == null || s2 == null) return;
        var packer = CreateRealPacker();

        var (c6, b6) = packer.GetBaselineDressing("seed-1", 960f, 10180f, 240f, s1);
        Assert.Equal(200, c6);
        var p6 = AuditPowerPolesAndWires(b6, 973f, 10205f, 15f);

        var (c1, b1) = packer.GetBaselineDressing("seed-1", 1643f, 10158f, 480f, s1);
        Assert.Equal(200, c1);
        var p1 = AuditPowerPolesAndWires(b1, 0f, 0f, 0f);

        var (c2, b2) = packer.GetBaselineDressing("seed-2", 9208f, 9460f, 480f, s2);
        Assert.Equal(200, c2);
        var p2 = AuditPowerPolesAndWires(b2, 0f, 0f, 0f);

        Console.WriteLine($"  [DIAG #9] shot06Poles={p6.Poles} shot06InTwinZone={p6.InFocusZone} shot06Twins<14m={p6.TwinPairs} shot06MinSep={p6.MinSep:F2}m shot06DegenWires={p6.DegenerateWires} shot06ValidWires={p6.ValidWires}");
        Console.WriteLine($"  [DIAG #9] seed1CityPoles={p1.Poles} twins<14m={p1.TwinPairs} minSep={p1.MinSep:F2}m degenWires={p1.DegenerateWires} | seed2CityPoles={p2.Poles} twins<14m={p2.TwinPairs} minSep={p2.MinSep:F2}m degenWires={p2.DegenerateWires}");

        Assert.True(p6.InFocusZone <= 1, $"Expected <=1 surviving pole in Shot 06 twin zone, got {p6.InFocusZone}");
        Assert.Equal(0, p6.TwinPairs);
        Assert.Equal(0, p6.DegenerateWires);
        Assert.True(p6.ValidWires >= 2, $"Expected >=2 valid remapped wires in Shot 06, got {p6.ValidWires}");
        Assert.Equal(0, p1.TwinPairs);
        Assert.Equal(0, p1.DegenerateWires);
        Assert.Equal(0, p2.TwinPairs);
        Assert.Equal(0, p2.DegenerateWires);
    }

    private static (int Trails, int PocketIntrusions, int PathHits, int MouthHits) AuditPathClearance(
        object body, float pkX, float pkZ, float pkRad)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var trails = new List<float[]>();
        var mouths = new List<(float X, float Z)>();
        int pocketIntrusions = 0;

        foreach (var pl in doc.RootElement.GetProperty("polylines").EnumerateArray())
        {
            if ((pl.GetProperty("p").GetString() ?? "") != "Reserve_Trail_Gravel") continue;
            var arr = ReadPts(pl.GetProperty("pts"));
            trails.Add(arr);
            int n = arr.Length / 3;
            if (n >= 2) mouths.Add((arr[(n - 1) * 3], arr[(n - 1) * 3 + 2]));
            for (int i = 0; i < n; i++)
            {
                float x = arr[i * 3], z = arr[i * 3 + 2];
                if (pkRad > 0f && (x - pkX) * (x - pkX) + (z - pkZ) * (z - pkZ) <= pkRad * pkRad)
                    pocketIntrusions++;
            }
        }

        int pathHits = 0, mouthHits = 0;
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            string c = it.GetProperty("c").GetString() ?? "", p = it.GetProperty("p").GetString() ?? "";
            bool isVegOrPlanter = c == "trees" || p.Contains("Tree", StringComparison.OrdinalIgnoreCase)
                || p.Contains("Pine", StringComparison.OrdinalIgnoreCase) || p.Contains("Shrub", StringComparison.OrdinalIgnoreCase)
                || p.Contains("Bush", StringComparison.OrdinalIgnoreCase) || p.Contains("Hedge", StringComparison.OrdinalIgnoreCase)
                || p.Contains("Planter", StringComparison.OrdinalIgnoreCase);
            if (!isVegOrPlanter) continue;
            float x = it.GetProperty("x").GetSingle(), z = it.GetProperty("z").GetSingle();
            if (MinDistToTrails(trails, x, z) < 2.6f) pathHits++;
            if (MinDistToPoints(mouths, x, z) < 3.2f) mouthHits++;
        }
        return (trails.Count, pocketIntrusions, pathHits, mouthHits);
    }

    private static (int Trails, int Segs, float MaxStep, int EvalDrops, int CrownViolations, int PoleHits, int OrphanCenterGaps)
        AuditTrailContinuity(object body, WorldTerrainSampler terrain, float qx, float qz, float checkRad)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var poles = new List<(float X, float Z)>();
        var clearings = new List<(float X, float Z)>();
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            string c = it.GetProperty("c").GetString() ?? "", p = it.GetProperty("p").GetString() ?? "";
            float x = it.GetProperty("x").GetSingle(), z = it.GetProperty("z").GetSingle();
            if (c == "power") poles.Add((x, z));
            else if (p == "Reserve_Clearing_Node") clearings.Add((x, z));
        }

        var starts = new List<(float X, float Z)>();
        var allTrailPts = new List<float[]>();
        int trails = 0, segs = 0, evalDrops = 0, crownViol = 0, poleHits = 0;
        float maxStep = 0f;

        foreach (var pl in doc.RootElement.GetProperty("polylines").EnumerateArray())
        {
            if ((pl.GetProperty("p").GetString() ?? "") != "Reserve_Trail_Gravel") continue;
            var pts = ReadPts(pl.GetProperty("pts"));
            int n = pts.Length / 3;
            if (n < 2) continue;
            trails++;
            allTrailPts.Add(pts);
            starts.Add((pts[0], pts[2]));

            for (int i = 1; i < n; i++)
            {
                segs++;
                float ax = pts[(i - 1) * 3], az = pts[(i - 1) * 3 + 2];
                float bx = pts[i * 3], bz = pts[i * 3 + 2];
                float len = MathF.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (len > maxStep) maxStep = len;
                float mx = 0.5f * (ax + bx), mz = 0.5f * (az + bz);
                float ux = (bx - ax) / MathF.Max(1e-4f, len), uz = (bz - az) / MathF.Max(1e-4f, len);
                float h0 = terrain.Sample(ax, az), h1 = terrain.Sample(bx, bz), hm = terrain.Sample(mx, mz);
                float dy = h1 - h0, sl = MathF.Abs(dy) / MathF.Max(0.5f, len);
                float hs = MathF.Max(MathF.Abs(hm - h0), MathF.Abs(h1 - hm)) / MathF.Max(0.25f, len * 0.5f);
                float sag = hm - 0.5f * (h0 + h1);
                float cs = MathF.Abs(terrain.Sample(mx - uz, mz + ux) - terrain.Sample(mx + uz, mz - ux)) * 0.5f;
                if (sl > 0.34f || MathF.Abs(dy) > 1.15f || hs > 0.42f || MathF.Abs(sag) > 0.45f || cs > 0.48f) evalDrops++;
                if (MathF.Abs(sag) > 0.26f || cs > 0.35f) crownViol++;
                if (MinDistToPoints(poles, mx, mz) < 1.8f) poleHits++;
            }
        }

        // Check for minor-reserve center gap: if a trail start inside checkRad is NOT inside a clearing, it should not sit 3..15m away from another start!
        int orphanGaps = 0;
        for (int i = 0; i < starts.Count; i++)
        {
            if ((starts[i].X - qx) * (starts[i].X - qx) + (starts[i].Z - qz) * (starts[i].Z - qz) > checkRad * checkRad) continue;
            if (MinDistToPoints(clearings, starts[i].X, starts[i].Z) <= 7.5f) continue;
            bool joined = false, nearGap = false;
            for (int j = 0; j < allTrailPts.Count; j++)
            {
                if (j == i) continue;
                float d = MinDistToSingleTrail(allTrailPts[j], starts[i].X, starts[i].Z);
                if (d <= 0.5f) { joined = true; break; }
                if (d > 2.0f && d < 16.0f) nearGap = true;
            }
            if (!joined && nearGap) orphanGaps++;
        }
        return (trails, segs, maxStep, evalDrops, crownViol, poleHits, orphanGaps);
    }

    private static (int Poles, int InFocusZone, int TwinPairs, float MinSep, int DegenerateWires, int ValidWires)
        AuditPowerPolesAndWires(object body, float fx, float fz, float fRad)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var poles = new List<(float X, float Z)>();
        int inZone = 0;
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            if ((it.GetProperty("c").GetString() ?? "") != "power") continue;
            float x = it.GetProperty("x").GetSingle(), z = it.GetProperty("z").GetSingle();
            poles.Add((x, z));
            if (fRad > 0f && (x - fx) * (x - fx) + (z - fz) * (z - fz) <= fRad * fRad) inZone++;
        }

        int twins = 0;
        float minSep = float.MaxValue;
        for (int i = 0; i < poles.Count; i++)
        for (int j = i + 1; j < poles.Count; j++)
        {
            float d = MathF.Sqrt((poles[i].X - poles[j].X) * (poles[i].X - poles[j].X)
                + (poles[i].Z - poles[j].Z) * (poles[i].Z - poles[j].Z));
            if (d < minSep) minSep = d;
            if (d < 13.99f) twins++;
        }

        int degen = 0, valid = 0;
        foreach (var pl in doc.RootElement.GetProperty("polylines").EnumerateArray())
        {
            if ((pl.GetProperty("c").GetString() ?? "") != "power") continue;
            var pts = ReadPts(pl.GetProperty("pts"));
            int n = pts.Length / 3;
            for (int i = 1; i < n; i++)
            {
                float d = MathF.Sqrt((pts[i * 3] - pts[(i - 1) * 3]) * (pts[i * 3] - pts[(i - 1) * 3])
                    + (pts[i * 3 + 2] - pts[(i - 1) * 3 + 2]) * (pts[i * 3 + 2] - pts[(i - 1) * 3 + 2]));
                if (d < 1.5f) degen++;
                else valid++;
            }
        }
        return (poles.Count, inZone, twins, poles.Count >= 2 ? minSep : 999f, degen, valid);
    }

    private static float[] ReadPts(JsonElement el)
    {
        var arr = new float[el.GetArrayLength()];
        for (int i = 0; i < arr.Length; i++) arr[i] = el[i].GetSingle();
        return arr;
    }

    private static float JsHash01(int x, int z)
    {
        double s = Math.Sin(x * 12.9898 + z * 78.233) * 43758.5453;
        return (float)(s - Math.Floor(s));
    }

    private static float MinDistToTrails(List<float[]> trails, float x, float z)
    {
        float best = float.MaxValue;
        for (int t = 0; t < trails.Count; t++)
        {
            float d = MinDistToSingleTrail(trails[t], x, z);
            if (d < best) best = d;
        }
        return best;
    }

    private static float MinDistToSingleTrail(float[] pts, float x, float z)
    {
        float best = float.MaxValue;
        for (int i = 3; i < pts.Length; i += 3)
        {
            float ax = pts[i - 3], az = pts[i - 1], abx = pts[i] - ax, abz = pts[i + 2] - az;
            float l2 = abx * abx + abz * abz;
            float u = l2 > 1e-4f ? Math.Clamp(((x - ax) * abx + (z - az) * abz) / l2, 0f, 1f) : 0f;
            float d = MathF.Sqrt((x - (ax + abx * u)) * (x - (ax + abx * u)) + (z - (az + abz * u)) * (z - (az + abz * u)));
            if (d < best) best = d;
        }
        return best;
    }

    private static float MinDistToPoints(List<(float X, float Z)> pts, float x, float z)
    {
        float best = float.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            float d = MathF.Sqrt((pts[i].X - x) * (pts[i].X - x) + (pts[i].Z - z) * (pts[i].Z - z));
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
        var tmpState = Path.Combine(@"A:\ZomberaTemp\ps-temp", "iter46-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpState);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: RepoRoot, stateRootOverride: tmpState);
        var viewer = new WorldViewerService(opts, wbParRootOverride: WbParRoot);
        return new WorldScenePacker(opts, viewer);
    }
}
