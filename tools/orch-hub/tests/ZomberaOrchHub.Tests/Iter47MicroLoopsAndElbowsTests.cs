using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter47MicroLoopsAndElbowsTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() => LoadCachedSeed(1));
    private static readonly Lazy<LoadedWorldSimScene?> Seed2Cache = new(() => LoadCachedSeed(2));

    [Fact]
    public void PinchedCurbSizedSelfLoop_PrunesTeardropHookAndPreservesFrontageStub()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #3: 49m curb-sized self-loop (id=11) attached to 22m frontage stub (id=10)
        var raw = new List<RoadPolyline>
        {
            Rd(10, 7f, new(189, 164), new(209, 154)),
            Rd(11, 7f, new(189, 164), new(179, 166), new(170, 156), new(177, 153), new(189, 164)), // pinched self-loop (prune)
            Rd(12, 7f, new(209, 154), new(213, 122)),
            Rd(13, 7f, new(209, 154), new(320, 153), new(320, 95)),
            Rd(14, 9f, new(111, 100), new(213, 122), new(320, 95))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 190f, Y = 45f, Z = 150f, Width = 8f, Depth = 7f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 199f, Y = 45f, Z = 150f, Width = 5f, Depth = 5f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 168f, 178f, 152f, 166f), "Expected pinched curb-sized 180-deg self-loop pruned");
        Assert.True(AnyPointInBox(cond, 206f, 216f, 125f, 156f), "Expected surviving corner street preserved for adjacent houses");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1390f, 9958f, 45f);
            Assert.False(AnyPointInBox(near, 1368f, 1378f, 9951f, 9965f), "Expected seed-1 #3 pinched self-loop rd#1306 pruned");
            Assert.True(AnyPointInBox(near, 1406f, 1416f, 9924f, 9956f), "Expected seed-1 #3/#8 surviving corner street preserved");
        }
    }

    [Fact]
    public void MicroSingleBuildingTriangleAndBacksideSliver_PrunesReturnLegsKeepingCleanSingleSideAccess()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-2 #4: tiny micro-triangle wrapping b#1 + backside sliver loop
        var raw = new List<RoadPolyline>
        {
            Rd(20, 6f, new(150, 194), new(179, 224)),
            Rd(21, 6f, new(179, 224), new(192, 236)),
            Rd(22, 7f, new(192, 236), new(192, 255)),
            Rd(23, 7f, new(192, 255), new(192, 330), new(268, 332)),
            Rd(24, 7f, new(162, 242), new(179, 224)), // micro-triangle cross-return (prune)
            Rd(25, 7f, new(162, 242), new(171, 255), new(192, 255)), // backside sliver return (prune after merge)
            Rd(26, 7f, new(133, 214), new(144, 236), new(162, 242)),
            Rd(27, 7f, new(133, 214), new(150, 194)),
            Rd(28, 7f, new(112, 184), new(104, 207), new(133, 214)),
            Rd(29, 6f, new(112, 184), new(150, 194)),
            Rd(30, 6f, new(192, 236), new(268, 220), new(268, 332)),
            Rd(31, 6f, new(112, 184), new(112, 140), new(268, 140), new(268, 220))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 180f, Y = 45f, Z = 242f, Width = 6f, Depth = 6f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 126f, Y = 45f, Z = 194f, Width = 7f, Depth = 7f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 204f, Y = 45f, Z = 246f, Width = 12f, Depth = 6f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 160f, 174f, 232f, 258f), "Expected micro-triangle return leg & backside sliver pruned");
        Assert.True(AnyPointInBox(cond, 176f, 194f, 222f, 256f), "Expected main single-side access streets preserved");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(8678f, 9538f, 65f);
            Assert.False(AnyPointInBox(near, 8658f, 8676f, 9532f, 9558f), "Expected seed-2 #4 tiny triangle rd#3144 & backside return rd#1260 pruned");
            Assert.True(AnyPointInBox(near, 8686f, 8696f, 9532f, 9558f), "Expected seed-2 #4 clean corner access for b#3473 preserved");
        }
    }

    [Fact]
    public void SharpPointedLakesideElbow_ShiftsClearOfHouseAndFitsSmoothContinuousRadiusCurve()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-2 #8: continuous 7m street making sharp pointed corner at (158, 147) right beside house at (171, 158)
        var raw = new List<RoadPolyline>
        {
            Rd(40, 7f, new(240, 100), new(210, 125), new(182, 137), new(158, 147), new(166, 175), new(168, 209)),
            Rd(41, 9f, new(100, 195), new(168, 209), new(240, 225)),
            Rd(42, 6f, new(100, 195), new(100, 100), new(240, 100), new(240, 225))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 171f, Y = 45f, Z = 158f, Width = 9f, Depth = 6f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        var elbowRd = cond.First(r => r.pointsXZ.Any(p => p.x >= 140f && p.x <= 185f && p.y >= 132f && p.y <= 172f));
        Assert.True(MinLocalTurnDot(elbowRd.pointsXZ, 140f, 185f, 132f, 175f) >= 0.78f,
            "Expected sharp pointed elbow replaced by smooth continuous-radius curve");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9662f, 9455f, 65f);
            var s2Elbow = near.First(r => r.pointsXZ.Any(p => p.x >= 9644f && p.x <= 9672f && p.y >= 9435f && p.y <= 9468f));
            var minDot = MinLocalTurnDot(s2Elbow.pointsXZ, 9640f, 9680f, 9432f, 9475f);
            Assert.True(minDot >= 0.78f, $"Expected seed-2 #8 lakeside elbow smooth (min local dot >= 0.78), got {minDot:F3}");
        }
    }

    private static float MinLocalTurnDot(List<Vector2> pts, float minX, float maxX, float minZ, float maxZ)
    {
        var minDot = 1f;
        for (var i = 2; i < pts.Count - 2; i++)
        {
            var p = pts[i];
            if (p.x < minX || p.x > maxX || p.y < minZ || p.y > maxZ) continue;
            var a = (pts[i] - pts[i - 2]).normalized;
            var b = (pts[i + 2] - pts[i]).normalized;
            minDot = MathF.Min(minDot, Vector2.Dot(a, b));
        }
        return minDot;
    }

    private static RoadPolyline Rd(int id, float w, params Vector2[] pts) =>
        new() { id = id, roadClass = RoadClass.Local, widthMeters = w, pointsXZ = new(pts), profileY = new() };

    private static WorldTerrainSampler FlatTerrain()
    {
        var heights = new float[44 * 44];
        for (var i = 0; i < heights.Length; i++) heights[i] = 45f;
        return new WorldTerrainSampler(heights, 44, 44, 15f, 0f, 0f);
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
