using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter45RoadSliverAndCollectorTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() => LoadCachedSeed(1));
    private static readonly Lazy<LoadedWorldSimScene?> Seed2Cache = new(() => LoadCachedSeed(2));

    [Fact]
    public void TwinParallelDualMouthArms_CollapsesIntoSingleSpineWithZeroCurbSliver()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-2 #3: two parallel 9m N-S arms (13.8m / 8.5m apart) joined at south by 13.7m stub
        var raw = new List<RoadPolyline>
        {
            Rd(10, 9f, new(138, 260), new(138, 178)),
            Rd(11, 9f, new(138, 178), new(139, 140)), // west twin arm
            Rd(12, 9f, new(151, 178), new(150, 140)), // east twin arm (collapse)
            Rd(13, 6f, new(151, 178), new(138, 178)), // 13m south mouth stub (collapse)
            Rd(14, 6f, new(240, 178), new(151, 178)),
            Rd(15, 6f, new(60, 140), new(139, 140)),
            Rd(16, 6f, new(150, 40), new(150, 140)),
            Rd(17, 6f, new(60, 140), new(60, 40), new(150, 40), new(240, 40), new(240, 178), new(240, 260), new(138, 260), new(60, 260), new(60, 140))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 115f, Y = 45f, Z = 139f, Width = 12f, Depth = 12f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 115f, Y = 45f, Z = 178f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 115f, Y = 45f, Z = 220f, Width = 12f, Depth = 12f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 4, X = 195f, Y = 45f, Z = 162f, Width = 12f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 5, X = 166f, Y = 45f, Z = 90f, Width = 12f, Depth = 10f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        var midArms = cond.Count(r => r.widthMeters >= 8.5f
            && r.pointsXZ.Any(p => p.x >= 132f && p.x <= 156f && p.y >= 152f && p.y <= 166f));
        Assert.Equal(1, midArms);

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(8645f, 9320f, 55f);
            var s2TwinCount = near.Count(r => r.widthMeters >= 8.5f
                && r.pointsXZ.Any(p => p.x >= 8632f && p.x <= 8656f && p.y >= 9310f && p.y <= 9328f));
            Assert.Equal(1, s2TwinCount);
            Assert.False(near.Any(r => r.widthMeters < 7f && PolyLen(r.pointsXZ) < 18f
                && r.pointsXZ.Any(p => p.x >= 8636f && p.x <= 8653f && p.y >= 9334f && p.y <= 9342f)),
                "Expected seed-2 #3 13.7m dual-mouth stub rd#21050 collapsed");
        }
    }

    [Fact]
    public void TangentialPinchedDualApproaches_MergesMinorArmUpstreamIntoCrispTJunction()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #5: minor 6m diagonal & main 9m corridor converging tangentially onto N-S road 16m apart
        var raw = new List<RoadPolyline>
        {
            Rd(20, 9f, new(90, 150), new(150, 178), new(209, 188), new(290, 188)),
            Rd(21, 6f, new(72, 62), new(120, 128), new(156, 156), new(209, 172)), // tangential pinched minor arm
            Rd(22, 7f, new(211, 70), new(209, 172), new(209, 188), new(214, 260)),
            Rd(23, 6f, new(72, 62), new(211, 70), new(290, 70), new(290, 188), new(290, 260), new(214, 260), new(90, 260), new(90, 150))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 154f, Y = 45f, Z = 138f, Width = 14f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 166f, Y = 45f, Z = 204f, Width = 14f, Depth = 10f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        // Pinched sliver zone between x=176..202 and z=160..177 should now be empty grass
        Assert.False(AnyPointInBox(cond, 176f, 202f, 160f, 177f), "Expected tangential pinched sliver eliminated");
        // Relocated T-junction should land cleanly on 9m corridor upstream (x=145..178)
        Assert.True(AnyPointInBox(cond, 145f, 178f, 168f, 186f), "Expected upstream T-junction onto 9m corridor");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1845f, 9960f, 75f);
            Assert.False(AnyPointInBox(near, 1852f, 1880f, 9940f, 9956f), "Expected seed-1 #5 pinched tangential sliver eliminated");
            Assert.True(near.Any(r => r.widthMeters <= 6.5f
                && ((r.pointsXZ[0].x >= 1805f && r.pointsXZ[0].x <= 1846f && r.pointsXZ[0].y >= 9945f && r.pointsXZ[0].y <= 9965f)
                    || (r.pointsXZ[^1].x >= 1805f && r.pointsXZ[^1].x <= 1846f && r.pointsXZ[^1].y >= 9945f && r.pointsXZ[^1].y <= 9965f))),
                "Expected seed-1 #5 rd#18820 relocated upstream onto 9m collector");
        }
    }

    [Fact]
    public void ZigzagResidentialPocketAndMicroStem_PrunesElbowCollapsesStemAndRelaxesHook()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #4: 60m 90-deg L-elbow pocket link + 17.8m collector micro-stem + 90-deg approach hook
        var raw = new List<RoadPolyline>
        {
            Rd(30, 9f, new(90, 120), new(160, 145), new(186, 157), new(226, 186), new(256, 204), new(260, 232), new(310, 275)),
            Rd(31, 6f, new(160, 145), new(148, 158)), // 17.8m micro-stem (collapse into 160,145)
            Rd(32, 6f, new(148, 158), new(80, 210)),
            Rd(33, 6f, new(148, 158), new(185, 222), new(166, 300)),
            Rd(34, 7f, new(185, 222), new(215, 226), new(226, 186)), // 60m L-elbow pocket zigzag (prune)
            Rd(35, 6f, new(260, 232), new(242, 234), new(244, 280), new(256, 320)), // 90-deg approach hook (relax)
            Rd(36, 6f, new(80, 210), new(166, 300), new(256, 320), new(310, 275), new(310, 120), new(90, 120), new(80, 210))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 198f, Y = 45f, Z = 240f, Width = 12f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 236f, Y = 45f, Z = 216f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 206f, 222f, 214f, 232f), "Expected redundant L-elbow pocket zigzag link pruned");
        Assert.False(cond.Any(r => r.widthMeters <= 6.5f && PolyLen(r.pointsXZ) < 22f
            && r.pointsXZ.Any(p => p.x >= 145f && p.x <= 162f && p.y >= 143f && p.y <= 161f)),
            "Expected 17.8m collector micro-stem collapsed into 4-way hub");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(2115f, 9990f, 85f);
            Assert.False(AnyPointInBox(near, 2140f, 2162f, 10018f, 10035f), "Expected seed-1 #4 L-elbow pocket link rd#4604 pruned");
            Assert.False(near.Any(r => r.widthMeters <= 6.5f && PolyLen(r.pointsXZ) < 22f
                && r.pointsXZ.Any(p => p.x >= 2076f && p.x <= 2093f && p.y >= 9949f && p.y <= 9967f)),
                "Expected seed-1 #4 17.8m micro-stem rd#23687 collapsed");
            var r25087 = near.FirstOrDefault(r => r.widthMeters <= 6.5f && r.pointsXZ.Any(p => Vector2.Distance(p, new(2189.1f, 10035.9f)) < 5f));
            Assert.NotNull(r25087);
            Assert.True(PolyLen(r25087!.pointsXZ) < 95.0f, $"Expected seed-1 #4 rd#25087 90-deg approach hook relaxed (<95m), got {PolyLen(r25087.pointsXZ):F1}m");
        }
    }

    private static RoadPolyline Rd(int id, float w, params Vector2[] pts) =>
        new() { id = id, roadClass = RoadClass.Local, widthMeters = w, pointsXZ = new(pts), profileY = new() };

    private static WorldTerrainSampler FlatTerrain()
    {
        var heights = new float[44 * 44];
        for (var i = 0; i < heights.Length; i++) heights[i] = 45f;
        return new WorldTerrainSampler(heights, 44, 44, 15f, 0f, 0f);
    }

    private static float PolyLen(List<Vector2> pts)
    {
        var s = 0f;
        for (var i = 1; i < pts.Count; i++) s += Vector2.Distance(pts[i - 1], pts[i]);
        return s;
    }

    private static bool AnyPointInBox(List<RoadPolyline> roads, float minX, float maxX, float minZ, float maxZ)
    {
        for (var i = 0; i < roads.Count; i++)
            for (var p = 0; p < roads[i].pointsXZ.Count; p++)
            {
                var pt = roads[i].pointsXZ[p];
                if (pt.x >= minX && pt.x <= maxX && pt.y >= minZ && pt.y <= maxZ) return true;
            }
        return false;
    }

    private static LoadedWorldSimScene? LoadCachedSeed(int seed)
    {
        var dir = $@"A:\ZomberaTemp\wb-par\viewer-current\seed-{seed}\scene";
        var json = Path.Combine(dir, "scene.json");
        var bin = Path.Combine(dir, "terrain.bin");
        return File.Exists(json) && File.Exists(bin) ? WorldSimSceneLoader.Load(json, bin) : null;
    }
}
