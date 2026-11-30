using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class RoadAndLotRealismTests
{
    [Fact]
    public void TerrainRoadLotGrader_PairwiseProjection_SmoothsRoadCorridorAndPreservesWilderness()
    {
        const int w = 48, h = 48;
        const float cell = 10f;
        var heights = new float[w * h];
        // Build a steep 45% cliff across x = 18..28
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var t = Math.Clamp((x - 18f) / 10f, 0f, 1f);
            heights[z * w + x] = 20f + t * 45f;
        }
        var wildBefore = heights[2 * w + 22]; // far south wilderness at z=25m (road is at z=240m)

        var json = """
        {
          "roads": [
            { "roadClass": "Arterial", "widthMeters": 9.0, "points": [[40,20,240],[240,42,240],[440,65,240]] }
          ],
          "buildings": [
            { "rect": [220, 265, 16, 12], "yaw": 0 }
          ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        var ok = TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f);
        Assert.True(ok);

        // Along the graded road corridor (z = 24), peak slope must relax well below raw 45% (<= 17%)
        var maxRoadSlope = 0f;
        for (var x = 6; x < 42; x++)
        {
            var slope = MathF.Abs(heights[24 * w + (x + 1)] - heights[24 * w + x]) / cell;
            if (slope > maxRoadSlope) maxRoadSlope = slope;
        }
        Assert.True(maxRoadSlope <= 0.17f, $"Expected graded road corridor slope <= 17%, got {maxRoadSlope * 100f:F1}%");
        // Distant wilderness outside corridor must remain completely untouched
        Assert.Equal(wildBefore, heights[2 * w + 22], 3);
    }

    [Fact]
    public void RoadNetworkConditioner_SplitsXCrossingsClearsBuildingsAndBuildsCleanZrm1()
    {
        const int w = 40, h = 40;
        var heights = new float[w * h];
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
            heights[z * w + x] = 50f + x * 0.6f + MathF.Sin(z * 0.15f) * 1.2f;
        var terrain = new WorldTerrainSampler(heights, w, h, 10f, 0f, 0f);

        var rawRoads = new List<RoadPolyline>
        {
            new()
            {
                id = 1, roadClass = RoadClass.Arterial, widthMeters = 9f,
                pointsXZ = new List<Vector2> { new(60, 200), new(340, 200) },
                profileY = new List<float>()
            },
            new()
            {
                id = 2, roadClass = RoadClass.Local, widthMeters = 7f,
                pointsXZ = new List<Vector2> { new(200, 60), new(200, 340) },
                profileY = new List<float>()
            },
            // Nearby disconnected local street 28m east of the main network -> must be bridged into 1 network!
            new()
            {
                id = 3, roadClass = RoadClass.Local, widthMeters = 6.8f,
                pointsXZ = new List<Vector2> { new(228, 120), new(280, 120), new(280, 160) },
                profileY = new List<float>()
            }
        };

        var buildings = new List<WorldSimBuildingMeta>
        {
            // Place a building right next to the road edge to verify OBB clearance nudging
            new() { BuildingIdx = 0, X = 130f, Y = 58f, Z = 201f, Width = 12f, Depth = 10f, Height = 8f, YawRad = 0f, Use = "store" }
        };

        var conditioned = RoadNetworkConditioner.Condition(rawRoads, terrain, buildings);
        Assert.True(conditioned.Count >= 4, "Expected mid-span X-crossing to split into >= 4 road arms");

        var grid = new Dictionary<long, List<int>>();
        for (var i = 0; i < conditioned.Count; i++)
        {
            var k = ((long)0 << 32) | 0u;
            if (!grid.TryGetValue(k, out var bucket)) { bucket = new List<int>(); grid[k] = bucket; }
            bucket.Add(i);
        }
        var scene = new LoadedWorldSimScene
        {
            Seed = 99, Terrain = terrain, Polylines = conditioned, RoadGrid = grid, Buildings = buildings
        };

        var audit = RoadAuditEngine.Analyze("seed-test", scene, 200f, 200f, 400f);
        Assert.Equal(0, audit.BuildingOverlaps);
        Assert.Equal(0, audit.BuriedSegments);
        Assert.Equal(0, audit.FloatingSegments);
        Assert.Equal(0, audit.OrphanLanes);
        Assert.True(audit.HealthScore >= 98, $"Expected HealthScore >= 98, got {audit.HealthScore}");

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 200f, 200f, 400f, out var tris, out var junctions, out var roads);
        Assert.Equal("ZRM1", Encoding.ASCII.GetString(zrm, 0, 4));
        Assert.True(tris > 100 && junctions >= 1 && roads >= 4);
        Assert.Equal((uint)tris, BinaryPrimitives.ReadUInt32LittleEndian(zrm.AsSpan(4, 4)));
        // Confirm zero NaN/Infinity floats in emitted geometry stream
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));
    }

    [Fact]
    public void RoadNetworkConditioner_DeduplicatesAcuteParallelForksAndBridgesDistantSubGrid()
    {
        const int w = 48, h = 48;
        var heights = new float[w * h];
        for (var i = 0; i < heights.Length; i++) heights[i] = 40f;
        var terrain = new WorldTerrainSampler(heights, w, h, 10f, 0f, 0f);

        var rawRoads = new List<RoadPolyline>
        {
            new()
            {
                id = 1, roadClass = RoadClass.Arterial, widthMeters = 9f,
                pointsXZ = new List<Vector2> { new(40, 200), new(240, 200) },
                profileY = new List<float>()
            },
            // Overlapping near-parallel local fork running only 3m beside the Arterial at ~5 deg
            new()
            {
                id = 2, roadClass = RoadClass.Local, widthMeters = 6.8f,
                pointsXZ = new List<Vector2> { new(60, 202), new(180, 203.5f) },
                profileY = new List<float>()
            },
            // Disconnected suburban sub-grid 130m north of the Arterial -> must bridge cleanly!
            new()
            {
                id = 3, roadClass = RoadClass.Local, widthMeters = 6.8f,
                pointsXZ = new List<Vector2> { new(120, 330), new(220, 330), new(220, 390) },
                profileY = new List<float>()
            }
        };

        var conditioned = RoadNetworkConditioner.Condition(rawRoads, terrain, new List<WorldSimBuildingMeta>());
        var grid = new Dictionary<long, List<int>>();
        for (var i = 0; i < conditioned.Count; i++)
        {
            var pts = conditioned[i].pointsXZ;
            for (var p = 0; p < pts.Count; p++)
            {
                var k = ((long)(int)MathF.Floor(pts[p].x / 256f) << 32) | (uint)(int)MathF.Floor(pts[p].y / 256f);
                if (!grid.TryGetValue(k, out var bucket)) { bucket = new List<int>(); grid[k] = bucket; }
                if (!bucket.Contains(i)) bucket.Add(i);
            }
        }
        var scene = new LoadedWorldSimScene
        {
            Seed = 101, Terrain = terrain, Polylines = conditioned, RoadGrid = grid, Buildings = new List<WorldSimBuildingMeta>()
        };

        var audit = RoadAuditEngine.Analyze("seed-fork", scene, 180f, 260f, 400f);
        Assert.Equal(0, audit.OrphanLanes);
        Assert.Equal(1, audit.StronglyConnectedComponents);
        Assert.True(audit.MaxGradePct <= 20f, $"Expected MaxGradePct <= 20%, got {audit.MaxGradePct}%");
    }

    [Fact]
    public void RoadMeshStreamBuilder_EmitsUniversalSteepDropGuardrailsAndValidFloats()
    {
        const int w = 32, h = 32;
        var flat = new float[w * h];
        var cliff = new float[w * h];
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            flat[z * w + x] = 50f;
            // Steep cliff drop immediately south of z = 160m (z < 15 drops 10m)
            cliff[z * w + x] = z < 15 ? 38f : 50f;
        }

        List<RoadPolyline> MakeRoad(WorldTerrainSampler t) => RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new()
            {
                id = 1, roadClass = RoadClass.Local, widthMeters = 7.0f,
                pointsXZ = new List<Vector2> { new(60, 160), new(240, 160) },
                profileY = new List<float>()
            }
        }, t, new List<WorldSimBuildingMeta>());

        LoadedWorldSimScene MakeScene(float[] hArr)
        {
            var t = new WorldTerrainSampler(hArr, w, h, 10f, 0f, 0f);
            var rds = MakeRoad(t);
            var g = new Dictionary<long, List<int>> { [0L] = new() };
            for (var i = 0; i < rds.Count; i++) g[0L].Add(i);
            return new LoadedWorldSimScene { Seed = 7, Terrain = t, Polylines = rds, RoadGrid = g, Buildings = new() };
        }

        var flatZrm = RoadMeshStreamBuilder.BuildBinary(MakeScene(flat), 150, 160, 300, out var flatTris, out _, out _);
        var cliffZrm = RoadMeshStreamBuilder.BuildBinary(MakeScene(cliff), 150, 160, 300, out var cliffTris, out _, out _);
        Assert.True(cliffTris > flatTris + 40, $"Expected steep hillside Local road to emit guardrail + two-tier batter triangles (cliff={cliffTris}, flat={flatTris})");
        for (var off = 16; off + 4 <= cliffZrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(cliffZrm.AsSpan(off, 4))));
    }

    [Fact]
    public void RoadNetworkConditioner_SplitsSharedInteriorVertexXCrossingsIntoCleanFourWayJunction()
    {
        const int w = 40, h = 40;
        var heights = new float[w * h];
        for (var i = 0; i < heights.Length; i++) heights[i] = 50f;
        var terrain = new WorldTerrainSampler(heights, w, h, 10f, 0f, 0f);

        // Two 3-vertex arterials crossing EXACTLY at their shared interior vertex (200, 200)
        var rawRoads = new List<RoadPolyline>
        {
            new()
            {
                id = 1, roadClass = RoadClass.Arterial, widthMeters = 9.5f,
                pointsXZ = new List<Vector2> { new(80, 200), new(200, 200), new(320, 200) },
                profileY = new List<float>()
            },
            new()
            {
                id = 2, roadClass = RoadClass.Arterial, widthMeters = 9.5f,
                pointsXZ = new List<Vector2> { new(200, 80), new(200, 200), new(200, 320) },
                profileY = new List<float>()
            }
        };

        var conditioned = RoadNetworkConditioner.Condition(rawRoads, terrain, new List<WorldSimBuildingMeta>());
        Assert.Equal(4, conditioned.Count);

        var grid = new Dictionary<long, List<int>> { [0L] = new() };
        for (var i = 0; i < conditioned.Count; i++) grid[0L].Add(i);
        var scene = new LoadedWorldSimScene { Seed = 103, Terrain = terrain, Polylines = conditioned, RoadGrid = grid, Buildings = new() };

        RoadMeshStreamBuilder.BuildBinary(scene, 200, 200, 300, out var tris, out var junctions, out var roads);
        Assert.Equal(1, junctions);
        Assert.Equal(4, roads);
        Assert.True(tris > 100);
    }

    [Fact]
    public void MountainDownhillShoulder_GradesTerrainWithoutOliveShelfAndRetainsGuardrail()
    {
        const int w = 48, h = 48;
        const float cell = 15f;
        var heights = new float[w * h];
        // Continuous hillside sloping downhill toward -Z at 22% (3.3m per 15m cell)
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
            heights[z * w + x] = 20f + z * 3.3f;

        // Upper mountain road along z=360m (gz=24), tiny 14m raw ghost stub at z=348m, lower road at z=300m
        var json = """
        {
          "roads": [
            { "roadClass": "Local", "widthMeters": 9.0, "points": [[90,99,360],[360,99,360],[630,99,360]] },
            { "roadClass": "Town",  "widthMeters": 7.0, "points": [[350,96,348],[364,96,348]] },
            { "roadClass": "Local", "widthMeters": 7.0, "points": [[90,86,300],[360,86,300],[630,86,300]] }
          ],
          "buildings": []
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f));

        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        var centerY = terrain.Sample(360f, 360f);
        var shoulderY = terrain.Sample(360f, 353.8f); // 6.2m downhill at sidewalk outer edge
        var lowerY = terrain.Sample(360f, 300f);
        Assert.True(centerY - shoulderY < 0.70f, $"Expected graded terrain to meet downhill shoulder cleanly, got drop={centerY - shoulderY:F2}m");
        Assert.True(centerY - lowerY > 5.0f, $"Expected lower parallel road to stay unburied below upper road (diff={centerY - lowerY:F2}m)");

        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new List<Vector2> { new(120, 360), new(600, 360) }, profileY = new() }
        }, terrain, new List<WorldSimBuildingMeta>());
        var grid = new Dictionary<long, List<int>>();
        for (var i = 0; i < conditioned.Count; i++)
            foreach (var pt in conditioned[i].pointsXZ)
            {
                var k = ((long)(int)MathF.Floor(pt.x / 256f) << 32) | (uint)(int)MathF.Floor(pt.y / 256f);
                if (!grid.TryGetValue(k, out var b)) { b = new List<int>(); grid[k] = b; }
                if (!b.Contains(i)) b.Add(i);
            }
        var scene = new LoadedWorldSimScene { Seed = 109, Terrain = terrain, Polylines = conditioned, RoadGrid = grid, Buildings = new() };
        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 360f, 360f, 320f, out var triCount, out _, out _);
        Assert.True(triCount > 200);

        int oliveBermTris = 0, railTris = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            for (var k = 0; k < 27; k++)
                Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + k * 4, 4))));
            var r = BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + 6 * 4, 4));
            var g = BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + 7 * 4, 4));
            var b = BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + 8 * 4, 4));
            if (r >= 0.19f && r <= 0.26f && g >= 0.30f && g <= 0.37f && b >= 0.11f && b <= 0.15f) oliveBermTris++;
            if ((r >= 0.60f && b >= 0.68f && b > r + 0.04f) || (r >= 0.90f && g >= 0.68f && b <= 0.16f)) railTris++;
        }
        Assert.Equal(0, oliveBermTris);
        Assert.True(railTris >= 40, $"Expected continuous W-beam guardrail on graded mountain shoulder, got railTris={railTris}");
    }

    [Fact]
    public void CurvedMountainRetainingWall_SharesExactStationVerticesWithZeroSteppedJoints()
    {
        const int w = 40, h = 40;
        const float cell = 10f;
        var heights = new float[w * h];
        // Radial hillside dome: high inside radius < 65m, dropping steeply outside radius > 72m
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wx = (x + 0.5f) * cell;
            var wz = (z + 0.5f) * cell;
            var r = MathF.Sqrt((wx - 200f) * (wx - 200f) + (wz - 200f) * (wz - 200f));
            var drop = Math.Clamp((r - 68f) / 14f, 0f, 1f);
            heights[z * w + x] = 62f - drop * 6.5f;
        }
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // Smooth 90-degree curved mountain bend hugging radius = 70m (24 segments)
        var pts = new List<Vector2>();
        const int segs = 24;
        for (var i = 0; i <= segs; i++)
        {
            var ang = MathF.PI * 0.10f + MathF.PI * 0.55f * i / segs;
            pts.Add(new Vector2(200f + MathF.Cos(ang) * 70f, 200f + MathF.Sin(ang) * 70f));
        }
        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 77, roadClass = RoadClass.Local, widthMeters = 8.0f, pointsXZ = pts, profileY = new() }
        }, terrain, new List<WorldSimBuildingMeta>());
        var grid = new Dictionary<long, List<int>> { [0L] = new() };
        for (var i = 0; i < conditioned.Count; i++) grid[0L].Add(i);
        var scene = new LoadedWorldSimScene { Seed = 127, Terrain = terrain, Polylines = conditioned, RoadGrid = grid, Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 200f, 200f, 300f, out var triCount, out _, out _);
        Assert.True(triCount > 300);

        // Verify zero NaNs and check retaining wall continuity via internal side ribbon plan
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        var tBuilder = typeof(RoadMeshStreamBuilder);
        var mPlan = tBuilder.GetMethod("PlanRoadNetwork", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        mPlan.Invoke(null, planArgs);
        var geoms = (Array)planArgs[3]!;
        var mCw = tBuilder.GetMethod("PlanApproachCrosswalks", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var mSide = tBuilder.GetMethod("ComputeRoadSidePlan", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        var checkedStations = 0;
        var maxWallStep = 0f;
        var maxFootClearance = float.NegativeInfinity;
        var maxWallWeight = 0f;
        for (var gi = 0; gi < geoms.Length; gi++)
        {
            var g = geoms.GetValue(gi)!;
            var cw = mCw.Invoke(null, new[] { g, planArgs[2]!, planArgs[4]! });
            var side = mSide.Invoke(null, new[] { g, planArgs[2]!, planArgs[4]!, terrain, cw })!;
            var ribL = (Array)side.GetType().GetField("RibL")!.GetValue(side)!;
            var ribR = (Array)side.GetType().GetField("RibR")!.GetValue(side)!;
            foreach (var rib in new[] { ribL, ribR })
            {
                for (var k = 0; k < rib.Length; k++)
                {
                    var st = rib.GetValue(k)!;
                    var stT = st.GetType();
                    var ww = (float)stT.GetProperty("WallW")!.GetValue(st)!;
                    var toe = (Vector2)stT.GetProperty("FootToe")!.GetValue(st)!;
                    var yFoot = (float)stT.GetProperty("YFootBot")!.GetValue(st)!;
                    if (ww > maxWallWeight) maxWallWeight = ww;
                    var clear = yFoot - terrain.Sample(toe.x, toe.y);
                    if (clear > maxFootClearance) maxFootClearance = clear;
                    if (k > 0)
                    {
                        var prevW = (float)stT.GetProperty("WallW")!.GetValue(rib.GetValue(k - 1)!)!;
                        var dw = MathF.Abs(ww - prevW);
                        if (dw > maxWallStep) maxWallStep = dw;
                    }
                    checkedStations++;
                }
            }
        }
        Assert.True(checkedStations >= 20, "Expected curved mountain stations to be inspected");
        Assert.True(maxWallWeight >= 0.70f, $"Expected retaining wall ribbon to engage around steep mountain bend (maxWallWeight={maxWallWeight:F2})");
        Assert.True(maxWallStep <= 0.35f, $"Expected smooth retaining wall transition with zero abrupt steps (maxWallStep={maxWallStep:F2})");
        Assert.True(maxFootClearance <= -0.70f, $"Expected continuous footing buried >= 0.70m below terrain (worst={maxFootClearance:F2}m)");
    }

    [Fact]
    public void AcuteConvergingMerge_ClipsSecondaryApproachDashesAndEmitsSingleIslandNoseTaper()
    {
        const int w = 40, h = 40;
        var heights = new float[w * h];
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++) heights[z * w + x] = 80f + x * 0.45f + z * 0.25f;
        var terrain = new WorldTerrainSampler(heights, w, h, 10f, 0f, 0f);

        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(100, 200), new(160, 200) }, profileY = new() },
            new() { id = 2, roadClass = RoadClass.Local, widthMeters = 9f, pointsXZ = new() { new(160, 200), new(182, 198.5f), new(220, 194) }, profileY = new() },
            new() { id = 3, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new() { new(160, 200), new(176, 206.5f), new(196, 208.5f), new(220, 209) }, profileY = new() },
            new() { id = 4, roadClass = RoadClass.Local, widthMeters = 7f, pointsXZ = new() { new(220, 194), new(220, 209) }, profileY = new() },
        }, terrain, new List<WorldSimBuildingMeta>());
        var grid = new Dictionary<long, List<int>> { [0L] = Enumerable.Range(0, conditioned.Count).ToList() };
        var scene = new LoadedWorldSimScene { Seed = 128, Terrain = terrain, Polylines = conditioned, RoadGrid = grid, Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 180f, 200f, 300f, out var triCount, out var juncCount, out _);
        Assert.True(triCount > 150 && juncCount >= 1);
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var junctions = (System.Collections.IList)planArgs[2]!; var geoms = (Array)planArgs[3]!; var roadGrid = planArgs[4]!;
        var mCw = tb.GetMethod("PlanApproachCrosswalks", flags)!; var mSide = tb.GetMethod("ComputeRoadSidePlan", flags)!;
        var mMerge = tb.GetMethod("ComputeMergeCenterlinePlan", flags)!; var mCl = tb.GetMethod("ComputeCenterlineClip", flags)!;
        var mApply = tb.GetMethod("ApplyMergeCenterlineClip", flags)!;

        var dashes = new List<(int RoadIdx, Vector2 Mid, Vector2 Dir, float Hw, int SPartner, int EPartner)>();
        var suppressedSegs = 0;
        for (var i = 0; i < geoms.Length; i++)
        {
            var g = geoms.GetValue(i)!; var gt = g.GetType();
            if ((bool)gt.GetField("Suppressed")!.GetValue(g)!) continue;
            var pts = (List<Vector2>)gt.GetField("Pts")!.GetValue(g)!;
            var cum = (float[])gt.GetField("Cum")!.GetValue(g)!; var hwArr = (float[])gt.GetField("HalfW")!.GetValue(g)!;
            var ss = gt.GetField("StartSeam")!.GetValue(g); var es = gt.GetField("EndSeam")!.GetValue(g);
            var sp = ss != null && (bool)ss.GetType().GetField("Active")!.GetValue(ss)! ? (int)ss.GetType().GetField("PartnerRoadIdx")!.GetValue(ss)! : -1;
            var ep = es != null && (bool)es.GetType().GetField("Active")!.GetValue(es)! ? (int)es.GetType().GetField("PartnerRoadIdx")!.GetValue(es)! : -1;
            var cw = mCw.Invoke(null, new[] { g, junctions, roadGrid })!;
            var side = mSide.Invoke(null, new[] { g, junctions, roadGrid, terrain, cw })!;
            var merge = mMerge.Invoke(null, new[] { g, geoms, junctions, roadGrid, side })!;
            var supp = (bool[])merge.GetType().GetField("SuppressSeg")!.GetValue(merge)!;
            for (var k = 1; k < pts.Count; k++)
            {
                if (supp[k]) { suppressedSegs++; continue; }
                var ca = new object?[] { g, cum[k - 1], cum[k], cw, 0f, 0f }; mCl.Invoke(null, ca);
                var aa = new object?[] { g, k, cum[k - 1], cum[k], merge, ca[4]!, ca[5]! }; mApply.Invoke(null, aa);
                float t0 = (float)aa[5]!, t1 = (float)aa[6]!;
                if (t1 <= t0 + 0.04f || (((int)(cum[k - 1] / 3.4f) & 1) != 0)) continue;
                var a = Vector2.Lerp(pts[k - 1], pts[k], t0); var b = Vector2.Lerp(pts[k - 1], pts[k], t1);
                if ((b - a).sqrMagnitude > 1e-4f) dashes.Add((i, 0.5f * (a + b), (b - a).normalized, 0.5f * (hwArr[k - 1] + hwArr[k]), sp, ep));
            }
        }
        Assert.True(suppressedSegs >= 1, "Expected secondary converging arm to suppress dashes in merge zone");
        var conflicts = 0;
        for (var a = 0; a < dashes.Count; a++)
        for (var b = a + 1; b < dashes.Count; b++)
            if (dashes[a].RoadIdx != dashes[b].RoadIdx && dashes[b].RoadIdx != dashes[a].SPartner && dashes[b].RoadIdx != dashes[a].EPartner
                && Vector2.Distance(dashes[a].Mid, dashes[b].Mid) <= dashes[a].Hw + dashes[b].Hw + 1.2f
                && MathF.Abs(Vector2.Dot(dashes[a].Dir, dashes[b].Dir)) >= 0.50f) conflicts++;
        Assert.Equal(0, conflicts);

        var taperTris = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            var x = BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4));
            var r = BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + 24, 4));
            var gc = BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + 28, 4));
            var bc = BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off + 32, 4));
            if (x >= 162f && x <= 198f && MathF.Abs(r - 0.89f) < 0.005f && MathF.Abs(gc - 0.90f) < 0.005f && MathF.Abs(bc - 0.91f) < 0.005f)
                taperTris++;
        }
        Assert.True(taperTris >= 2, $"Expected unified solid-white gore taper in merge throat, got {taperTris} tris");
    }
}
