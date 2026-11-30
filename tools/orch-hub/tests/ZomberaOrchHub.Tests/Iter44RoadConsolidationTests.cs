using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter44RoadConsolidationTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() => LoadCachedSeed(1));
    private static readonly Lazy<LoadedWorldSimScene?> Seed2Cache = new(() => LoadCachedSeed(2));

    [Fact]
    public void VacantBentTwoHopBypass_PrunesEmptyWedgeLoopAndPreservesMainHubAndFrontage()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #7: bent 7m bypass (id=14) connecting (155,158) and (237,143) across empty grass
        // while 2-hop south route meets 10m Arterial at (183,181)
        var raw = new List<RoadPolyline>
        {
            new() { id = 10, roadClass = RoadClass.Arterial, widthMeters = 10f, pointsXZ = new() { new(183, 240), new(183, 181) }, profileY = new() },
            Rd(11, 6f, new(100, 110), new(155, 158), new(183, 181)),
            Rd(12, 6f, new(183, 181), new(237, 143), new(275, 110)),
            Rd(13, 6f, new(100, 110), new(100, 240), new(183, 240), new(275, 240), new(275, 110)),
            Rd(14, 7f, new(155, 158), new(193, 121), new(237, 143)) // vacant double-bent bypass (prune)
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 132f, Y = 45f, Z = 158f, Width = 14f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 150f, Y = 45f, Z = 173f, Width = 14f, Depth = 10f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 182f, 206f, 115f, 134f), "Expected vacant bent 2-hop bypass loop pruned");
        Assert.True(AnyPointInBox(cond, 178f, 190f, 176f, 186f), "Expected arterial hub south route preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1595f, 10145f, 95f);
            Assert.False(AnyPointInBox(near, 1582f, 1612f, 10114f, 10134f), "Expected seed-1 #7 vacant bent bypass rd#30561 pruned");
            Assert.True(AnyPointInBox(near, 1578f, 1588f, 10178f, 10186f), "Expected seed-1 #7 arterial hub preserved");
        }
    }

    [Fact]
    public void ShallowTriangularScrapLinks_PrunesVacantWedgesLeavingContinuousThroughStreet()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #3: 9m continuous diagonal (id=20) with two shallow vacant 6m diagonals on SW & NE sides
        var raw = new List<RoadPolyline>
        {
            Rd(20, 9f, new(160, 120), new(222, 158), new(241, 164), new(299, 179)),
            Rd(21, 6f, new(160, 120), new(172, 174)),
            Rd(22, 6f, new(172, 174), new(222, 158)), // SW vacant shallow link (prune)
            Rd(23, 6f, new(241, 164), new(304, 129)), // NE vacant shallow link (prune)
            Rd(24, 6f, new(304, 129), new(321, 165), new(299, 179)),
            Rd(25, 6f, new(172, 174), new(120, 195), new(120, 80), new(304, 80), new(304, 129)),
            Rd(26, 9f, new(160, 120), new(154, 80)),
            Rd(27, 9f, new(299, 179), new(299, 230), new(120, 230), new(120, 195))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 152f, Y = 45f, Z = 169f, Width = 10f, Depth = 18f, Height = 6f, Use = "store" },
            new() { BuildingIdx = 2, X = 282f, Y = 45f, Z = 112f, Width = 12f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 326f, Y = 45f, Z = 148f, Width = 12f, Depth = 10f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 192f, 212f, 160f, 172f), "Expected SW shallow vacant triangular link pruned");
        Assert.False(AnyPointInBox(cond, 265f, 286f, 140f, 156f), "Expected NE shallow vacant triangular link pruned");
        Assert.True(AnyPointInBox(cond, 224f, 240f, 158f, 166f), "Expected continuous 9m through boulevard preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1820f, 10150f, 110f);
            Assert.False(AnyPointInBox(near, 1792f, 1812f, 10162f, 10174f), "Expected seed-1 #3 SW shallow link rd#23407 pruned");
            Assert.False(AnyPointInBox(near, 1864f, 1888f, 10142f, 10158f), "Expected seed-1 #3 NE shallow link rd#24622 pruned");
            Assert.True(AnyPointInBox(near, 1820f, 1844f, 10156f, 10168f), "Expected seed-1 #3 continuous 9m boulevard preserved");
        }
    }

    [Fact]
    public void CrowdedFiveArmDiagonalAboveCarpark_ConsolidatesIntoCleanFourWayCrossing()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #4: 9m N-S + E-W 4-way at (136,151) + 23.5m stub to (139,174) with redundant 6m diagonal (id=35)
        var raw = new List<RoadPolyline>
        {
            Rd(30, 9f, new(45, 177), new(136, 151), new(173, 134), new(224, 156), new(275, 165)),
            Rd(31, 9f, new(121, 86), new(136, 151), new(139, 174), new(154, 293)),
            Rd(35, 6f, new(139, 174), new(181, 169), new(224, 156)), // redundant 5th diagonal (prune)
            Rd(36, 9f, new(121, 86), new(45, 86), new(45, 177), new(45, 293), new(154, 293), new(275, 293), new(275, 165))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 157f, Y = 45f, Z = 191f, Width = 16f, Depth = 12f, Height = 6f, Use = "house" },
            new() { BuildingIdx = 2, X = 230f, Y = 45f, Z = 168f, Width = 14f, Depth = 10f, Height = 6f, Use = "house" },
            new() { BuildingIdx = 3, X = 158f, Y = 45f, Z = 122f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 4, X = 106f, Y = 45f, Z = 112f, Width = 12f, Depth = 12f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 168f, 198f, 164f, 176f), "Expected redundant 5th diagonal pruned leaving crisp 4-way crossing");
        Assert.True(AnyPointInBox(cond, 132f, 142f, 147f, 156f), "Expected unified 4-way hub preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1745f, 9975f, 95f);
            Assert.False(AnyPointInBox(near, 1765f, 1805f, 9964f, 9976f), "Expected seed-1 #4 redundant 5th diagonal rd#24462 pruned");
            Assert.True(AnyPointInBox(near, 1732f, 1742f, 9947f, 9956f), "Expected seed-1 #4 unified 4-way crossing preserved");
        }
    }

    [Fact]
    public void CoastalMicroForkCluster_ConsolidatesIntoSmoothCurveAndWellSpacedTJunction()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-2 #2: two micro-spaced hubs (158,212) and (175,206) joined by 18m stub (id=44)
        // with 9m W/ESE coastal road, 7m descending shore road, and 6m acute ENE branch (id=43)
        var raw = new List<RoadPolyline>
        {
            Rd(40, 9f, new(100, 195), new(144, 194), new(158, 212)),
            Rd(41, 9f, new(158, 212), new(217, 229), new(234, 249), new(290, 249)),
            Rd(42, 7f, new(155, 110), new(166, 168), new(175, 206)),
            Rd(43, 6f, new(175, 206), new(230, 190), new(281, 167)),
            Rd(44, 6f, new(158, 212), new(175, 206)), // 18m micro-wedge stub (collapse)
            Rd(45, 7f, new(100, 195), new(100, 110), new(155, 110), new(281, 110), new(281, 167), new(290, 249))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 171f, Y = 45f, Z = 158f, Width = 8f, Depth = 6f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 198f, Y = 45f, Z = 187f, Width = 6f, Depth = 9f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 151f, Y = 45f, Z = 233f, Width = 12f, Depth = 12f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        var hasMicroStub = cond.Any(r => r.widthMeters < 7f && r.pointsXZ.Count >= 2
            && Vector2.Distance(r.pointsXZ[0], r.pointsXZ[^1]) < 24f
            && r.pointsXZ.Any(p => p.x >= 155f && p.x <= 180f && p.y >= 200f && p.y <= 216f));
        Assert.False(hasMicroStub, "Expected 18m micro-wedge stub collapsed");
        Assert.True(AnyPointInBox(cond, 205f, 226f, 202f, 232f), "Expected ENE branch relocated cleanly east along coastal road");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9690f, 9525f, 110f);
            var s2MicroStub = near.Any(r => r.widthMeters < 7f
                && r.pointsXZ.Any(p => p.x >= 9656f && p.x <= 9676f && p.y >= 9504f && p.y <= 9514f)
                && Vector2.Distance(r.pointsXZ[0], r.pointsXZ[^1]) < 25f);
            Assert.False(s2MicroStub, "Expected seed-2 #2 18m coastal micro-wedge stub rd#14380 collapsed");
            Assert.True(AnyPointInBox(near, 9705f, 9728f, 9500f, 9536f), "Expected seed-2 #2 ENE road relocated onto coastal boulevard at well-spaced T-junction");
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
