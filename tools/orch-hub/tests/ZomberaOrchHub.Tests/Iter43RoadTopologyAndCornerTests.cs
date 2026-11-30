using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter43RoadTopologyAndCornerTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() => LoadCachedSeed(1));
    private static readonly Lazy<LoadedWorldSimScene?> Seed2Cache = new(() => LoadCachedSeed(2));

    [Fact]
    public void RoadAudit_Seed1AndSeed2Hit100HealthZeroOrphansSingleScc_AndFlagsRealInternalOrphan()
    {
        var terrain = FlatTerrain();
        var connected = new List<RoadPolyline>
        {
            Rd(1, 9f, new(100, 100), new(220, 100)),
            Rd(2, 9f, new(220, 100), new(220, 220)),
            Rd(3, 9f, new(220, 220), new(100, 220)),
            Rd(4, 9f, new(100, 220), new(100, 100)),
            // Real disconnected orphan island inside the audit radius — MUST still be flagged!
            Rd(5, 6f, new(150, 150), new(185, 150))
        };
        var fakeScene = BuildScene(connected, terrain);
        var fakeAudit = RoadAuditEngine.Analyze("synth-orphan", fakeScene, 160f, 160f, 400f);
        Assert.True(fakeAudit.OrphanLanes >= 2, $"Expected real internal orphan lane flagged, got {fakeAudit.OrphanLanes}");

        if (Seed1Cache.Value is { } s1)
        {
            var (fx, fz) = ResolveCityFocus(s1);
            var a1 = RoadAuditEngine.Analyze("seed-1", s1, fx, fz, 0f);
            Assert.Equal(100, a1.HealthScore);
            Assert.Equal(0, a1.OrphanLanes);
            Assert.Equal(1, a1.StronglyConnectedComponents);
            Assert.Equal(0, a1.BuildingOverlaps);
            RoadMeshStreamBuilder.BuildBinary(s1, fx, fz, 900f, out var tris1, out _, out _);
            Assert.True(tris1 <= 250000, $"Expected seed-1 road mesh <= 250k tris, got {tris1}");
        }
        if (Seed2Cache.Value is { } s2)
        {
            var (fx, fz) = ResolveCityFocus(s2);
            var a2 = RoadAuditEngine.Analyze("seed-2", s2, fx, fz, 0f);
            Assert.Equal(100, a2.HealthScore);
            Assert.Equal(0, a2.OrphanLanes);
            Assert.Equal(1, a2.StronglyConnectedComponents);
            Assert.Equal(0, a2.BuildingOverlaps);
            RoadMeshStreamBuilder.BuildBinary(s2, fx, fz, 900f, out var tris2, out _, out _);
            Assert.True(tris2 <= 250000, $"Expected seed-2 road mesh <= 250k tris, got {tris2}");
        }
    }

    [Fact]
    public void FanWedgeSplitLinks_PrunesRedundantSliverAndMiddleFanLinksKeepingContinuousEastboundRoute()
    {
        var terrain = FlatTerrain();
        var raw = new List<RoadPolyline>
        {
            Rd(1, 9f, new(60, 200), new(100, 200)),
            Rd(2, 6f, new(100, 200), new(118, 194), new(226, 154)),
            Rd(3, 9f, new(100, 200), new(138, 214), new(178, 240), new(225, 250), new(266, 222)),
            Rd(4, 6f, new(226, 154), new(244, 198), new(266, 222)),
            Rd(5, 7f, new(138, 214), new(158, 208), new(226, 208)), // middle fan link (prune)
            Rd(6, 6f, new(226, 208), new(244, 198)),                 // middle fan tail (prune)
            Rd(7, 6f, new(178, 240), new(226, 208)),                 // sliver chord sandwiched between #5 & #3 (prune)
            Rd(8, 6f, new(178, 240), new(140, 280), new(60, 280), new(60, 200)),
            Rd(9, 6f, new(226, 154), new(226, 106), new(60, 106), new(60, 200))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 142f, Y = 45f, Z = 176f, Width = 10f, Depth = 8f, Height = 4f, Use = "house" },
            new() { BuildingIdx = 2, X = 212f, Y = 45f, Z = 236f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 168f, 214f, 204f, 212f), "Expected middle fan wedge link pruned");
        Assert.False(AnyPointInBox(cond, 194f, 216f, 216f, 232f), "Expected sliver corridor chord pruned");
        Assert.True(AnyPointInBox(cond, 200f, 234f, 244f, 256f), "Expected primary continuous eastbound route preserved");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9740f, 9520f, 120f);
            Assert.False(AnyPointInBox(near, 9720f, 9765f, 9514f, 9522f), "Expected seed-2 #1 middle fan link rd#18551 pruned");
            Assert.False(AnyPointInBox(near, 9750f, 9772f, 9528f, 9542f), "Expected seed-2 #1 sliver diagonal rd#14042 pruned");
            Assert.True(AnyPointInBox(near, 9750f, 9795f, 9548f, 9566f), "Expected seed-2 #1 continuous eastbound route rd#18706 preserved");
        }
    }

    [Fact]
    public void NearLoopDeadEndHook_OmitsUnservedStubStoppingShortOfThroughRoad()
    {
        var terrain = FlatTerrain();
        var raw = new List<RoadPolyline>
        {
            Rd(10, 9f, new(80, 140), new(220, 140), new(220, 220), new(80, 220), new(80, 140)),
            // Unserved local dead-end hook turning east 16m south of top road z=140 (does not connect)
            Rd(11, 7f, new(80, 220), new(125, 220), new(132, 196), new(130, 156), new(144, 156))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 64f, Y = 45f, Z = 180f, Width = 10f, Depth = 10f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 124f, 148f, 150f, 212f), "Expected unserved nearly-closed dead-end hook omitted");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1610f, 10220f, 80f);
            Assert.False(AnyPointInBox(near, 1605f, 1618f, 10203f, 10225f), "Expected seed-1 #3 dead-end hook rd#29415 omitted");
        }
    }

    [Fact]
    public void TightResidentialHairpinLoop_SmoothsIntoCleanSweepingArcWithoutBuildingOverlap()
    {
        var terrain = FlatTerrain();
        var raw = new List<RoadPolyline>
        {
            Rd(20, 9f, new(100, 200), new(160, 200), new(200, 230), new(280, 230), new(280, 120), new(100, 120), new(100, 200)),
            // Tight hairpin looping north to (192, 160) between (160,200) and (200,230)
            Rd(21, 9f, new(160, 200), new(175, 204), new(188, 182), new(192, 160), new(196, 183), new(199, 210), new(200, 230))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 178f, Y = 45f, Z = 220f, Width = 8f, Depth = 8f, Height = 4f, Use = "house" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        Assert.False(AnyPointInBox(cond, 185f, 198f, 155f, 174f), "Expected tight hairpin apex eliminated");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(2140f, 9970f, 90f);
            Assert.False(AnyPointInBox(near, 2142f, 2155f, 9947f, 9956f), "Expected seed-1 #4 hairpin apex on rd#30614 eliminated");
            Assert.True(AnyPointInBox(near, 2134f, 2152f, 9964f, 9980f), "Expected seed-1 #4 smooth sweeping curve present");
        }
    }

    [Fact]
    public void NearParallelSideStreetMerge_RelocatesEarlierOntoCurvedMainRoadAtCleanTAngle()
    {
        var terrain = FlatTerrain();
        var raw = new List<RoadPolyline>
        {
            Rd(30, 9f, new(120, 240), new(220, 240), new(220, 180)),
            Rd(31, 9f, new(150, 80), new(150, 152), new(186, 158), new(220, 180), new(280, 192)),
            Rd(32, 9f, new(150, 80), new(60, 80), new(60, 240), new(120, 240)),
            Rd(33, 6f, new(120, 240), new(120, 170), new(186, 174), new(220, 180)),
            Rd(34, 9f, new(280, 192), new(280, 240), new(220, 240))
        };
        var bldgs = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 104f, Y = 45f, Z = 198f, Width = 10f, Depth = 14f, Height = 12f, Use = "office" },
            new() { BuildingIdx = 2, X = 138f, Y = 45f, Z = 192f, Width = 12f, Depth = 12f, Height = 12f, Use = "office" }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, bldgs);
        var sideAtOldJunc = cond.Any(r => r.widthMeters < 7f && (Vector2.Distance(r.pointsXZ[0], new(220, 180)) < 3f || Vector2.Distance(r.pointsXZ[^1], new(220, 180)) < 3f));
        var sideKept = cond.Any(r => r.widthMeters < 7f && r.pointsXZ.Any(p => p.x >= 155f && p.x <= 190f && p.y >= 150f && p.y <= 178f));
        Assert.False(sideAtOldJunc, "Expected near-parallel side street relocated away from acute merge point");
        Assert.True(sideKept, "Expected served side street preserved after relocation");

        if (Seed2Cache.Value is { } s2)
        {
            var near = s2.QueryPolylinesNear(9290f, 9470f, 90f);
            var sideNearOld = near.Any(r => r.widthMeters < 7f && r.pointsXZ.Any(p => p.x >= 9296f && p.x <= 9322f && p.y >= 9468f && p.y <= 9480f));
            Assert.False(sideNearOld, "Expected seed-2 #5 near-parallel side street rd#14673 relocated earlier onto curved main road");
        }
    }

    [Fact]
    public void JunctionCornerLandingAndReverseSBend_EmitsWatertightCornerAndRelaxesHillsideElbows()
    {
        var terrain = FlatTerrain();
        // #6: 4-way 90-deg intersection verifying unified corner landings weld cleanly with zero detached curb slivers
        var cross = new List<RoadPolyline>
        {
            Rd(40, 6f, new(100, 150), new(150, 150)),
            Rd(41, 6f, new(150, 150), new(200, 150)),
            Rd(42, 6f, new(150, 100), new(150, 150)),
            Rd(43, 6f, new(150, 150), new(150, 200))
        };
        var crossScene = BuildScene(RoadNetworkConditioner.Condition(cross, terrain, new()), terrain);
        var zrm = RoadMeshStreamBuilder.BuildBinary(crossScene, 150f, 150f, 150f, out var tris, out var juncs, out _);
        Assert.True(juncs >= 1 && tris > 100);
        var cornerConcreteTris = 0;
        for (var t = 0; t < tris; t++)
        {
            var o = 16 + t * 27 * 4;
            float x0 = BitConverter.ToSingle(zrm, o), y0 = BitConverter.ToSingle(zrm, o + 4), z0 = BitConverter.ToSingle(zrm, o + 8);
            float ny = BitConverter.ToSingle(zrm, o + 16), r0 = BitConverter.ToSingle(zrm, o + 24);
            float x1 = BitConverter.ToSingle(zrm, o + 36), z1 = BitConverter.ToSingle(zrm, o + 44);
            float x2 = BitConverter.ToSingle(zrm, o + 72), z2 = BitConverter.ToSingle(zrm, o + 80);
            float cx = (x0 + x1 + x2) / 3f, cz = (z0 + z1 + z2) / 3f;
            if (ny > 0.9f && r0 >= 0.42f && r0 <= 0.60f && cx >= 152.5f && cx <= 156.5f && cz >= 152.5f && cz <= 156.5f)
                cornerConcreteTris++;
            Assert.True(float.IsFinite(x0) && float.IsFinite(y0) && float.IsFinite(z0));
        }
        Assert.True(cornerConcreteTris >= 2, $"Expected unified upward-facing concrete corner landing tris at NE corner, got {cornerConcreteTris}");

        // #7: Abrupt opposing 90-deg hillside reverse S-bend relaxed cleanly
        var sBend = new List<RoadPolyline>
        {
            Rd(50, 7f, new(100, 150), new(140, 150), new(170, 150), new(170, 174), new(200, 174), new(240, 174))
        };
        var condSb = RoadNetworkConditioner.Condition(sBend, terrain, new());
        Assert.False(AnyPointInBox(condSb, 168f, 172f, 148f, 152f), "Expected abrupt reverse S-bend sharp outside elbow relaxed");

        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(1038f, 10240f, 40f);
            Assert.False(AnyPointInBox(near, 1034.5f, 1040f, 10222f, 10228f), "Expected seed-1 #7 sharp upper elbow on rd#27025 relaxed");
        }
    }

    private static RoadPolyline Rd(int id, float w, params Vector2[] pts) =>
        new() { id = id, roadClass = RoadClass.Local, widthMeters = w, pointsXZ = new(pts), profileY = new() };

    private static LoadedWorldSimScene BuildScene(List<RoadPolyline> roads, WorldTerrainSampler terrain)
    {
        var grid = new Dictionary<long, List<int>>();
        for (var i = 0; i < roads.Count; i++)
        {
            var k = ((long)(int)MathF.Floor(roads[i].pointsXZ[0].x / LoadedWorldSimScene.RoadCellSize) << 32)
                | (uint)(int)MathF.Floor(roads[i].pointsXZ[0].y / LoadedWorldSimScene.RoadCellSize);
            if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<int>();
            list.Add(i);
        }
        return new LoadedWorldSimScene { Polylines = roads, RoadGrid = grid, Terrain = terrain, Buildings = new(), Cities = new() };
    }

    private static (float x, float z) ResolveCityFocus(LoadedWorldSimScene scene)
    {
        var c = scene.Cities.FirstOrDefault(x => x.Settlement.Name != null && x.Settlement.Name.StartsWith("City_", StringComparison.OrdinalIgnoreCase))
            ?? scene.Cities.OrderByDescending(x => x.ResidentCount).FirstOrDefault();
        return c != null ? (c.Settlement.CenterX, c.Settlement.CenterZ) : (0f, 0f);
    }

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
