using System.Buffers.Binary;
using System.Reflection;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class SwitchbackAndForkGeometryTests
{
    private static readonly Lazy<LoadedWorldSimScene?> Seed1Cache = new(() =>
    {
        const string sceneDir = @"A:\ZomberaTemp\wb-par\viewer-current\seed-1\scene";
        var jsonPath = Path.Combine(sceneDir, "scene.json");
        var binPath = Path.Combine(sceneDir, "terrain.bin");
        return File.Exists(jsonPath) && File.Exists(binPath) ? WorldSimSceneLoader.Load(jsonPath, binPath) : null;
    });

    [Fact]
    public void SwitchbackSharpBend_FitsConstantCircularRadiusAndEliminatesInsideSidewalkFold()
    {
        const int w = 40, h = 40;
        const float cell = 15f;
        var heights = new float[w * h];
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
            heights[z * w + x] = 50f + x * 0.65f;
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // Mirrors seed-1 Shot 06 rd#30309: a 90-deg corner 12.1m from a 3-way junction immediately followed
        // by a 71.5-deg counter-turn 14.2m later (previously folded SideL backwards at R=2.74m < 5.80m).
        var raw = new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(326.1f, 212.5f), new(318.6f, 209.9f), new(314.6f, 208.6f), new(312.3f, 215.3f), new(310.0f, 222.0f), new(235.0f, 222.0f) }, profileY = new() },
            new() { id = 2, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(326.1f, 212.5f), new(395.0f, 180.0f) }, profileY = new() },
            new() { id = 3, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(326.1f, 212.5f), new(395.0f, 236.0f) }, profileY = new() }
        };
        var conditioned = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 351, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 300f, 215f, 220f, out var triCount, out var juncCount, out _);
        Assert.True(triCount > 250 && juncCount >= 1, $"Expected valid switchback mesh & junction, got tris={triCount}, junc={juncCount}");
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        MeasureRoadTurnAndSidewalkDots(conditioned, terrain, targetRoadId: -1, nearPos: new Vector2(314f, 212f),
            out var maxTurnDeg, out var minSideDotL, out var minSideDotR);
        Assert.True(maxTurnDeg <= 19.5f, $"Expected smooth constant-radius switchback bend (<= 19.5 deg/step), got {maxTurnDeg:F1} deg");
        Assert.True(minSideDotL >= 0.70f, $"Expected zero backward-folding inside SideL (minDot={minSideDotL:F2})");
        Assert.True(minSideDotR >= 0.70f, $"Expected zero backward-folding SideR (minDot={minSideDotR:F2})");

        VerifyRealSeed1Switchback();
    }

    [Fact]
    public void AcuteForkSplitterIsland_BuildsUnifiedTangentRoundedNoseWithZeroSidewaysOverhang()
    {
        const int w = 44, h = 44;
        const float cell = 10f;
        var heights = new float[w * h];
        for (var i = 0; i < heights.Length; i++) heights[i] = 48f;
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // 40-deg acute fork mimicking seed-1 car-park fork (Arterial + Local branch)
        var raw = new List<RoadPolyline>
        {
            new() { id = 10, roadClass = RoadClass.Arterial, widthMeters = 10.0f, pointsXZ = new() { new(140, 200), new(240, 200), new(320, 200) }, profileY = new() },
            new() { id = 11, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(175, 254), new(208, 227), new(240, 200) }, profileY = new() }
        };
        var conditioned = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 352, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 220f, 215f, 250f, out var triCount, out var juncCount, out _);
        Assert.True(triCount > 300 && juncCount >= 1);

        // Verify zero island concrete triangles jut into the main arterial carriageway (z < 204.85m for x in [210..235])
        // and confirm both rounded concrete bullnose (0.53, 0.52, 0.49) and painted V-gore (0.89, 0.90, 0.91) exist.
        int islandDeckTris = 0, gorePaintTris = 0, juttingIntoArterialTris = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            for (var k = 0; k < 27; k++)
                Assert.True(float.IsFinite(ReadF(zrm, off, k)));

            float ax = ReadF(zrm, off, 0), az = ReadF(zrm, off, 2);
            float bx = ReadF(zrm, off, 9), bz = ReadF(zrm, off, 11);
            float cx = ReadF(zrm, off, 18), cz = ReadF(zrm, off, 20);
            float r = ReadF(zrm, off, 6), g = ReadF(zrm, off, 7), b = ReadF(zrm, off, 8);
            var mx = (ax + bx + cx) / 3f; var mz = (az + bz + cz) / 3f;
            if (mx < 205f || mx > 240f || mz < 200f || mz > 235f) continue;

            if (MathF.Abs(r - 0.53f) < 0.005f && MathF.Abs(g - 0.52f) < 0.005f && MathF.Abs(b - 0.49f) < 0.005f)
            {
                islandDeckTris++;
                if (MathF.Min(az, MathF.Min(bz, cz)) < 204.85f) juttingIntoArterialTris++;
            }
            if (MathF.Abs(r - 0.89f) < 0.005f && MathF.Abs(g - 0.90f) < 0.005f && MathF.Abs(b - 0.91f) < 0.005f)
                gorePaintTris++;
        }

        Assert.True(islandDeckTris >= 8, $"Expected unified rounded splitter-island concrete nose, got {islandDeckTris} tris");
        Assert.Equal(0, juttingIntoArterialTris);
        Assert.True(gorePaintTris >= 8 && gorePaintTris <= 44, $"Expected crisp painted V-gore ending at rounded nose, got {gorePaintTris} tris");
    }

    [Fact]
    public void HillsideTJunction_SuppressesUphillVergeCrosswalksAndPreservesDownhillStemCrossing()
    {
        const int w = 44, h = 44;
        const float cell = 15f;
        var heights = new float[w * h];
        // Mountain slope rising steeply toward +Z (uphill back-side of T-junction) and descending toward -Z (downhill)
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
            heights[z * w + x] = 30f + z * 3.1f;
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // Mountain T-junction at (300, 300): east-west through-arms (rd#10, rd#11) + downhill T-stem going -Z (rd#12),
        // with zero buildings on the uphill +Z hillside (mirrors seed-1 Shot 06 JUNC#5).
        var raw = new List<RoadPolyline>
        {
            new() { id = 10, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(180, 300), new(300, 300) }, profileY = new() },
            new() { id = 11, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(300, 300), new(420, 300) }, profileY = new() },
            new() { id = 12, roadClass = RoadClass.Local, widthMeters = 6.0f, pointsXZ = new() { new(300, 300), new(300, 220) }, profileY = new() }
        };
        var conditioned = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 361, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 300f, 300f, 240f, out var triCount, out var juncCount, out _);
        Assert.True(triCount > 250 && juncCount >= 1);
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        InspectTJunctionCrosswalks(conditioned, terrain, scene.Buildings, new Vector2(300, 300), out var thruCw, out var stemCw);
        Assert.Equal(0, thruCw);
        Assert.Equal(1, stemCw);

        // Verify real seed-1 Shot 06 mountain T-junction at (959.2, 10172.5) if scene cache is present
        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(959.2f, 10172.5f, 180f);
            InspectTJunctionCrosswalks(near, s1.Terrain, s1.Buildings, new Vector2(959.2f, 10172.5f), out var s1Thru, out var s1Stem);
            Assert.Equal(0, s1Thru);
            Assert.Equal(1, s1Stem);
        }
    }

    [Fact]
    public void CrowdedDiagonalJunctionPair_PrunesSplinterBypassAndSeparatesApproachMouths()
    {
        const int w = 44, h = 44;
        const float cell = 15f;
        var heights = new float[w * h];
        for (var i = 0; i < heights.Length; i++) heights[i] = 55f;
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // Mirrors seed-1 Shot 05 J34/J35/J36: continuous N-S collector met 12.2m apart by two same-side
        // east approaches (perpendicular + curved diagonal) and a redundant 6m splinter bypass triangle on the west.
        var raw = new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(300, 220f), new(300, 300f), new(300, 312.2f), new(300, 405f) }, profileY = new() },
            new() { id = 4, roadClass = RoadClass.Local, widthMeters = 6.0f, pointsXZ = new() { new(300, 312.2f), new(375, 308f) }, profileY = new() },
            new() { id = 5, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(300, 300f), new(316, 288f), new(332, 272f), new(360, 265f) }, profileY = new() },
            new() { id = 6, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(275, 305f), new(300, 300f) }, profileY = new() },
            new() { id = 7, roadClass = RoadClass.Local, widthMeters = 6.0f, pointsXZ = new() { new(275, 305f), new(288, 312f), new(300, 312.2f) }, profileY = new() },
            new() { id = 8, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(220, 305f), new(275, 305f) }, profileY = new() }
        };
        var conditioned = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 362, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 300f, 300f, 220f, out var triCount, out var juncCount, out _);
        Assert.True(triCount > 300 && juncCount >= 2);
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        typeof(RoadMeshStreamBuilder).GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var juncs = (System.Collections.IList)planArgs[2]!;
        var hubs = new List<Vector2>();
        for (var i = 0; i < juncs.Count; i++)
        {
            var c = (Vector2)juncs[i]!.GetType().GetField("Centre")!.GetValue(juncs[i])!;
            if (Vector2.Distance(c, new Vector2(300f, 300f)) < 45f) hubs.Add(c);
        }
        // Splinter triangle node at (275, 305) is simplified away and the two main hubs are separated >= 19m apart
        Assert.Equal(2, hubs.Count);
        Assert.True(Vector2.Distance(hubs[0], hubs[1]) >= 19.0f, $"Expected crowded mouths separated >= 19m, got {Vector2.Distance(hubs[0], hubs[1]):F1}m");
    }

    [Fact]
    public void MountainBendGuardrail_CoversFullExposedRetainingWallDropAroundSeed1RightBend()
    {
        // 1) Synthetic steep retaining-wall road next to a downhill house: exposed wall stays guarded up to house edge
        const int w = 40, h = 40;
        const float cell = 15f;
        var heights = new float[w * h];
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wx = (x + 0.5f) * cell;
            heights[z * w + x] = wx >= 294f ? 60f : 60f - (294f - wx) * 0.28f;
        }
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 285.5f, Y = 58f, Z = 266f, Width = 11.4f, Depth = 12.0f, Height = 4f, YawRad = 0f, Use = "house" }
        };
        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 71, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(300, 150), new(300, 340) }, profileY = new() }
        }, terrain, buildings);
        InspectGuardrailCoverage(conditioned, terrain, buildings, 71, isLeft: false, out var synRail, out var synSide);
        var nearSouthGuarded = 0;
        var frontageGuarded = 0;
        for (var i = 1; i < synRail.Length; i++)
        {
            var midZ = 0.5f * (synSide[i - 1].y + synSide[i].y);
            if (midZ >= 245f && midZ <= 258f && synRail[i]) nearSouthGuarded++;
            if (midZ >= 261f && midZ <= 271f && synRail[i]) frontageGuarded++;
        }
        Assert.True(nearSouthGuarded >= 2, $"Expected exposed retaining wall guarded up to house corner, got {nearSouthGuarded}");
        Assert.Equal(0, frontageGuarded);

        // 2) Real seed-1 Shot 06 mountain right-hand bend rd#16635 next to bldg#3578
        if (Seed1Cache.Value is { } s1)
        {
            var near = s1.QueryPolylinesNear(967f, 10205f, 180f);
            // Conditioning renumbers polylines across exports. Find the same surveyed stretch beside the house.
            var north = new Vector2(978.81f, 10246.73f);
            var south = new Vector2(959.22f, 10172.49f);
            var bend = Assert.Single(near, road => Vector2.Distance(road.pointsXZ[0], north) < 2f
                && Vector2.Distance(road.pointsXZ[^1], south) < 2f);
            InspectGuardrailCoverage(near, s1.Terrain, s1.Buildings, bend.id, isLeft: true, out var s1Rail, out _);
            var covered = 0;
            for (var i = 9; i <= 21 && i < s1Rail.Length; i++)
                if (s1Rail[i]) covered++;
            Assert.Equal(13, covered);
            for (var i = 5; i <= 8 && i < s1Rail.Length; i++)
                Assert.False(s1Rail[i], $"Expected building frontage seg[{i}] cleared on the seed-1 mountain bend");
        }
    }

    [Fact]
    public void ShallowForkSplitterIsland_MergesNarrowMedianIntoSolidTaperedIslandWithRoundedNoseAndGore()
    {
        // 1) Synthetic 32-deg shallow fork (local primary + local branch)
        var heights = new float[44 * 44];
        for (var i = 0; i < heights.Length; i++) heights[i] = 45f;
        var terrain = new WorldTerrainSampler(heights, 44, 44, 10f, 0f, 0f);
        var raw = new List<RoadPolyline>
        {
            new() { id = 701, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(140, 200), new(240, 200), new(320, 200) }, profileY = new() },
            new() { id = 702, roadClass = RoadClass.Local, widthMeters = 6.0f, pointsXZ = new() { new(165, 247), new(202, 224), new(240, 200) }, profileY = new() }
        };
        var cond = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var synScene = new LoadedWorldSimScene { Seed = 372, Terrain = terrain, Polylines = cond, RoadGrid = BuildGrid(cond), Buildings = new() };
        var synZrm = RoadMeshStreamBuilder.BuildBinary(synScene, 220f, 208f, 140f, out var synTris, out _, out _);
        CountIslandAndGoreTris(synZrm, synTris, 204f, 236f, 200f, 224f, out var synUpIsl, out var synDnIsl, out var synCurb, out var synUpGore, out var synDnGore);
        Assert.True(synUpIsl >= 14 && synDnIsl == 0, $"Expected upward solid splitter island deck, got up={synUpIsl} down={synDnIsl}");
        Assert.True(synCurb >= 16, $"Expected rounded curb border around splitter island, got {synCurb}");
        Assert.True(synUpGore >= 6 && synDnGore == 0, $"Expected upward painted V-gore ahead of nose, got up={synUpGore} down={synDnGore}");

        // 2) Real seed-1 Shot 05 car-park site: iter41 #3 intentionally pruned acute grazing twin diagonal rd#25823
        //    leaving clean through-arterial rd#30282 (zero pinched splitter island or inverted tris at (1662..1682, 9970..9986))
        if (Seed1Cache.Value is { } s1)
        {
            var s1Zrm = RoadMeshStreamBuilder.BuildBinary(s1, 1673f, 9975f, 100f, out var s1Tris, out _, out _);
            CountIslandAndGoreTris(s1Zrm, s1Tris, 1662f, 1682f, 9970f, 9986f, out _, out var dnIsl, out _, out _, out var dnGore);
            Assert.True(s1Tris > 0 && dnIsl == 0 && dnGore == 0, $"Expected clean arterial mesh without inverted fork tris, got tris={s1Tris} dnIsl={dnIsl} dnGore={dnGore}");
        }
    }

    private static void InspectGuardrailCoverage(
        List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings,
        int targetRoadId, bool isLeft, out bool[] rail, out List<Vector2> side)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { roads, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var geoms = (Array)planArgs[3]!;
        var bldgGrid = tb.GetMethod("BuildBuildingGuardGrid", flags)!.Invoke(null, new object?[] { buildings });
        var bfArgs = new object?[] { geoms, planArgs[2]!, planArgs[4]!, bldgGrid, terrain, null, null };
        tb.GetMethod("BuildAndFilterRoadPlans", flags)!.Invoke(null, bfArgs);
        var plans = (Array)bfArgs[6]!;
        rail = Array.Empty<bool>(); side = new List<Vector2>();
        for (var gi = 0; gi < geoms.Length; gi++)
        {
            var g = geoms.GetValue(gi)!;
            if (((RoadPolyline)g.GetType().GetField("Road")!.GetValue(g)!).id != targetRoadId) continue;
            side = (List<Vector2>)g.GetType().GetField(isLeft ? "SideL" : "SideR")!.GetValue(g)!;
            var sp = plans.GetValue(gi)!;
            rail = (bool[])sp.GetType().GetField(isLeft ? "RailL" : "RailR")!.GetValue(sp)!;
            return;
        }
        Assert.Fail($"Target road #{targetRoadId} not found in planned road network");
    }

    private static void CountIslandAndGoreTris(
        byte[] zrm, int triCount, float minX, float maxX, float minZ, float maxZ,
        out int upIsland, out int downIsland, out int curbTop, out int upGore, out int downGore)
    {
        upIsland = 0; downIsland = 0; curbTop = 0; upGore = 0; downGore = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            float ax = ReadF(zrm, off, 0), az = ReadF(zrm, off, 2);
            float bx = ReadF(zrm, off, 9), bz = ReadF(zrm, off, 11);
            float cx = ReadF(zrm, off, 18), cz = ReadF(zrm, off, 20);
            float mx = (ax + bx + cx) / 3f, mz = (az + bz + cz) / 3f;
            if (mx < minX || mx > maxX || mz < minZ || mz > maxZ) continue;
            float r = ReadF(zrm, off, 6), g = ReadF(zrm, off, 7), bl = ReadF(zrm, off, 8);
            var geomNy = (bz - az) * (cx - ax) - (bx - ax) * (cz - az);
            if (MathF.Abs(r - 0.53f) < 0.02f && MathF.Abs(g - 0.52f) < 0.02f && MathF.Abs(bl - 0.49f) < 0.02f)
            { if (geomNy > 0f) upIsland++; else downIsland++; }
            else if (MathF.Abs(r - 0.89f) < 0.02f && MathF.Abs(g - 0.90f) < 0.02f && MathF.Abs(bl - 0.91f) < 0.02f)
            { if (geomNy > 0f) upGore++; else downGore++; }
            else if (MathF.Abs(r - 0.45f) < 0.02f && MathF.Abs(g - 0.44f) < 0.02f) curbTop++;
        }
    }

    private static void InspectTJunctionCrosswalks(
        List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings,
        Vector2 targetCentre, out int thruArmCrosswalks, out int stemCrosswalks)
    {
        thruArmCrosswalks = 0; stemCrosswalks = 0;
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { roads, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var juncs = (System.Collections.IList)planArgs[2]!;
        var geoms = (Array)planArgs[3]!;
        var bldgGrid = tb.GetMethod("BuildBuildingGuardGrid", flags)!.Invoke(null, new object?[] { buildings });
        var bfArgs = new object?[] { geoms, juncs, planArgs[4]!, bldgGrid, terrain, null, null };
        tb.GetMethod("BuildAndFilterRoadPlans", flags)!.Invoke(null, bfArgs);
        var cwPlans = (Array)bfArgs[5]!;

        for (var ji = 0; ji < juncs.Count; ji++)
        {
            var jp = juncs[ji]!; var jt = jp.GetType();
            var ctr = (Vector2)jt.GetField("Centre")!.GetValue(jp)!;
            var arms = (System.Collections.IList)jt.GetField("Arms")!.GetValue(jp)!;
            if (Vector2.Distance(ctr, targetCentre) > 10f || arms.Count != 3) continue;
            CountTJunctionCrosswalks(arms, cwPlans, out thruArmCrosswalks, out stemCrosswalks);
            return;
        }
    }

    private static void CountTJunctionCrosswalks(
        System.Collections.IList arms, Array cwPlans, out int thruArmCrosswalks, out int stemCrosswalks)
    {
        thruArmCrosswalks = 0; stemCrosswalks = 0;
        int tA = -1, tB = -1;
        var minDot = -0.72f;
        for (var a = 0; a < 3; a++)
        for (var b = a + 1; b < 3; b++)
        {
            var d = Vector2.Dot((Vector2)arms[a]!.GetType().GetProperty("OutDir")!.GetValue(arms[a])!,
                (Vector2)arms[b]!.GetType().GetProperty("OutDir")!.GetValue(arms[b])!);
            if (d < minDot) { minDot = d; tA = a; tB = b; }
        }
        for (var a = 0; a < 3; a++)
        {
            var rIdx = (int)arms[a]!.GetType().GetProperty("RoadIdx")!.GetValue(arms[a])!;
            var atEnd = (bool)arms[a]!.GetType().GetProperty("AtEnd")!.GetValue(arms[a])!;
            var cw = cwPlans.GetValue(rIdx)!;
            var hasCw = atEnd ? (bool)cw.GetType().GetProperty("HasEnd")!.GetValue(cw)! : (bool)cw.GetType().GetProperty("HasStart")!.GetValue(cw)!;
            if (!hasCw) continue;
            if (a == tA || a == tB) thruArmCrosswalks++; else stemCrosswalks++;
        }
    }

    private static void VerifyRealSeed1Switchback()
    {
        if (Seed1Cache.Value is not { } scene) return;
        var near = scene.QueryPolylinesNear(1115f, 10214f, 180f);
        MeasureRoadTurnAndSidewalkDots(near, scene.Terrain, targetRoadId: -1, nearPos: new Vector2(1115f, 10214f),
            out var maxTurnDeg, out var minSideDotL, out var minSideDotR);
        Assert.True(maxTurnDeg <= 19.5f, $"Expected seed-1 rd#30309 switchback smooth (<= 19.5 deg/step), got {maxTurnDeg:F1} deg");
        Assert.True(minSideDotL >= 0.85f, $"Expected seed-1 rd#30309 zero inside sidewalk fold (minDotL={minSideDotL:F2})");
        Assert.True(minSideDotR >= 0.85f, $"Expected seed-1 rd#30309 clean outside sidewalk (minDotR={minSideDotR:F2})");
    }

    private static void MeasureRoadTurnAndSidewalkDots(
        List<RoadPolyline> roads, WorldTerrainSampler terrain, int targetRoadId, Vector2 nearPos,
        out float maxTurnDeg, out float minSideDotL, out float minSideDotR)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var planArgs = new object?[] { roads, terrain, null, null, null };
        typeof(RoadMeshStreamBuilder).GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var geoms = (Array)planArgs[3]!;
        maxTurnDeg = 0f; minSideDotL = 1f; minSideDotR = 1f;
        var matched = false;
        for (var gi = 0; gi < geoms.Length; gi++)
        {
            var g = geoms.GetValue(gi)!; var gt = g.GetType();
            if ((bool)gt.GetField("Suppressed")!.GetValue(g)!) continue;
            var rd = (RoadPolyline)gt.GetField("Road")!.GetValue(g)!;
            var pts = (List<Vector2>)gt.GetField("Pts")!.GetValue(g)!;
            if (targetRoadId >= 0 ? rd.id != targetRoadId : !pts.Any(p => Vector2.Distance(p, nearPos) < 12f)) continue;
            matched = true;
            var sideL = (List<Vector2>)gt.GetField("SideL")!.GetValue(g)!;
            var sideR = (List<Vector2>)gt.GetField("SideR")!.GetValue(g)!;
            for (var k = 1; k < pts.Count; k++)
            {
                if (targetRoadId < 0 && Vector2.Distance(pts[k], nearPos) > 35f) continue;
                var seg = pts[k] - pts[k - 1];
                if (seg.sqrMagnitude < 0.04f) continue;
                var dir = seg.normalized;
                if (k < pts.Count - 1)
                {
                    var nextSeg = pts[k + 1] - pts[k];
                    if (nextSeg.sqrMagnitude >= 0.04f)
                        maxTurnDeg = MathF.Max(maxTurnDeg, MathF.Acos(Math.Clamp(Vector2.Dot(dir, nextSeg.normalized), -1f, 1f)) * 180f / MathF.PI);
                }
                if ((sideL[k] - sideL[k - 1]).sqrMagnitude >= 1e-4f)
                    minSideDotL = MathF.Min(minSideDotL, Vector2.Dot((sideL[k] - sideL[k - 1]).normalized, dir));
                if ((sideR[k] - sideR[k - 1]).sqrMagnitude >= 1e-4f)
                    minSideDotR = MathF.Min(minSideDotR, Vector2.Dot((sideR[k] - sideR[k - 1]).normalized, dir));
            }
        }
        Assert.True(matched, "Expected target switchback road geometry to be found");
    }

    private static float ReadF(byte[] zrm, int off, int k) =>
        BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + k * 4, 4));

    private static Dictionary<long, List<int>> BuildGrid(List<RoadPolyline> roads)
    {
        var grid = new Dictionary<long, List<int>>();
        for (var i = 0; i < roads.Count; i++)
            foreach (var pt in roads[i].pointsXZ)
            {
                var k = ((long)(int)MathF.Floor(pt.x / 256f) << 32) | (uint)(int)MathF.Floor(pt.y / 256f);
                if (!grid.TryGetValue(k, out var b)) { b = new List<int>(); grid[k] = b; }
                if (!b.Contains(i)) b.Add(i);
            }
        return grid;
    }
}
