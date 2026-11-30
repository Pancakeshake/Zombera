using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class AcuteForkAndGuardrailClearanceTests
{
    [Fact]
    public void SteepDropGuardrail_PlacesPostsOnOuterBarrierStripAndPreservesClearSidewalkWidth()
    {
        const int w = 44, h = 44;
        const float cell = 15f;
        var heights = new float[w * h];
        // Steep mountain drop descending toward -X so the left side of +Z roads needs continuous guardrails
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
            heights[z * w + x] = 20f + x * 2.5f;

        var json = """
        {
          "roads": [
            { "roadClass": "Local", "widthMeters": 9.0, "points": [[300,70,120],[300,70,320]] },
            { "roadClass": "Arterial", "widthMeters": 10.0, "points": [[300,70,380],[300,70,560]] }
          ],
          "buildings": []
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f));

        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 501, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(300, 140), new(300, 300) }, profileY = new() },
            new() { id = 502, roadClass = RoadClass.Arterial, widthMeters = 10.0f, pointsXZ = new() { new(300, 395), new(300, 545) }, profileY = new() }
        }, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 301, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 300f, 340f, 400f, out var triCount, out _, out _);
        Assert.True(triCount > 400);

        float minLocalClear = float.MaxValue, minArtClear = float.MaxValue;
        int localRailTris = 0, artRailTris = 0, barrierStripTris = 0, vergeTrisOnGuardrailedLocal = 0;
        const float curbWidth = 0.28f;

        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            for (var k = 0; k < 27; k++)
                Assert.True(float.IsFinite(ReadF(zrm, off, k)));

            var ax = ReadF(zrm, off, 0); var ay = ReadF(zrm, off, 1); var az = ReadF(zrm, off, 2);
            var bx = ReadF(zrm, off, 9); var by = ReadF(zrm, off, 10); var bz = ReadF(zrm, off, 11);
            var cx = ReadF(zrm, off, 18); var cy = ReadF(zrm, off, 19); var cz = ReadF(zrm, off, 20);
            var r = ReadF(zrm, off, 6); var g = ReadF(zrm, off, 7); var bl = ReadF(zrm, off, 8);
            var midZ = (az + bz + cz) / 3f;
            var maxX = MathF.Max(ax, MathF.Max(bx, cx));
            var ySpan = MathF.Max(ay, MathF.Max(by, cy)) - MathF.Min(ay, MathF.Min(by, cy));

            var isRail = (bl > r + 0.04f && bl >= 0.45f) || (r >= 0.90f && g >= 0.65f && bl <= 0.16f)
                || (bl - r >= 0.055f && MathF.Abs(r - 0.24f) < 0.035f && ySpan >= 0.15f);
            if (isRail)
            {
                if (midZ >= 155f && midZ <= 285f)
                {
                    localRailTris++;
                    var curbOuterX = 300f - 4.5f - curbWidth;
                    minLocalClear = MathF.Min(minLocalClear, curbOuterX - maxX);
                }
                else if (midZ >= 410f && midZ <= 530f)
                {
                    artRailTris++;
                    var curbOuterX = 300f - 5.0f - curbWidth;
                    minArtClear = MathF.Min(minArtClear, curbOuterX - maxX);
                }
            }
            if (MathF.Abs(r - 0.38f) < 0.015f && MathF.Abs(g - 0.38f) < 0.015f && MathF.Abs(bl - 0.37f) < 0.015f)
                barrierStripTris++;
            if (midZ >= 165f && midZ <= 275f && maxX < 296f && g > r + 0.08f && g > bl + 0.10f)
                vergeTrisOnGuardrailedLocal++;
        }

        Assert.True(localRailTris >= 40, $"Expected guardrail triangles along Local mountain road, got {localRailTris}");
        Assert.True(artRailTris >= 40, $"Expected guardrail triangles along Arterial mountain road, got {artRailTris}");
        Assert.True(barrierStripTris >= 20, $"Expected dedicated outer concrete barrier-curb strip, got {barrierStripTris} tris");
        Assert.Equal(0, vergeTrisOnGuardrailedLocal);
        Assert.True(minLocalClear >= 1.65f, $"Expected >= 1.65m unobstructed Local sidewalk from curb to rail face, got {minLocalClear:F2}m");
        Assert.True(minArtClear >= 1.65f, $"Expected >= 1.65m unobstructed Arterial sidewalk from curb to rail face, got {minArtClear:F2}m");
    }

    [Fact]
    public void AcuteConvergingFork_TrimsFacingSidewalksToBullnoseAndPaintsGoreWithoutNeedle()
    {
        const int w = 44, h = 44;
        const float cell = 10f;
        var heights = new float[w * h];
        for (var i = 0; i < heights.Length; i++) heights[i] = 45f;
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // 45-degree acute fork at (240, 200) modeling seed-1 Junc#217 (#30282 & #25823) + 90-degree T-junction at (150, 200)
        var raw = new List<RoadPolyline>
        {
            new() { id = 601, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(100, 200), new(150, 200) }, profileY = new() },
            new() { id = 602, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(150, 200), new(240, 200) }, profileY = new() },
            new() { id = 603, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(150, 200), new(150, 140) }, profileY = new() },
            new() { id = 604, roadClass = RoadClass.Local, widthMeters = 9.0f, pointsXZ = new() { new(240, 200), new(320, 200) }, profileY = new() },
            new() { id = 605, roadClass = RoadClass.Local, widthMeters = 6.0f, pointsXZ = new() { new(190, 250), new(215, 225), new(240, 200) }, profileY = new() }
        };
        var conditioned = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 302, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 210f, 210f, 320f, out var triCount, out var juncCount, out _);
        Assert.True(triCount > 300 && juncCount >= 2);
        for (var off = 16; off + 4 <= zrm.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrm.AsSpan(off, 4))));

        // Inspect clipped sidewalk intervals along both arms entering the 45-degree fork at (240, 200)
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        var tb = typeof(RoadMeshStreamBuilder);
        var planArgs = new object?[] { conditioned, terrain, null, null, null };
        tb.GetMethod("PlanRoadNetwork", flags)!.Invoke(null, planArgs);
        var junctions = (System.Collections.IList)planArgs[2]!;
        var geoms = (Array)planArgs[3]!;
        var roadGrid = planArgs[4]!;
        var bldgGrid = tb.GetMethod("BuildBuildingGuardGrid", flags)!.Invoke(null, new object[] { scene.Buildings });
        var bfArgs = new object?[] { geoms, junctions, roadGrid, bldgGrid, terrain, null, null };
        tb.GetMethod("BuildAndFilterRoadPlans", flags)!.Invoke(null, bfArgs);
        var sidePlans = (Array)bfArgs[6]!;
        var mClr = tb.GetMethod("ClearanceToOtherRoadEdge", flags)!;

        var forkApex = new Vector2(240f, 200f);
        var minEmittedForkGap = float.MaxValue;
        var trimmedAcuteSegs = 0;
        for (var i = 0; i < geoms.Length; i++)
        {
            var g = geoms.GetValue(i)!; var gt = g.GetType();
            if ((bool)gt.GetField("Suppressed")!.GetValue(g)!) continue;
            var pts = (List<Vector2>)gt.GetField("Pts")!.GetValue(g)!;
            var left = (List<Vector2>)gt.GetField("Left")!.GetValue(g)!;
            var right = (List<Vector2>)gt.GetField("Right")!.GetValue(g)!;
            var sp = sidePlans.GetValue(i)!;
            var clipL = (Array)sp.GetType().GetField("ClipL")!.GetValue(sp)!;
            var clipR = (Array)sp.GetType().GetField("ClipR")!.GetValue(sp)!;

            for (var side = 0; side < 2; side++)
            {
                var clips = side == 0 ? clipL : clipR;
                var edges = side == 0 ? left : right;
                for (var k = 1; k < pts.Count; k++)
                {
                    var c = clips.GetValue(k)!; var ct = c.GetType();
                    var emit = (bool)ct.GetField("Emit")!.GetValue(c)!;
                    var acuteFork = (bool)ct.GetField("AcuteFork")!.GetValue(c)!;
                    if (acuteFork && !emit) trimmedAcuteSegs++;
                    if (!emit || !acuteFork) continue;
                    var ta = (float)ct.GetField("TA")!.GetValue(c)!;
                    var tbv = (float)ct.GetField("TB")!.GetValue(c)!;
                    var pA = Vector2.Lerp(edges[k - 1], edges[k], ta);
                    var pB = Vector2.Lerp(edges[k - 1], edges[k], tbv);
                    if (Vector2.Distance(pA, forkApex) < 28f)
                        minEmittedForkGap = MathF.Min(minEmittedForkGap, (float)mClr.Invoke(null, new object[] { pA, i, -1, roadGrid })!);
                    if (Vector2.Distance(pB, forkApex) < 28f)
                        minEmittedForkGap = MathF.Min(minEmittedForkGap, (float)mClr.Invoke(null, new object[] { pB, i, -1, roadGrid })!);
                }
            }
        }

        Assert.True(trimmedAcuteSegs >= 2, $"Expected both converging fork arms to trim acute needle sidewalk segments, got {trimmedAcuteSegs}");
        Assert.True(minEmittedForkGap >= 4.4f, $"Expected acute fork sidewalks to terminate before narrowing into a needle (min emitted gap={minEmittedForkGap:F2}m)");

        // Confirm crisp painted white gore markings (0.89, 0.90, 0.91) appear inside the acute fork throat
        var gorePaintTris = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            var x = ReadF(zrm, off, 0); var z = ReadF(zrm, off, 2);
            var r = ReadF(zrm, off, 6); var g = ReadF(zrm, off, 7); var b = ReadF(zrm, off, 8);
            if (x >= 210f && x <= 242f && z >= 198f && z <= 228f
                && MathF.Abs(r - 0.89f) < 0.005f && MathF.Abs(g - 0.90f) < 0.005f && MathF.Abs(b - 0.91f) < 0.005f)
                gorePaintTris++;
        }
        Assert.True(gorePaintTris >= 8, $"Expected painted white V-gore markings ahead of rounded bullnose, got {gorePaintTris} tris");
        Assert.True(gorePaintTris <= 44, $"Expected clean single painted V-gore without cramped diagonal chevron slivers, got {gorePaintTris} tris");
    }

    [Fact]
    public void TerrainRoadLotGrader_SmoothsOrphanedCutBankPyramidSpireWhilePreservingRoadsPadsAndWilderness()
    {
        const int w = 48, h = 48;
        const float cell = 15f;
        var heights = new float[w * h];
        // High hillside plateau around y=110m descending smoothly east, mimicking seed-1 suburban hillside
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
            heights[z * w + x] = 110f - x * 0.45f;

        // Ring of lower suburban roads & a house pad around (360,360) leaving an orphaned 1-cell spire at (24,24)
        var cx = 24; var cz = 24;
        for (var dz = -6; dz <= 6; dz++)
        for (var dx = -6; dx <= 6; dx++)
        {
            var r = MathF.Sqrt(dx * dx + dz * dz);
            if (r >= 2.2f && r <= 6.2f) heights[(cz + dz) * w + (cx + dx)] -= 18f;
        }
        heights[cz * w + cx] = 118f; // 20m orphaned sharp pyramid peak right beside cut urban ring
        var wildIdx = 3 * w + 3; // far wilderness at (52, 52), > 200m from roads
        var wildBefore = heights[wildIdx];

        var json = """
        {
          "roads": [
            { "roadClass": "Local", "widthMeters": 8.0, "points": [[270,82,285],[450,82,285]] },
            { "roadClass": "Local", "widthMeters": 8.0, "points": [[270,82,435],[450,82,435]] },
            { "roadClass": "Local", "widthMeters": 8.0, "points": [[285,82,270],[285,82,450]] },
            { "roadClass": "Local", "widthMeters": 8.0, "points": [[435,82,270],[435,82,450]] }
          ],
          "buildings": [
            { "rect": [300, 305, 16, 12], "yaw": 0 }
          ]
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f));

        var k = cz * w + cx;
        var avg4 = 0.25f * (heights[k - 1] + heights[k + 1] + heights[k - w] + heights[k + w]);
        var peakLap = heights[k] - avg4;
        var maxSlope = MathF.Max(
            MathF.Max(MathF.Abs(heights[k] - heights[k - 1]), MathF.Abs(heights[k] - heights[k + 1])),
            MathF.Max(MathF.Abs(heights[k] - heights[k - w]), MathF.Abs(heights[k] - heights[k + w]))) / cell;

        Assert.True(peakLap <= 2.2f, $"Expected orphaned pyramid peak smoothed (lap <= 2.2m), got {peakLap:F2}m");
        Assert.True(maxSlope <= 0.42f, $"Expected pyramid flank slope relaxed <= 42%, got {maxSlope * 100f:F1}%");
        Assert.Equal(wildBefore, heights[wildIdx], 3);
    }

    [Fact]
    public void DenseCityGrid_KeepsTriangleDensityBytesAndBuildTimeStrictlyBoundedAndDeterministic()
    {
        const int w = 64, h = 64;
        const float cell = 12f;
        var heights = new float[w * h];
        // Rolling urban hillside with a steep western drop triggering continuous guardrails
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wx = (x + 0.5f) * cell;
            var wz = (z + 0.5f) * cell;
            var hill = wx < 180f ? (wx - 180f) * 0.22f : MathF.Sin(wx * 0.012f) * 2.2f + MathF.Cos(wz * 0.012f) * 1.8f;
            heights[z * w + x] = 50f + hill;
        }
        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);

        // Dense 7x7 urban street grid (~49 junctions, ~84 road blocks, ~6.7 km of roads) + acute diagonal fork
        var raw = new List<RoadPolyline>();
        var nextId = 800;
        for (var i = 0; i < 7; i++)
        {
            var coord = 140f + i * 80f;
            var cls = i == 3 ? RoadClass.Arterial : RoadClass.Local;
            var width = cls == RoadClass.Arterial ? 10.0f : 8.0f;
            raw.Add(new RoadPolyline { id = nextId++, roadClass = cls, widthMeters = width, pointsXZ = new() { new(140f, coord), new(620f, coord) }, profileY = new() });
            raw.Add(new RoadPolyline { id = nextId++, roadClass = cls, widthMeters = width, pointsXZ = new() { new(coord, 140f), new(coord, 620f) }, profileY = new() });
        }
        raw.Add(new RoadPolyline { id = nextId++, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(300f, 380f), new(380f, 300f) }, profileY = new() });

        var conditioned = RoadNetworkConditioner.Condition(raw, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 303, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };

        var sw = Stopwatch.StartNew();
        var zrmA = RoadMeshStreamBuilder.BuildBinary(scene, 380f, 380f, 450f, out var triCountA, out var juncCountA, out var roadCountA);
        sw.Stop();
        var zrmB = RoadMeshStreamBuilder.BuildBinary(scene, 380f, 380f, 450f, out var triCountB, out _, out _);

        var totalRoadMeters = 0f;
        foreach (var rd in conditioned)
            for (var k = 1; k < rd.pointsXZ.Count; k++)
                totalRoadMeters += Vector2.Distance(rd.pointsXZ[k - 1], rd.pointsXZ[k]);

        var trisPerMeter = triCountA / MathF.Max(1f, totalRoadMeters);
        Assert.True(juncCountA >= 40 && roadCountA >= 60, $"Expected dense city grid, got junc={juncCountA}, roads={roadCountA}");
        Assert.True(triCountA >= 8_000, $"Expected full detailed street mesh, got {triCountA} tris");
        Assert.True(trisPerMeter <= 10.0f, $"Triangle density regression: {trisPerMeter:F2} tris/m ({triCountA} tris over {totalRoadMeters:F0}m; limit <= 10.0 tris/m)");
        Assert.True(zrmA.Length <= 6_500_000, $"ZRM1 payload bloat: {zrmA.Length:N0} bytes for {totalRoadMeters:F0}m grid");
        Assert.True(sw.ElapsedMilliseconds <= 3_000, $"Road mesh build too slow: {sw.ElapsedMilliseconds} ms");
        Assert.Equal(triCountA, triCountB);
        Assert.True(zrmA.AsSpan().SequenceEqual(zrmB), "Expected bit-exact deterministic ZRM1 output across runs");
        for (var off = 16; off + 4 <= zrmA.Length; off += 4)
            Assert.True(float.IsFinite(BinaryPrimitives.ReadSingleLittleEndian(zrmA.AsSpan(off, 4))));
    }

    [Fact]
    public void RaisedUrbanBend_GradesVergeAndUsesDarkSteppedRetainingConcreteWithZeroPaleCliffs()
    {
        const int w = 36, h = 36;
        const float cell = 15f;
        var heights = new float[w * h];
        // Urban hillside sloping south (+Z) at ~11% across a 90-deg curved bend with an 8m connected corner segment
        // and a lower boulevard running south from the junction (mirroring seed-1 iter33-02 Road 29415 / raw#3913).
        for (var z = 0; z < h; z++)
        for (var x = 0; x < w; x++)
        {
            var wz = (z + 0.5f) * cell;
            heights[z * w + x] = 112f - (wz - 210f) * 0.125f;
        }
        var rawTerrain = new WorldTerrainSampler((float[])heights.Clone(), w, h, cell, 0f, 0f);

        var json = """
        {
          "roads": [
            { "roadClass": "Arterial", "widthMeters": 10.0, "points": [[243,105,260],[243,100,400]] },
            { "roadClass": "Town", "widthMeters": 7.0, "points": [[243,108,237],[243,105,260]] },
            { "roadClass": "Town", "widthMeters": 7.0, "points": [[235,108,237],[265,108,237]] },
            { "roadClass": "Town", "widthMeters": 7.0, "points": [[265,108,237],[273,108,237]] },
            { "roadClass": "Town", "widthMeters": 7.0, "points": [[273,108,245],[273,108,237],[273,112,207]] }
          ],
          "buildings": []
        }
        """;
        using var doc = JsonDocument.Parse(json);
        Assert.True(TerrainRoadLotGrader.GradeFromSceneJson(doc.RootElement, heights, w, h, cell, 0f, 0f));

        var terrain = new WorldTerrainSampler(heights, w, h, cell, 0f, 0f);
        // Verge immediately south of the raised bend rises above raw ungraded slope while keeping lower boulevard intact
        Assert.True(terrain.Sample(258f, 243f) > rawTerrain.Sample(258f, 243f) + 0.15f,
            $"Expected outer bend verge fill lift, raw={rawTerrain.Sample(258f, 243f):F2}, graded={terrain.Sample(258f, 243f):F2}");
        Assert.True(terrain.Sample(243f, 260f) < terrain.Sample(258f, 237f) - 1.2f,
            "Expected lower boulevard approach to remain cleanly below the upper bend");

        var conditioned = RoadNetworkConditioner.Condition(new List<RoadPolyline>
        {
            new() { id = 1, roadClass = RoadClass.Arterial, widthMeters = 10.0f, pointsXZ = new() { new(243, 260), new(243, 390) }, profileY = new() },
            new() { id = 2, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(243, 237), new(243, 260) }, profileY = new() },
            new() { id = 3, roadClass = RoadClass.Local, widthMeters = 7.0f, pointsXZ = new() { new(243, 237), new(265, 237), new(273, 237), new(273, 207) }, profileY = new() }
        }, terrain, new List<WorldSimBuildingMeta>());
        var scene = new LoadedWorldSimScene { Seed = 305, Terrain = terrain, Polylines = conditioned, RoadGrid = BuildGrid(conditioned), Buildings = new() };
        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, 260f, 240f, 120f, out var triCount, out _, out _);
        Assert.True(triCount > 200);

        CountExposedOuterConcreteFaces(zrm, triCount, terrain, 248f, 278f, 230f, 248f,
            out var paleFaces, out var darkFaces, out var maxExp, out var maxLum);
        Assert.Equal(0, paleFaces);
        Assert.True(darkFaces >= 4, $"Expected darker stepped retaining concrete faces around raised bend, got {darkFaces}");
        Assert.True(maxLum <= 0.36f, $"Expected dark retaining concrete luminance <= 0.36, got {maxLum:F2}");
        Assert.True(maxExp <= 0.72f, $"Expected graded bend outer exposure <= 0.72m, got {maxExp:F2}m");

        VerifySeed1BoulevardBendBudgetAndSpires();
    }

    private static void CountExposedOuterConcreteFaces(
        byte[] zrm, int triCount, WorldTerrainSampler terrain, float minX, float maxX, float minZ, float maxZ,
        out int paleFaces, out int darkFaces, out float maxExp, out float maxLum)
    {
        paleFaces = 0; darkFaces = 0; maxExp = 0f; maxLum = 0f;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            var ny = ReadF(zrm, off, 4); var nz = ReadF(zrm, off, 5);
            if (MathF.Abs(ny) >= 0.70f || nz <= 0.20f) continue;
            float r = ReadF(zrm, off, 6), g = ReadF(zrm, off, 7), b = ReadF(zrm, off, 8);
            if (b > r + 0.03f) continue; // skip galvanized steel guardrail beams
            var mx = (ReadF(zrm, off, 0) + ReadF(zrm, off, 9) + ReadF(zrm, off, 18)) / 3f;
            var mz = (ReadF(zrm, off, 2) + ReadF(zrm, off, 11) + ReadF(zrm, off, 20)) / 3f;
            if (mx < minX || mx > maxX || mz < minZ || mz > maxZ) continue;
            var yMin = MathF.Min(ReadF(zrm, off, 1), MathF.Min(ReadF(zrm, off, 10), ReadF(zrm, off, 19)));
            var yMax = MathF.Max(ReadF(zrm, off, 1), MathF.Max(ReadF(zrm, off, 10), ReadF(zrm, off, 19)));
            if (yMax - yMin <= 0.25f) continue;
            var exp = yMax - MathF.Max(yMin, terrain.Sample(mx, mz));
            if (exp <= 0.15f) continue;
            if (exp > maxExp) maxExp = exp;
            var lum = 0.30f * r + 0.59f * g + 0.11f * b;
            if (lum > maxLum) maxLum = lum;
            if (lum >= 0.38f) paleFaces++; else darkFaces++;
        }
    }

    private static void VerifySeed1BoulevardBendBudgetAndSpires()
    {
        var sceneDir = @"A:\ZomberaTemp\wb-par\viewer-current\seed-1\scene";
        var jsonPath = Path.Combine(sceneDir, "scene.json");
        var binPath = Path.Combine(sceneDir, "terrain.bin");
        if (!File.Exists(jsonPath) || !File.Exists(binPath)) return;

        var scene = WorldSimSceneLoader.Load(jsonPath, binPath);
        var bendZrm = RoadMeshStreamBuilder.BuildBinary(scene, 1575f, 10240f, 40f, out var bendTris, out _, out _);
        CountExposedOuterConcreteFaces(bendZrm, bendTris, scene.Terrain, 1560f, 1590f, 10234f, 10248f,
            out var paleFaces, out var darkFaces, out var maxExp, out var maxLum);
        Assert.Equal(0, paleFaces);
        Assert.True(darkFaces >= 8, $"Expected darker retaining faces on seed-1 Shot 02 boulevard bend, got {darkFaces}");
        Assert.True(maxLum <= 0.36f, $"Expected seed-1 Shot 02 retaining face lum <= 0.36, got {maxLum:F2}");
        Assert.True(maxExp <= 0.72f, $"Expected seed-1 Shot 02 max exposed face <= 0.72m, got {maxExp:F2}m");

        var fullZrm = RoadMeshStreamBuilder.BuildBinary(scene, 1583f, 10277f, 850f, out var fullTris, out _, out _);
        Assert.True(fullTris <= 270_000, $"Seed-1 850m RoadMesh tri budget exceeded: {fullTris:N0} > 270,000");
        Assert.True(fullZrm.Length <= 30 * 1024 * 1024, $"Seed-1 850m RoadMesh byte budget exceeded: {fullZrm.Length:N0} bytes");

        var t = scene.Terrain;
        var spireLap1 = t.Sample(2077.5f, 9757.5f) - 0.25f * (t.Sample(2062.5f, 9757.5f) + t.Sample(2092.5f, 9757.5f) + t.Sample(2077.5f, 9742.5f) + t.Sample(2077.5f, 9772.5f));
        var spireLap2 = t.Sample(2107.5f, 9637.5f) - 0.25f * (t.Sample(2092.5f, 9637.5f) + t.Sample(2122.5f, 9637.5f) + t.Sample(2107.5f, 9622.5f) + t.Sample(2107.5f, 9652.5f));
        Assert.True(MathF.Abs(spireLap1) <= 1.0f && MathF.Abs(spireLap2) <= 1.0f,
            $"Expected Pass 6 spire smoothing preserved (lap1={spireLap1:F2}m, lap2={spireLap2:F2}m)");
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
