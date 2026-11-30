using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter48GrazingAndLoopsTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() => LoadCachedSeed(1));
    private static readonly Lazy<LoadedWorldSimScene?> Seed2Cache = new(() => LoadCachedSeed(2));

    [Fact]
    public void GrazingDiagonalMerge_RelocatesUpstreamIntoSteepPerpendicularTJunctionAndMergesThroughBoulevard()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-2 #2: 6m diagonal (id=12) merges into 9m N-S boulevard (id=10,11) at ~37 deg grazing angle
        var raw = new List<RoadPolyline>
        {
            Rd(10, 9f, new(260, 80), new(260, 140), new(261, 196)),
            Rd(11, 9f, new(261, 196), new(261, 276)),
            Rd(12, 6f, new(212, 155), new(242, 172), new(261, 196)), // grazing diagonal (relocate upstream)
            Rd(13, 6f, new(150, 118), new(212, 155)),
            Rd(14, 6f, new(212, 155), new(177, 202)),
            Rd(15, 6f, new(150, 118), new(150, 276), new(261, 276)),
            Rd(16, 6f, new(150, 118), new(260, 80))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 278f, Y = 45f, Z = 170f, Width = 30f, Depth = 12f, Height = 8f, Use = "commercial" },
            new() { BuildingIdx = 2, X = 228f, Y = 45f, Z = 187f, Width = 14f, Depth = 12f, Height = 6f, Use = "office" },
            new() { BuildingIdx = 3, X = 245f, Y = 45f, Z = 198f, Width = 14f, Depth = 12f, Height = 6f, Use = "office" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        var side = cond.FirstOrDefault(r => r.widthMeters < 7f && r.pointsXZ.Any(p => Vector2.Distance(p, new(212, 155)) < 3f)
            && r.pointsXZ.Any(p => p.x >= 256f));
        Assert.NotNull(side);
        var endPt = Vector2.Distance(side!.pointsXZ[^1], new(260, 170)) < Vector2.Distance(side.pointsXZ[0], new(260, 170))
            ? side.pointsXZ[^1] : side.pointsXZ[0];
        Assert.True(endPt.y <= 178f, $"Expected grazing merge relocated >= 18m north of (261,196), ended at ({endPt.x:F1},{endPt.y:F1})");
        Assert.False(AnyPointInBox(cond, 245f, 256f, 184f, 195f), "Expected pinched grazing wedge approach removed");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9350f, 9585f, 55f);
            Assert.False(AnyPointInBox(near, 9348f, 9356f, 9584f, 9594f), "Expected seed-2 #2 grazing wedge tail on rd#1345 relocated upstream");
            var relocated = near.FirstOrDefault(r => r.widthMeters < 7f && r.pointsXZ.Any(p => p.x >= 9354f && p.y >= 9560f && p.y <= 9578f));
            Assert.NotNull(relocated);
        }
    }

    [Fact]
    public void ConvergingParcelSqueezingDiagonal_RelocatesBackToPerpendicularTJunctionPreservingCornerBuilding()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #4: 6m diagonal (id=23) runs nearly parallel to 9m corridor (id=20) before dog-legging at (241,161)
        var raw = new List<RoadPolyline>
        {
            Rd(20, 9f, new(173, 134), new(205, 148), new(241, 161)),
            Rd(21, 9f, new(241, 161), new(290, 168)),
            Rd(22, 9f, new(121, 91), new(173, 134)),
            Rd(23, 6f, new(152, 42), new(185, 99), new(205, 118), new(227, 136), new(241, 161)),
            Rd(24, 6f, new(152, 42), new(290, 60), new(290, 168)),
            Rd(25, 6f, new(121, 91), new(152, 42))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 183f, Y = 45f, Z = 110f, Width = 8f, Depth = 7f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 191f, Y = 45f, Z = 119f, Width = 8f, Depth = 7f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 235f, Y = 45f, Z = 123f, Width = 18f, Depth = 12f, Height = 5f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 232f, 240f, 141f, 157f), "Expected converging diagonal tip relocated back from (241,161)");
        Assert.True(cond.Any(r => r.widthMeters < 7f && r.pointsXZ.Any(p => p.x >= 208f && p.x <= 228f && p.y >= 148f && p.y <= 159f)),
            "Expected diagonal reconnected cleanly onto 9m corridor upstream");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1825f, 9945f, 55f);
            Assert.False(AnyPointInBox(near, 1831f, 1839f, 9941f, 9956f), "Expected seed-1 #4 pointed sliver tip on rd#1293 removed");
            Assert.True(near.Any(r => r.widthMeters < 7f && r.pointsXZ.Any(p => p.x >= 1808f && p.x <= 1826f && p.y >= 9948f && p.y <= 9958f)),
                "Expected seed-1 #4 rd#1293 relocated to perpendicular T-junction on 9m corridor");
        }
    }

    [Fact]
    public void VacantCorridorBypassLoop_PrunesEmptyBowedBranchWhilePreservingCorridorAndServedCrossStreet()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #7: bowed 144m empty bypass loop (id=32) off 9m corridor (id=30,31)
        var raw = new List<RoadPolyline>
        {
            Rd(30, 9f, new(62, 180), new(119, 136)),
            Rd(31, 9f, new(119, 136), new(209, 89)),
            Rd(32, 7f, new(119, 136), new(155, 168), new(185, 178), new(215, 158), new(241, 134)), // vacant loop (prune)
            Rd(33, 6f, new(209, 89), new(241, 134)),
            Rd(34, 6f, new(241, 134), new(275, 210)),
            Rd(35, 6f, new(62, 180), new(183, 281), new(275, 210))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 256f, Y = 45f, Z = 118f, Width = 12f, Depth = 14f, Height = 5f, Use = "house" },
            new() { BuildingIdx = 2, X = 285f, Y = 45f, Z = 180f, Width = 14f, Depth = 24f, Height = 6f, Use = "commercial" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 165f, 200f, 165f, 185f), "Expected vacant bowed corridor bypass loop pruned");
        Assert.True(AnyPointInBox(cond, 155f, 175f, 108f, 122f), "Expected continuous 9m corridor preserved");
        Assert.True(AnyPointInBox(cond, 236f, 246f, 128f, 140f), "Expected served N-S local street preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1580f, 10055f, 80f);
            Assert.False(AnyPointInBox(near, 1555f, 1605f, 10055f, 10085f), "Expected seed-1 #7 vacant loop rd#1383 pruned");
            Assert.True(AnyPointInBox(near, 1550f, 1580f, 10005f, 10025f), "Expected seed-1 #7 diagonal 9m corridor preserved");
        }
    }

    [Fact]
    public void ShortCornerProjectionStub_TrimsRedundantBlisterPastJunctionWhilePreservingUniquelyServedCulDeSac()
    {
        var terrain = FlatTerrain();
        // Mirrors seed-1 #8: 22m blister stub (id=40) next to served corner vs 36m uniquely served spur (id=45)
        var raw = new List<RoadPolyline>
        {
            Rd(40, 7f, new(189, 164), new(209, 154)), // 22m corner blister (prune)
            Rd(41, 7f, new(209, 154), new(213, 122)),
            Rd(42, 7f, new(209, 154), new(320, 153)),
            Rd(47, 7f, new(320, 153), new(320, 95)),
            Rd(43, 9f, new(111, 100), new(213, 122)),
            Rd(46, 9f, new(213, 122), new(320, 95)),
            Rd(44, 7f, new(111, 100), new(111, 240), new(320, 240), new(320, 153)),
            Rd(45, 7f, new(320, 153), new(356, 153)) // 36m spur uniquely serving far house (preserve!)
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 191f, Y = 45f, Z = 150f, Width = 8f, Depth = 7f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 199f, Y = 45f, Z = 150f, Width = 5f, Depth = 5f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 3, X = 358f, Y = 45f, Z = 144f, Width = 8f, Depth = 7f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 187f, 200f, 156f, 166f), "Expected <= 26m redundant corner blister stub trimmed");
        Assert.True(AnyPointInBox(cond, 344f, 358f, 150f, 156f), "Expected uniquely served 36m residential cul-de-sac preserved");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1400f, 9958f, 45f);
            Assert.False(AnyPointInBox(near, 1387f, 1401f, 9956f, 9966f), "Expected seed-1 #8 short asphalt stub rd#1355 trimmed cleanly");
            Assert.True(AnyPointInBox(near, 1406f, 1416f, 9924f, 9956f), "Expected seed-1 #8 surviving corner street preserved");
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
