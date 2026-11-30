using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class MountainGuardrailAndShoulderTests
{
    [Fact]
    public void GuardrailClearance_ClearsRoadsideBuildingFrontageAndKeepsAlignedTerminalWithZeroSpikes()
    {
        const int w = 40, h = 40;
        const float cell = 15f;
        var heights = new float[w * h];
        // Mountain slope descending toward -X so the left side of a +Z road drops steadily downhill
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
            heights[z * w + x] = 20f + x * 2.4f;

        var json = """
        {
          "roads": [
            { "roadClass": "Local", "widthMeters": 9.0, "points": [[300,68,120],[300,68,360]] }
          ],
          "buildings": [
            { "rect": [280.0, 260.0, 11.4, 12.0], "yaw": 0 }
          ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f));

        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        var buildings = new List<WorldSimBuildingMeta>
        {
            new() { BuildingIdx = 1, X = 285.7f, Y = terrain.Sample(285.7f, 266f), Z = 266.0f, Width = 11.4f, Depth = 12.0f, Height = 4f, YawRad = 0f, Use = "house" }
        };
        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(300, 140), new(300, 340) }, profileY = new() }
        }, terrain, buildings);

        var grid = BuildGrid(conditioned);
        var scene = new LoadedWorldSimScene { Seed = 201, Terrain = terrain, Polylines = conditioned, RoadGrid = grid, Buildings = buildings };
        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 300f, 240f, 300f, out var triCount, out _, out _);
        Assert.True(triCount > 200);

        int openHillRailTris = 0, bldgZoneRailTris = 0, protrudingSpikeTris = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            for (var k = 0; k < 27; k++)
                Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + k * 4, 4))));

            var ax = ReadF(zrm, off, 0); var ay = ReadF(zrm, off, 1); var az = ReadF(zrm, off, 2);
            var bx = ReadF(zrm, off, 9); var by = ReadF(zrm, off, 10); var bz = ReadF(zrm, off, 11);
            var cx = ReadF(zrm, off, 18); var cy = ReadF(zrm, off, 19); var cz = ReadF(zrm, off, 20);
            var r = ReadF(zrm, off, 6); var g = ReadF(zrm, off, 7); var bl = ReadF(zrm, off, 8);
            var isRail = (bl > r + 0.04f && bl >= 0.45f) || (r >= 0.90f && g >= 0.65f && bl <= 0.16f);
            if (!isRail) continue;

            var midX = (ax + bx + cx) / 3f;
            var midZ = (az + bz + cz) / 3f;
            var maxY = MathF.Max(ay, MathF.Max(by, cy));
            var gY = terrain.Sample(midX, midZ);
            if (midX < 293.0f || maxY - gY > 2.6f) protrudingSpikeTris++;
            if (midZ >= 255.5f && midZ <= 276.5f) bldgZoneRailTris++;
            else if (midZ >= 150f && midZ <= 245f) openHillRailTris++;
        }

        Assert.Equal(0, bldgZoneRailTris);
        Assert.Equal(0, protrudingSpikeTris);
        Assert.True(openHillRailTris >= 40, $"Expected guardrail to protect open steep hillside before house frontage, got {openHillRailTris}");
    }

    [Fact]
    public void MountainHairpinShoulder_GradesDownhillFillSmoothlyAndBuriesRetainingFooting()
    {
        const int w = 44, h = 44;
        const float cell = 15f;
        var heights = new float[w * h];
        // Radial mountain dome sloping steeply outward past radius 125m
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wx = (x + 0.5f) * cell;
            var wz = (z + 0.5f) * cell;
            var r = MathF.Sqrt((wx - 330f) * (wx - 330f) + (wz - 330f) * (wz - 330f));
            var drop = Math.Clamp((r - 115f) / 48f, 0f, 1f);
            heights[z * w + x] = 74f - drop * 16f;
        }

        var rawPts = new List<Vector2>();
        var jsonPts = new List<string>();
        for (var i = 0; i <= 24; i++)
        {
            var ang = MathF.PI * 0.12f + MathF.PI * 0.56f * i / 24f;
            var px = 330f + MathF.Cos(ang) * 128f;
            var pz = 330f + MathF.Sin(ang) * 128f;
            rawPts.Add(new Vector2(px, pz));
            jsonPts.Add($"[{px:F1},64.0,{pz:F1}]");
        }
        var json = $$"""{"roads":[{"roadClass":"Local","widthMeters":9.0,"points":[{{string.Join(",", jsonPts)}}]}],"buildings":[]}""";
        using var doc = JsonDocument.Parse(json);
        Assert.True(TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f));

        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 88, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = rawPts, profileY = new() }
        }, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 202, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 330f, 330f, 360f, out var triCount, out _, out _);
        Assert.True(triCount > 300);

        int oliveTris = 0, railTris = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            for (var k = 0; k < 27; k++)
                Assert.True(float.IsFinite(ReadF(zrm, off, k)));
            var r = ReadF(zrm, off, 6); var g = ReadF(zrm, off, 7); var bl = ReadF(zrm, off, 8);
            if (r >= 0.19f && r <= 0.26f && g >= 0.30f && g <= 0.37f && bl >= 0.11f && bl <= 0.15f) oliveTris++;
            if ((bl > r + 0.04f && bl >= 0.60f) || (r >= 0.90f && g >= 0.68f && bl <= 0.16f)) railTris++;
        }
        Assert.Equal(0, oliveTris);
        Assert.True(railTris >= 40, $"Expected continuous guardrail around mountain hairpin, got railTris={railTris}");

        // Verify zero above-ground dark plinth undercut and deep >= 1.15m footing burial
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var geoms = (Array)planArgs[3]!;
        var mCw = tb.GetMethod("PlanApproachCrosswalks", flags)!;
        var mSide = tb.GetMethod("ComputeRoadSidePlan", flags)!;

        var maxBaseAboveGround = float.NegativeInfinity;
        var worstFootClearance = float.NegativeInfinity;
        for (var gi = 0; gi < geoms.Length; gi++)
        {
            var g = geoms.GetValue(gi)!;
            var cw = mCw.Invoke(null, new[] { g, planArgs[2]!, planArgs[4]! });
            var side = mSide.Invoke(null, new[] { g, planArgs[2]!, planArgs[4]!, terrain, cw })!;
            foreach (var fName in new[] { "RibL", "RibR" })
            {
                var rib = (Array)side.GetType().GetField(fName)!.GetValue(side)!;
                for (var k = 0; k < rib.Length; k++)
                {
                    var st = rib.GetValue(k)!; var stT = st.GetType();
                    var basePt = (Vector2)stT.GetProperty("Base")!.GetValue(st)!;
                    var toePt = (Vector2)stT.GetProperty("FootToe")!.GetValue(st)!;
                    var yBase = (float)stT.GetProperty("YBase")!.GetValue(st)!;
                    var yFoot = (float)stT.GetProperty("YFootBot")!.GetValue(st)!;
                    maxBaseAboveGround = MathF.Max(maxBaseAboveGround, yBase - terrain.Sample(basePt.x, basePt.y));
                    worstFootClearance = MathF.Max(worstFootClearance, yFoot - terrain.Sample(toePt.x, toePt.y));
                }
            }
        }
        Assert.True(maxBaseAboveGround <= 0.01f, $"Expected retaining wall base seated at/below ground (worst={maxBaseAboveGround:F2}m)");
        Assert.True(worstFootClearance <= -1.15f, $"Expected retaining footing buried >= 1.15m below ground (worst={worstFootClearance:F2}m)");
    }

    [Fact]
    public void CrosswalkSafety_SuppressesDeadEndGuardrailedAndNarrowSplitterLandingsButPreservesNormalJunctions()
    {
        const int w = 48, h = 48;
        const float cell = 15f;
        var heights = new float[w * h];
        // Steep drop south of z=316m ONLY in the west half (x < 330m) so the west splitter has a longitudinal guardrail,
        // while east of x=330m is flat plateau (testing narrow <3.5m splitter without guardrail + normal 90-deg T-junction).
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wx = (x + 0.5f) * cell;
            var wz = (z + 0.5f) * cell;
            heights[z * w + x] = (wx < 330f && wz < 316f) ? MathF.Max(42f, 52f - (316f - wz) * 0.42f) : 52f;
        }
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // Connected graph testing all three cases:
        // 1) Guardrailed splitter at lowerNode=(250,300): 6.5m grassy splitter facing Road 102's longitudinal south guardrail at z=317m
        // 2) Narrow unguardrailed median at narrowNode=(390,306): 2.55m grassy median (< 3.5m) beside parallel Road 106 at z=317.5m
        // 3) Normal 90-degree T-junction at tNode=(520,380): wide open sidewalks on all approaches
        var raw = new List<RoadPolyline>
        {
            new() { id = 101, roadClass = RoadClass.Local, widthMeters = 8.0f, pointsXZ = new() { new(190, 317), new(310, 317) }, profileY = new() },
            new() { id = 102, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(190, 300), new(250, 300), new(310, 300) }, profileY = new() },
            new() { id = 103, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(250, 240), new(250, 300) }, profileY = new() },
            new() { id = 104, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(310, 300), new(310, 317) }, profileY = new() },
            new() { id = 105, roadClass = RoadClass.Local, widthMeters = 8.0f, pointsXZ = new() { new(310, 317), new(450, 317.5f) }, profileY = new() },
            new() { id = 106, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(310, 300), new(340, 306), new(390, 306), new(450, 306) }, profileY = new() },
            new() { id = 107, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(390, 245), new(390, 306) }, profileY = new() },
            new() { id = 108, roadClass = RoadClass.Local, widthMeters = 8.0f, pointsXZ = new() { new(450, 317.5f), new(450, 380) }, profileY = new() },
            new() { id = 201, roadClass = RoadClass.Local, widthMeters = 8.0f, pointsXZ = new() { new(450, 380), new(520, 380) }, profileY = new() },
            new() { id = 202, roadClass = RoadClass.Local, widthMeters = 8.0f, pointsXZ = new() { new(520, 380), new(590, 380) }, profileY = new() },
            new() { id = 203, roadClass = RoadClass.Local, widthMeters = 8.0f, pointsXZ = new() { new(520, 380), new(520, 450) }, profileY = new() },
        };
        var conditioned = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 203, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 390f, 340f, 360f, out var triCount, out _, out _);
        Assert.True(triCount > 400);
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var junctions = (System.Collections.IList)planArgs[2]!;
        var bldgGrid = tb.GetMethod("BuildBuildingGuardGrid", flags)!.Invoke(null, new object[] { scene.Buildings });
        var bfArgs = new object?[] { planArgs[3]!, planArgs[2]!, planArgs[4]!, bldgGrid, terrain, null, null };
        tb.GetMethod("BuildAndFilterRoadPlans", flags)!.Invoke(null, bfArgs);
        var geoms = (Array)planArgs[3]!;
        var cwPlans = (Array)bfArgs[5]!;
        var sidePlans = (Array)bfArgs[6]!;

        bool IsJuncNear(int jIdx, Vector2 target) =>
            jIdx >= 0 && Vector2.Distance((Vector2)junctions[jIdx]!.GetType().GetField("Centre")!.GetValue(junctions[jIdx])!, target) < 8f;

        int guardrailedArms = 0, guardrailedCw = 0, narrowArms = 0, narrowCw = 0, northRailSegs = 0, normalTJuncCw = 0;
        var lowerNode = new Vector2(250, 300);
        var narrowNode = new Vector2(390, 306);
        var tNode = new Vector2(520, 380);
        for (var i = 0; i < geoms.Length; i++)
        {
            var g = geoms.GetValue(i)!; var gt = g.GetType();
            if ((bool)gt.GetField("Suppressed")!.GetValue(g)!) continue;
            var pts = (List<Vector2>)gt.GetField("Pts")!.GetValue(g)!;
            var startJ = (int)gt.GetField("StartJunc")!.GetValue(g)!;
            var endJ = (int)gt.GetField("EndJunc")!.GetValue(g)!;
            var cw = cwPlans.GetValue(i)!; var ct = cw.GetType();
            var hasStart = (bool)ct.GetProperty("HasStart")!.GetValue(cw)!;
            var hasEnd = (bool)ct.GetProperty("HasEnd")!.GetValue(cw)!;
            var mid = pts[pts.Count / 2];

            var sp = sidePlans.GetValue(i)!;
            var railL = (bool[])sp.GetType().GetField("RailL")!.GetValue(sp)!;
            var railR = (bool[])sp.GetType().GetField("RailR")!.GetValue(sp)!;
            if (mid.x < 305f && mid.y > 312f)
                for (var k = 0; k < railL.Length; k++) if (railL[k] || railR[k]) northRailSegs++;

            var isHoriz = MathF.Abs(pts[0].y - pts[^1].y) < 10f;
            if (isHoriz && (IsJuncNear(startJ, lowerNode) || IsJuncNear(endJ, lowerNode)))
            {
                guardrailedArms++;
                if ((IsJuncNear(startJ, lowerNode) && hasStart) || (IsJuncNear(endJ, lowerNode) && hasEnd)) guardrailedCw++;
            }
            if (isHoriz && (IsJuncNear(startJ, narrowNode) || IsJuncNear(endJ, narrowNode)))
            {
                narrowArms++;
                if ((IsJuncNear(startJ, narrowNode) && hasStart) || (IsJuncNear(endJ, narrowNode) && hasEnd)) narrowCw++;
            }
            if (IsJuncNear(startJ, tNode) && hasStart) normalTJuncCw++;
            if (IsJuncNear(endJ, tNode) && hasEnd) normalTJuncCw++;
        }

        Assert.True(northRailSegs >= 5, $"Expected guardrail along upper west splitter road, got {northRailSegs}");
        Assert.True(guardrailedArms >= 2, $"Expected both horizontal approaches into guardrailed splitter junction, got {guardrailedArms}");
        Assert.Equal(0, guardrailedCw);
        Assert.True(narrowArms >= 2, $"Expected both horizontal approaches into narrow <3.5m splitter junction, got {narrowArms}");
        Assert.Equal(0, narrowCw);
        Assert.True(normalTJuncCw >= 2, $"Expected normal 90-degree T-junction crosswalks preserved, got {normalTJuncCw}");
    }

    [Fact]
    public void MountainDownhillBend_GradesFlushFillShoulderWithLowExposureAndContinuousGuardrail()
    {
        const int w = 44, h = 44;
        const float cell = 15f;
        var heights = new float[w * h];
        // Diagonal mountain slope descending toward (-X, +Z) at ~18%, mimicking a downhill left bend on a 15m grid
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wx = (x + 0.5f) * cell;
            var wz = (z + 0.5f) * cell;
            var ridge = (wx - wz) * 0.7071f;
            heights[z * w + x] = 48f + Math.Clamp(ridge * 0.18f, -22f, 22f);
        }

        var rawPts = new List<Vector2>();
        var jsonPts = new List<string>();
        for (var i = 0; i <= 18; i++)
        {
            var t = i / 18f;
            var px = 370f - t * 90f - MathF.Sin(t * MathF.PI) * 18f;
            var pz = 370f - t * 130f + MathF.Sin(t * MathF.PI) * 14f;
            rawPts.Add(new Vector2(px, pz));
            jsonPts.Add($"[{px:F1},48.0,{pz:F1}]");
        }
        var rawTerrain = new WorldTerrainSampler((float[])heights.Clone(), w, h, cell, 0f, 0f);
        var json = $$"""{"roads":[{"roadClass":"Local","widthMeters":9.0,"points":[{{string.Join(",", jsonPts)}}]}],"buildings":[]}""";
        using var doc = JsonDocument.Parse(json);
        Assert.True(TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f));

        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 91, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = rawPts, profileY = new() }
        }, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 204, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 320f, 310f, 320f, out var triCount, out _, out _);
        Assert.True(triCount > 300);

        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var bldgGrid = tb.GetMethod("BuildBuildingGuardGrid", flags)!.Invoke(null, new object[] { scene.Buildings });
        var bfArgs = new object?[] { planArgs[3]!, planArgs[2]!, planArgs[4]!, bldgGrid, terrain, null, null };
        tb.GetMethod("BuildAndFilterRoadPlans", flags)!.Invoke(null, bfArgs);
        var geoms = (Array)planArgs[3]!;
        var sidePlans = (Array)bfArgs[6]!;

        float maxExp = 0f, maxRawDrop = 0f, maxWallW = 0f;
        int railSegs = 0;
        for (var i = 0; i < geoms.Length; i++)
        {
            var g = geoms.GetValue(i)!; var gt = g.GetType();
            var pts = (List<Vector2>)gt.GetField("Pts")!.GetValue(g)!;
            var sideL = (List<Vector2>)gt.GetField("SideL")!.GetValue(g)!;
            var secs = (Array)gt.GetField("Sections")!.GetValue(g)!;
            var sp = sidePlans.GetValue(i)!;
            var ribL = (Array)sp.GetType().GetField("RibL")!.GetValue(sp)!;
            var railL = (bool[])sp.GetType().GetField("RailL")!.GetValue(sp)!;
            var railR = (bool[])sp.GetType().GetField("RailR")!.GetValue(sp)!;
            for (var k = 4; k < sideL.Count - 4; k++)
            {
                var ySL = (float)secs.GetValue(k)!.GetType().GetField("YSideL")!.GetValue(secs.GetValue(k)!)!;
                maxExp = MathF.Max(maxExp, ySL - terrain.Sample(sideL[k].x, sideL[k].y));
                maxRawDrop = MathF.Max(maxRawDrop, rawTerrain.Sample(pts[k].x, pts[k].y) - rawTerrain.Sample(sideL[k].x, sideL[k].y));
                maxWallW = MathF.Max(maxWallW, (float)ribL.GetValue(k)!.GetType().GetProperty("WallW")!.GetValue(ribL.GetValue(k)!)!);
                if (railL[k] || railR[k]) railSegs++;
            }
        }
        Assert.True(maxRawDrop >= 1.0f, $"Test slope should start steep (>= 1.0m across half-width), got {maxRawDrop:F2}m");
        Assert.True(maxExp <= 0.72f, $"Expected graded downhill bend shoulder exposure <= 0.72m, got {maxExp:F2}m");
        Assert.True(maxWallW <= 0.25f, $"Expected flush fill slope without tall retaining shelf (maxWallW={maxWallW:F2})");
        Assert.True(railSegs >= 10, $"Expected continuous downhill guardrail along graded bend, got railSegs={railSegs}");
    }

    [Fact]
    public void CurvedMountainBend_SmoothsCrossSectionTwistAndEliminatesDeckShadingSeams()
    {
        const int w = 44, h = 44;
        const float cell = 15f;
        var heights = new float[w * h];
        // Mountain ridge crest + cross-slope transition mimicking Road #16635 bend across 15m cells
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wx = (x + 0.5f) * cell;
            var wz = (z + 0.5f) * cell;
            var ridgeZ = MathF.Max(0f, 1f - MathF.Abs(wz - 300f) / 48f);
            var crossStep = wz < 300f ? (wx - 310f) * 0.16f : (wx - 310f) * 0.02f;
            heights[z * w + x] = 44f + ridgeZ * 4.5f + Math.Clamp(crossStep, -12f, 12f);
        }

        var rawPts = new List<Vector2>();
        for (var i = 0; i <= 20; i++)
        {
            var t = i / 20f;
            var px = 315f - MathF.Sin(t * MathF.PI * 0.85f) * 14f;
            var pz = 355f - t * 110f;
            rawPts.Add(new Vector2(px, pz));
        }

        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 16635, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = rawPts, profileY = new() }
        }, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 205, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 310f, 300f, 320f, out var triCount, out _, out _);
        Assert.True(triCount > 300);
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        // 1. Check cross-section twist rate across every station of the curved mountain bend
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var geoms = (Array)planArgs[3]!;
        var maxSegTwist = 0f;
        for (var i = 0; i < geoms.Length; i++)
        {
            var g = geoms.GetValue(i)!; var gt = g.GetType();
            var secs = (Array)gt.GetField("Sections")!.GetValue(g)!;
            for (var k = 1; k < secs.Length; k++)
            {
                var s0 = secs.GetValue(k - 1)!; var s1 = secs.GetValue(k)!;
                var st = s0.GetType();
                var t0 = (float)st.GetField("YRight")!.GetValue(s0)! - (float)st.GetField("YLeft")!.GetValue(s0)!;
                var t1 = (float)st.GetField("YRight")!.GetValue(s1)! - (float)st.GetField("YLeft")!.GetValue(s1)!;
                maxSegTwist = MathF.Max(maxSegTwist, MathF.Abs(t1 - t0));
            }
        }
        Assert.True(maxSegTwist <= 0.24f, $"Expected smooth curved cross-section twist <= 0.24m/seg, got {maxSegTwist:F3}m");

        // 2. Check emitted vertex normals match smoothly across every shared asphalt deck vertex (< 0.5 deg)
        static long Quant(float x, float y, float z) =>
            ((long)(int)MathF.Round(x * 200f) * 73856093L) ^ ((long)(int)MathF.Round(y * 200f) * 19349663L) ^ ((long)(int)MathF.Round(z * 200f) * 83492791L);

        var deckVertNorms = new Dictionary<long, Vector3>(triCount);
        var maxVertNormalJumpDeg = 0f;
        var deckTris = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            var ny0 = ReadF(zrm, off, 4);
            var r = ReadF(zrm, off, 6); var gr = ReadF(zrm, off, 7); var bl = ReadF(zrm, off, 8);
            if (ny0 < 0.80f || r < 0.14f || r > 0.28f || MathF.Abs(r - gr) > 0.04f || bl < r - 0.02f || bl > r + 0.06f) continue;
            deckTris++;
            for (var v = 0; v < 3; v++)
            {
                var b = v * 9;
                var key = Quant(ReadF(zrm, off, b), ReadF(zrm, off, b + 1), ReadF(zrm, off, b + 2));
                var vn = new Vector3(ReadF(zrm, off, b + 3), ReadF(zrm, off, b + 4), ReadF(zrm, off, b + 5)).normalized;
                if (deckVertNorms.TryGetValue(key, out var prev))
                {
                    var deg = MathF.Acos(Math.Clamp(Vector3.Dot(prev, vn), -1f, 1f)) * 180f / MathF.PI;
                    if (deg > maxVertNormalJumpDeg) maxVertNormalJumpDeg = deg;
                }
                else deckVertNorms[key] = vn;
            }
        }
        Assert.True(deckTris >= 60, $"Expected curved deck triangles inspected, got {deckTris}");
        Assert.True(maxVertNormalJumpDeg <= 0.5f, $"Expected zero triangular asphalt shading seams (<= 0.5 deg vertex normal jump), got {maxVertNormalJumpDeg:F2} deg");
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
