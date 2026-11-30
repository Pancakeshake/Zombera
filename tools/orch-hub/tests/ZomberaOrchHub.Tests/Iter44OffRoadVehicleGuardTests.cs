using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter44OffRoadVehicleGuardTests
{
    private const string WbParRoot = @"A:\ZomberaTemp\wb-par";
    private const string RepoRoot = @"A:\Zombera";

    [Fact]
    public void RoadRibbonsZwr2_UsesConditionedRoads_ZeroPrunedParkLawnOrSliverSegments()
    {
        if (!SeedExists("seed-1") || !SeedExists("seed-2")) return;

        var packer = CreateRealPacker();
        var (c1, b1, _) = packer.GetBinaryLayer("seed-1", "roads-ribbons");
        Assert.Equal(200, c1);
        Assert.NotNull(b1);
        var segs1 = DecodeZwr2(b1!);

        // seed-1 pruned park-lawn hook rd#29415 & needle chord rd#3215 must be completely absent
        Assert.Equal(0, CountSegmentsInBox(segs1, 1605f, 1618f, 10203f, 10225f));
        Assert.Equal(0, CountSegmentsInBox(segs1, 1497f, 1512f, 10072f, 10104f));
        // Live boulevard adjacent to Elias squad spawn must remain present
        Assert.True(CountSegmentsInBox(segs1, 1579f, 1588f, 10260f, 10290f) > 0, "Expected live seed-1 boulevard segments");

        var (c2, b2, _) = packer.GetBinaryLayer("seed-2", "roads-ribbons");
        Assert.Equal(200, c2);
        Assert.NotNull(b2);
        var segs2 = DecodeZwr2(b2!);

        // seed-2 pruned fan/sliver/diagonal roads must be absent while primary eastbound route stays
        Assert.Equal(0, CountSegmentsInBox(segs2, 9720f, 9765f, 9514f, 9522f));
        Assert.Equal(0, CountSegmentsInBox(segs2, 9750f, 9772f, 9528f, 9542f));
        Assert.Equal(0, CountSegmentsInBox(segs2, 9704f, 9726f, 9254f, 9278f));
        Assert.True(CountSegmentsInBox(segs2, 9750f, 9795f, 9548f, 9566f) > 0, "Expected live seed-2 eastbound route segments");
    }

    [Fact]
    public void GameSimTraffic_Seed1AndSeed2_ZeroCarsOnPrunedParkLawnOrOffConditionedRoads()
    {
        if (SeedExists("seed-1"))
            AssertAllSimCarsOnLiveRoads("seed-1", 1583.4f, 10277.7f, (1603f, 1620f, 10201f, 10227f));
        if (SeedExists("seed-2"))
            AssertAllSimCarsOnLiveRoads("seed-2", 9740f, 9520f, (9720f, 9765f, 9514f, 9522f));
    }

    [Fact]
    public void BaselineDressingParkedCarFilter_DropsOrphanLawnCars_KeepsRoadsideAndCarparkCars()
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tPacker = typeof(WorldScenePacker);
        var keptRoads = new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(100, 100), new(220, 100) }, profileY = new() }
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 160f, Y = 10f, Z = 155f, Width = 20f, Depth = 16f, Height = 8f, Use = "supermarket" }
        };
        var scene = new LoadedWorldSimScene
        {
            Polylines = keptRoads,
            RoadGrid = new() { [0L] = new() { 0 } },
            Buildings = bldgs
        };
        var roadGrid = tPacker.GetMethod("BuildLocalRoadFilterGrid", flags)!.Invoke(null, new object[] { scene, 160f, 140f, 200f })!;
        var bldgGrid = tPacker.GetMethod("BuildLocalBuildingFilterGrid", flags)!.Invoke(null, new object[] { scene, 160f, 140f, 200f })!;
        var check = tPacker.GetMethod("IsParkedCarSupportedByConditionedWorld", flags)!;

        // Roadside parked car beside live street -> kept
        Assert.True((bool)check.Invoke(null, new object[] { 140f, 110f, roadGrid, bldgGrid })!);
        // Commercial carpark car 32m off street, 18m from supermarket -> kept
        Assert.True((bool)check.Invoke(null, new object[] { 160f, 137f, roadGrid, bldgGrid })!);
        // Orphaned parked car on pruned park lawn (80m from road, 65m from building) -> dropped
        Assert.False((bool)check.Invoke(null, new object[] { 230f, 195f, roadGrid, bldgGrid })!);
    }

    private static void AssertAllSimCarsOnLiveRoads(
        string seedId, float fx, float fz, (float MinX, float MaxX, float MinZ, float MaxZ) prunedBox)
    {
        var sceneDir = Path.Combine(WbParRoot, "viewer-current", seedId, "scene");
        var scene = WorldSimSceneLoader.Load(Path.Combine(sceneDir, "scene.json"), Path.Combine(sceneDir, "terrain.bin"));
        var host = new GameSimWorldHost(seedId, scene);
        var roads = scene.QueryPolylinesNear(fx, fz, 720f);

        for (int step = 0; step < 6; step++)
        {
            var frame = host.Step(new GameSimStepRequest
            {
                FocusX = fx, FocusZ = fz, CamX = fx - 14f, CamY = 120f, CamZ = fz + 18f,
                FocusMode = "player", Ticks = 20
            });
            foreach (var car in frame.Cars)
            {
                bool inPruned = car.X >= prunedBox.MinX && car.X <= prunedBox.MaxX
                    && car.Z >= prunedBox.MinZ && car.Z <= prunedBox.MaxZ;
                Assert.False(inPruned, $"{seedId} car#{car.Id} ({car.Kind}) entered pruned lawn box at ({car.X},{car.Z})");

                var (dist, hw) = NearestRoadDistance(roads, car.X, car.Z);
                Assert.True(dist <= hw + 1.25f,
                    $"{seedId} car#{car.Id} ({car.Kind}) off conditioned road at ({car.X},{car.Z}): dist={dist:F2}m > hw+1.25={hw + 1.25f:F2}m");
            }
        }
    }

    private static (float Dist, float HalfW) NearestRoadDistance(List<RoadPolyline> roads, float x, float z)
    {
        float bestD2 = float.MaxValue, bestHw = 3.5f;
        for (int r = 0; r < roads.Count; r++)
        {
            var pts = roads[r].pointsXZ;
            float hw = MathF.Max(2.5f, roads[r].widthMeters * 0.5f);
            for (int i = 1; i < pts.Count; i++)
            {
                float ax = pts[i - 1].x, az = pts[i - 1].y;
                float abx = pts[i].x - ax, abz = pts[i].y - az;
                float l2 = abx * abx + abz * abz;
                float t = l2 > 1e-5f ? Math.Clamp(((x - ax) * abx + (z - az) * abz) / l2, 0f, 1f) : 0f;
                float dx = x - (ax + abx * t), dz = z - (az + abz * t);
                float d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestHw = hw; }
            }
        }
        return (MathF.Sqrt(bestD2), bestHw);
    }

    private static List<(float Ax, float Az, float Bx, float Bz, float W)> DecodeZwr2(byte[] buf)
    {
        Assert.Equal("ZWR2", Encoding.ASCII.GetString(buf, 0, 4));
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(4, 4));
        int stride = (int)BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(8, 4));
        Assert.Equal(8, stride);
        var list = new List<(float, float, float, float, float)>(count);
        for (int i = 0; i < count; i++)
        {
            int o = 12 + i * 32;
            float x0 = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(o, 4));
            float z0 = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(o + 8, 4));
            float x1 = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(o + 12, 4));
            float z1 = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(o + 20, 4));
            float w = BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(o + 24, 4));
            list.Add((x0, z0, x1, z1, w));
        }
        return list;
    }

    private static int CountSegmentsInBox(
        List<(float Ax, float Az, float Bx, float Bz, float W)> segs,
        float minX, float maxX, float minZ, float maxZ)
    {
        int hits = 0;
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            float mx = 0.5f * (s.Ax + s.Bx), mz = 0.5f * (s.Az + s.Bz);
            if ((s.Ax >= minX && s.Ax <= maxX && s.Az >= minZ && s.Az <= maxZ)
                || (s.Bx >= minX && s.Bx <= maxX && s.Bz >= minZ && s.Bz <= maxZ)
                || (mx >= minX && mx <= maxX && mz >= minZ && mz <= maxZ))
                hits++;
        }
        return hits;
    }

    private static bool SeedExists(string seedId)
    {
        var dir = Path.Combine(WbParRoot, "viewer-current", seedId, "scene");
        return File.Exists(Path.Combine(dir, "scene.json")) && File.Exists(Path.Combine(dir, "terrain.bin"));
    }

    private static WorldScenePacker CreateRealPacker()
    {
        var tmpState = Path.Combine(@"A:\ZomberaTemp\ps-temp", "iter44-packer-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpState);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: RepoRoot, stateRootOverride: tmpState);
        var viewer = new WorldViewerService(opts, wbParRootOverride: WbParRoot);
        return new WorldScenePacker(opts, viewer);
    }
}
