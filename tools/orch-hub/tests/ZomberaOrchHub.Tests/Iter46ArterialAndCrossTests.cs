using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter46ArterialAndCrossTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() => LoadCachedSeed(1));
    private static readonly Lazy<LoadedWorldSimScene?> Seed2Cache = new(() => LoadCachedSeed(2));

    [Fact]
    public void MixedWidthDeg2ReverseKink_SmoothsIntoContinuousSweepingArterialCurve()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #2: 9m eastbound road (id=10) meets 6m reverse-dip segment (id=11) at pointed deg-2 corner (230,170)
        var raw = new List<RoadPolyline>
        {
            Rd(10, 9f, new(120, 185), new(189, 185), new(210, 180), new(230, 170)),
            Rd(11, 6f, new(230, 170), new(243, 180), new(258, 173)), // pointed reverse dip
            Rd(12, 6f, new(258, 173), new(278, 142)),
            Rd(13, 6f, new(258, 173), new(292, 208), new(316, 242)),
            Rd(14, 6f, new(120, 185), new(120, 110), new(278, 110), new(278, 142)),
            Rd(15, 6f, new(120, 185), new(120, 242), new(316, 242))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 228f, Y = 45f, Z = 152f, Width = 22f, Depth = 12f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 282f, Y = 45f, Z = 165f, Width = 24f, Depth = 12f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 238f, 248f, 178f, 184f), "Expected sharp reverse dip at (243,180) smoothed out");
        Assert.True(cond.Any(r => r.widthMeters >= 8.5f && r.pointsXZ.Any(p => Vector2.Distance(p, new(258, 173)) < 3f)),
            "Expected continuous 9m arterial curve reaching junction (258,173)");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(2035f, 10175f, 65f);
            Assert.False(AnyPointInBox(near, 2039f, 2048f, 10178.5f, 10184f), "Expected seed-1 #2 pointed reverse dip smoothed out");
            Assert.True(near.Any(r => r.widthMeters >= 8.5f && r.pointsXZ.Any(p => Vector2.Distance(p, new(2058.4f, 10172.7f)) < 4f)),
                "Expected seed-1 #2 continuous 9m curve extending cleanly to (2058.4, 10172.7)");
        }
    }

    [Fact]
    public void CrowdedArterialFrontageLoop_PrunesWesternPeelOffAndSmoothsSingleFrontageApproach()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #5: short 27.5m western peel-off (id=23) 31m west of N-S junction + 79m frontage leg (id=24)
        var raw = new List<RoadPolyline>
        {
            Rd(20, 9f, new(80, 140), new(199, 179), new(230, 185), new(289, 185), new(360, 175)),
            Rd(21, 6f, new(172, 60), new(221, 165)),
            Rd(22, 6f, new(230, 185), new(234, 245)),
            Rd(23, 6f, new(199, 179), new(221, 165)), // redundant western peel-off (prune)
            Rd(24, 6f, new(221, 165), new(244, 155), new(289, 185)), // frontage serving houses
            Rd(25, 6f, new(80, 140), new(80, 60), new(172, 60), new(360, 60), new(360, 175), new(360, 245), new(234, 245), new(80, 245), new(80, 140))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 234f, Y = 45f, Z = 143f, Width = 24f, Depth = 12f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 264f, Y = 45f, Z = 145f, Width = 15f, Depth = 12f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 203f, 216f, 167f, 176f), "Expected redundant western arterial peel-off pruned");
        Assert.True(AnyPointInBox(cond, 248f, 275f, 156f, 178f), "Expected single local frontage street serving both houses preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1940f, 10175f, 80f);
            Assert.False(AnyPointInBox(near, 1903f, 1916f, 10167f, 10176f), "Expected seed-1 #5 western peel-off rd#1419 pruned");
            Assert.True(AnyPointInBox(near, 1945f, 1975f, 10158f, 10178f), "Expected seed-1 #5 smoothed single frontage street preserved");
        }
    }

    [Fact]
    public void DuplicateCloseCrossConnector_PrunesTransverseBarAndPreservesContinuousParentStreets()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-2 #8: 35.8m transverse cross-bar (id=35) 28m south of existing upper 9m junction (id=31)
        var raw = new List<RoadPolyline>
        {
            Rd(30, 9f, new(244, 60), new(226, 168), new(222, 176), new(210, 198), new(194, 221)),
            Rd(31, 9f, new(226, 168), new(249, 168)), // existing upper junction
            Rd(32, 9f, new(280, 60), new(249, 168)),
            Rd(33, 6f, new(249, 168), new(246, 201), new(253, 270), new(196, 285)),
            Rd(34, 6f, new(194, 221), new(196, 285)),
            Rd(35, 6f, new(210, 198), new(246, 201)), // redundant close cross-bar (prune)
            Rd(36, 6f, new(222, 176), new(158, 145), new(158, 285), new(196, 285)),
            Rd(37, 6f, new(158, 145), new(158, 60), new(244, 60), new(280, 60))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 217f, Y = 45f, Z = 222f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 236f, Y = 45f, Z = 216f, Width = 8f, Depth = 9f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 234f, Y = 45f, Z = 228f, Width = 10f, Depth = 12f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 218f, 238f, 194f, 205f), "Expected duplicate close cross-bar pruned");
        Assert.True(AnyPointInBox(cond, 243f, 252f, 180f, 192f), "Expected straight east parent street preserved");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(8730f, 9245f, 65f);
            Assert.False(AnyPointInBox(near, 8718f, 8738f, 9244f, 9255f), "Expected seed-2 #8 duplicate cross-bar rd#1205 pruned");
            Assert.True(AnyPointInBox(near, 8742f, 8752f, 9228f, 9242f), "Expected seed-2 #8 straight east N-S street preserved");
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
