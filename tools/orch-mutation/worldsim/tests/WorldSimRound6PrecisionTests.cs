using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace OrchMutation.WorldSim.Tests
{
    [TestFixture]
    public sealed class WorldSimRound6PrecisionTests
    {
        private static RoadPolyline MakeRoad(int id, RoadClass cls, float width, params Vector2[] pts) =>
            new() { id = id, roadClass = cls, widthMeters = width, pointsXZ = new List<Vector2>(pts), profileY = new List<float>() };

        private static float MaxStride(List<float> data, int offset, int stride)
        {
            var max = float.MinValue;
            for (var i = offset; i < data.Count; i += stride) max = MathF.Max(max, data[i]);
            return max;
        }

        [Test]
        public void AcuteForks_SnapDirFlipSelfSidewalkYExactSpanAndOutlineEdgeCases()
        {
            // 1. L154: angled snapDir converging with dirA produces circular-arc noseTip, BOTH forward and reversed snapDir give SAME tip,
            //    while zero-length snapDir falls back to parallel nextSt (Bezier tip)!
            var nose = new AcuteStationSpec
            {
                SelfPt = new Vector2(0f, 0f), OppPt = new Vector2(0f, 3.0f),
                SegDir = new Vector2(0.8f, 0.6f), YSelf = 20f, YOpp = 10f, SignedGap = 3.0f, OppRoadIdx = 1, OppIsRoad = true
            };
            var nextPar = new AcuteStationSpec
            {
                SelfPt = new Vector2(3.2f, 2.4f), OppPt = new Vector2(3.2f, 5.4f),
                SegDir = new Vector2(0.8f, 0.6f), YSelf = 20f, YOpp = 10f, SignedGap = 3.0f, OppRoadIdx = 1, OppIsRoad = true
            };
            var vFwdDir = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(
                nose, nextPar, true, true, new Vector2(0f, 3.0f), 10f, 10f, false, true, false, out var tipFwd, snapEdgeDir: new Vector2(0.8f, -0.6f));
            var vRevDir = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(
                nose, nextPar, true, true, new Vector2(0f, 3.0f), 10f, 10f, false, true, false, out var tipRev, snapEdgeDir: new Vector2(-0.8f, 0.6f));
            var vZeroDir = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(
                nose, nextPar, true, true, new Vector2(0f, 3.0f), 10f, 10f, false, true, false, out var tipZero, snapEdgeDir: Vector2.zero);
            Assert.That(tipFwd.x, Is.EqualTo(tipRev.x).Within(1e-3f));
            Assert.That(tipFwd.y, Is.EqualTo(tipRev.y).Within(1e-3f));
            Assert.That(tipFwd.y, Is.EqualTo(1.5f).Within(0.05f));
            Assert.That(MathF.Abs(tipZero.y - tipFwd.y), Is.GreaterThan(0.3f)); // parallel fallback tilts along (0.8, 0.6)!

            // 2. L127: YSelf=20 > YOpp=10 so MaxY verifies g.HasSidewalk ? CurbLipHeightM : 0.03f on side A!
            Assert.That(MaxStride(vFwdDir, 1, 9), Is.GreaterThan(20.10f));
            var vSelfNoSw = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(
                nose, nextPar, false, false, null, 0f, 0f, false, false, false, out _);
            Assert.That(MaxStride(vSelfNoSw, 1, 9), Is.EqualTo(20.03f).Within(1e-3f));

            // 3. L122: exact span boundaries 1.40f (emits), 6.90f (emits, kills 6.25-0.85), 7.10f (emits, kills >= 7.10)!
            var st140 = new AcuteStationSpec { SelfPt = Vector2.zero, OppPt = new Vector2(0, 1.40f), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 1.40f, OppRoadIdx = 1, OppIsRoad = true };
            var st710 = new AcuteStationSpec { SelfPt = Vector2.zero, OppPt = new Vector2(0, 7.10f), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 7.10f, OppRoadIdx = 1, OppIsRoad = true };
            var stNext = new AcuteStationSpec { SelfPt = new Vector2(4, 0), OppPt = new Vector2(4, 3), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 3, OppRoadIdx = 1, OppIsRoad = true };
            Assert.That(RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(st140, stNext, false, false, null, 0, 0, false, false, false, out _).Count, Is.GreaterThan(0));
            Assert.That(RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(st710, stNext, false, false, null, 0, 0, false, false, false, out _).Count, Is.GreaterThan(0));

            // 4. L163/166/167/169: opposing rays (dirA+dirB==0 -> bisFwd=dirA), sB < 0.70 ONLY (sA>=0.70), and sA > 16 ONLY!
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                Vector2.zero, Vector2.right, Vector2.up, new Vector2(0, 3), Vector2.left, Vector2.down, 3f,
                out var outOpp, out _, out var tipOpp);
            Assert.That(outOpp.Count, Is.EqualTo(11));
            Assert.That(tipOpp.x, Is.GreaterThan(0.8f)); // bisFwd fell back to dirA=(1,0)!

            // sA=3.0, sB=0.5 (< 0.70): pA=(0,0) dirA=(1,0), pB=(3, 0.5) dirB=(0,-1) -> apex (3,0), sA=3, sB=0.5!
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                Vector2.zero, Vector2.right, Vector2.up, new Vector2(3f, 0.5f), Vector2.down, Vector2.left, 3.04f,
                out var outLowSB, out _, out var tipLowSB);
            Assert.That(outLowSB.Count, Is.EqualTo(11));
            // Bezier fallback bisFwd=(1,-1).normalized -> tip moves in -Y from mid (1.5, 0.25)!
            Assert.That(tipLowSB.y, Is.LessThan(0.0f));

            // 5. L233: degenerate duplicate outline[0]==outline[1] uses (backCtr - outline[0]).normalized!
            var degOut = new List<Vector2> { new(10, 0), new(10, 0), new(12, 1.5f), new(10, 3) };
            var vDeg = RoadMeshStreamBuilder.MutationEmitSplitterIslandMesh(
                degOut, new List<float> { 0, 0.1f, 0.5f, 1f },
                degOut[0], new Vector2(10, 1.5f), Vector2.right, degOut[3], new Vector2(10, 1.5f), Vector2.right,
                10, 10, 10.15f, 10.15f, 3f);
            // inner[0] = (10,0) + (0,1)*0.28 = (10, 0.28)
            Assert.That(vDeg[6 * 9 + 9], Is.EqualTo(10f).Within(1e-3f));
            Assert.That(vDeg[6 * 9 + 11], Is.EqualTo(0.28f).Within(1e-3f));
        }

        [Test]
        public void AcuteForks_ScanExactThresholdsGoreTrimApexTinyRibbonAndBarWidth()
        {
            // 1. L273/274/276: exact TA=0.001, TB=0.999, i-1 vs i+1 HasAcute separation, c.AcuteFork alone, and i==1 clips[0].AcuteFork ignored!
            var left = new List<Vector2> { new(0, 0), new(2, 0), new(4, 0), new(6, 0), new(8, 0) };
            var right = new List<Vector2> { new(0, 4), new(2, 4), new(4, 4), new(6, 4), new(8, 4) };
            var sideL = new List<Vector2> { new(0, -1), new(2, -1), new(4, -1), new(6, -1), new(8, -1) };
            var sideR = new List<Vector2> { new(0, 5), new(2, 5), new(4, 5), new(6, 5), new(8, 5) };
            var yL = new[] { 10f, 11f, 12f, 13f, 14f };
            var yR = new[] { 20f, 21f, 22f, 23f, 24f };

            // Seg 2 has TA=0.001f (<=0.001 -> capStart!) with clips[1].HasAcute=true and clips[3].Emit=true (so i-1 != i+1!);
            // Seg 3 has TB=0.999f (>=0.999 -> capEnd!) with clips[4].HasAcute=true and clips[2].Emit=true!
            var exactClipsL = new[]
            {
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, AcuteFork = true }, // clips[0].AcuteFork ignored for i==1!
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, HasAcute = true },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, TA = 0.001f, TB = 0.5f, AcuteFork = true }, // c.AcuteFork alone!
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, TA = 0.5f, TB = 0.999f },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, HasAcute = true }
            };
            var exactClipsR = new[]
            {
                default,
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, CapAtA = true, TA = 0f, AcuteFork = false },
                default, default, default
            };
            Assert.That(RoadMeshStreamBuilder.MutationScanOpposingNose(
                left, right, sideL, sideR, yL, yR, exactClipsL, exactClipsR, new Vector2(2f, 2.2f), out var pA, out _, out _, out _), Is.True);
            Assert.That(pA.x, Is.EqualTo(2.002f).Within(0.01f));
            Assert.That(pA.y, Is.EqualTo(0f).Within(1e-3f));

            Assert.That(RoadMeshStreamBuilder.MutationScanOpposingNose(
                left, right, sideL, sideR, yL, yR, exactClipsL, exactClipsR, new Vector2(6f, 0.2f), out var pB, out _, out _, out _), Is.True);
            Assert.That(pB.x, Is.EqualTo(5.998f).Within(0.01f));

            // 2. L310 (firstPrim > 0), L347-348 (startAtNose exact linear trim f = 2.5 / 4.0 = 0.625, Y = 12.53),
            //    L373/375 (exact converging apex x = 4 + 4 * 0.52 / 0.70 = 6.971)!
            var trimRun = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(-4, -1.5f), OppPt = new Vector2(-4, 1.5f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = false },
                new() { SelfPt = new Vector2(0, -1.5f), OppPt = new Vector2(0, 1.5f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -0.8f), OppPt = new Vector2(4, 0.8f), OutN = Vector2.up, YSelf = 14, YOpp = 14, SignedGap = 1.6f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(8, -0.1f), OppPt = new Vector2(8, 0.1f), OutN = Vector2.up, YSelf = 18, YOpp = 18, SignedGap = 0.2f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(trimRun, true, false, new Vector2(2.5f, 0f), out var tv), Is.True);
            // First border vertex starts at x ~ 2.65 (noseTip 2.5 + 0.15m clearance), Y ~ 12.68!
            Assert.That(tv[0], Is.EqualTo(2.65f).Within(0.05f));
            Assert.That(tv[1], Is.EqualTo(12.68f).Within(0.08f));
            // Converging apex at 4 + 4*(0.52/0.70)=6.971 plus open-end cap 0.52*1.45=0.754 -> 7.735!
            Assert.That(MaxStride(tv, 0, 9), Is.EqualTo(7.735f).Within(0.08f));

            // 3. L436 tiny border skip (2 stations 0.05m apart -> sqrMag=0.0025 < 0.01 -> 0 quads emitted!)
            var tinyStep = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -1.6f), OppPt = new Vector2(0, 1.6f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 3.2f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(0.05f, -1.6f), OppPt = new Vector2(0.05f, 1.6f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 3.2f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(tinyStep, false, false, Vector2.zero, out var tinyV), Is.True);
            Assert.That(tinyV.Count, Is.EqualTo(0));

            // 4. L389 open-end closing boundary (prevHalf=1.20<=1.25 closes vs prevHalf=1.32>1.25 stays open)
            //    + L466/L483 narrow chevron span=1.72 (span*0.24=0.4128 < 0.42!) and exact bar perp width (0.21m)!
            var narrowChev = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -1.18f), OppPt = new Vector2(0, 1.18f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 2.36f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(8, -1.18f), OppPt = new Vector2(8, 1.18f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 2.36f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            // halfGore = 1.18 - 0.28 = 0.90 (<= 1.25 -> closes apex at x = 8 + 0.90*1.45 = 9.305!), chevron at x=1.35 has span ~ 1.72 (< 1.75 -> span*0.24 < 0.42!)
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(narrowChev, false, false, Vector2.zero, out var ncv), Is.True);
            Assert.That(MaxStride(ncv, 0, 9), Is.EqualTo(9.305f).Within(0.15f));
            Assert.That(ncv.Count / 54, Is.GreaterThanOrEqualTo(6));
            // Check bar quad thickness (distance between vertex 0 aL and vertex 1 aR in chevron bar quad 4 = 2 * 0.105 = 0.21m!)
            var qBar = 4 * 54;
            var barW = Vector2.Distance(new Vector2(ncv[qBar], ncv[qBar + 2]), new Vector2(ncv[qBar + 9], ncv[qBar + 11]));
            Assert.That(barW, Is.EqualTo(0.21f).Within(0.01f));

            // 5. L45 & L67: ResolveRoadAcuteForkSides with 1-arm junction + two acute right-side arms picking best dot!
            var forks = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                new Vector2(0, 0), new Vector2(20, 0),
                new[] { new Vector2(0.80f, -0.60f), new Vector2(0.92f, -0.39f), new Vector2(0.85f, 0.527f) },
                Array.Empty<Vector2>());
            Assert.That(forks.LeftStart, Is.EqualTo(12));  // partner index 2 -> id 12
            Assert.That(forks.RightStart, Is.EqualTo(11)); // partner index 1 (dot=0.92 > 0.80) -> id 11
            var noneFork = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                new Vector2(0, 0), new Vector2(20, 0), Array.Empty<Vector2>(), Array.Empty<Vector2>());
            Assert.That(noneFork.LeftStart, Is.EqualTo(-1));
            Assert.That(noneFork.RightStart, Is.EqualTo(-1));
        }

        [Test]
        public void GradingAndSpire_ClassPriorityExactBoundsSelfLoopsGridNeighborsAndNegativeSpire()
        {
            // 1. L57 (Arterial beats Local), L40 (sub-0.3m tiny segment skipped), L74 (t outside [-0.02..1.02] kept even when dist < lim!), L83 (tail < 2.2m dropped)!
            var art = MakeRoad(1, RoadClass.Arterial, 6f, new(20, 0), new(20.2f, 0), new(40, 0));
            var locDup = MakeRoad(2, RoadClass.Local, 6f, new(20, 1f), new(40, 1f));
            var locBefore = MakeRoad(3, RoadClass.Local, 6f, new(6, 1f), new(12.0f, 1f));   // mid x=9, dist=11 > lim=5.16 -> KEPT!
            var locAfter = MakeRoad(4, RoadClass.Local, 6f, new(48.0f, 1f), new(54, 1f));   // mid x=51, dist=11 > lim=5.16 -> KEPT!
            var locTinyTail = MakeRoad(5, RoadClass.Local, 6f, new(20, 1f), new(41.5f, 1f)); // tail 1.5m < 2.2m -> DROPPED!
            var dedup = RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { locDup, art, locBefore, locAfter, locTinyTail });
            Assert.That(dedup.Count, Is.EqualTo(3));
            Assert.That(dedup[0].roadClass, Is.EqualTo(RoadClass.Arterial));

            // 2. L150 exact +/-0.005 boundary on both t and u!
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new(0, 0), new(200, 0), new(-1, -100), new(-1, 100), out _, out _, out _), Is.True);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new(0, 0), new(200, 0), new(201, -100), new(201, 100), out _, out _, out _), Is.True);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new(0, 0), new(200, 0), new(100, 1), new(100, 201), out _, out _, out _), Is.True);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new(0, 0), new(200, 0), new(100, -201), new(100, -1), out _, out _, out _), Is.True);

            // 3. L182/L193/L202/L203/L223: 1-pt fallback, self-loop maxExt=25 (dropped) vs maxExt=27 (kept), exact local detour len<=45 & dist<=14!
            var onePtA = MakeRoad(10, RoadClass.Local, 6f, new Vector2(0, 0));
            var onePtB = MakeRoad(11, RoadClass.Local, 6f, new Vector2(5, 5));
            Assert.That(RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(new List<RoadPolyline> { onePtA, onePtB }, null).Count, Is.EqualTo(2));

            // Self-loop len ~ 52m (in [35..62)): small maxExt=18 dropped, large maxExt=27 kept!
            var loopSmall = MakeRoad(12, RoadClass.Local, 6f, new(0, 0), new(18, 0), new(18, 8), new(0, 8), new(0, 0)); // len=52, maxExt=sqrt(388)=19.7<26 -> dropped!
            var loopWide = MakeRoad(13, RoadClass.Local, 6f, new(100, 0), new(126.5f, 0), new(126.5f, 1), new(100, 0)); // len=54, maxExt=26.52>=26 -> kept!
            var keptL = RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(new List<RoadPolyline> { onePtA, loopSmall, loopWide }, null);
            Assert.That(keptL.Count, Is.EqualTo(1));
            Assert.That(keptL[0].id, Is.EqualTo(13));

            // 4. L326/L335/L336: building at grid cell boundary (31,31) with road at (33,33), exact penX==0 untouched, and exact center (lx=0,lz=0) pushed +X/+Z!
            var bEdge = new WorldSimBuildingMeta { X = 31f, Z = 31f, Width = 4f, Depth = 4f, YawRad = 0f };
            // hw=3 -> clear = 2 + 1.86 + 1.40 = 5.26m! Point at (33, 33) is in cell (1,1) while building is in cell (0,0) -> MUST nudge!
            var rCell = MakeRoad(20, RoadClass.Local, 6f, new(33, 33), new(50, 33));
            // Exact building center (31, 31) with Width=4 < Depth=8 (penX=5.26 < penZ=7.26 -> pushes +X to 36.26!)
            var bTall = new WorldSimBuildingMeta { X = 80f, Z = 80f, Width = 4f, Depth = 8f, YawRad = 0f };
            var rCtrX = MakeRoad(21, RoadClass.Local, 6f, new(80f, 80f), new(100f, 80f));
            var bWide = new WorldSimBuildingMeta { X = 120f, Z = 80f, Width = 8f, Depth = 4f, YawRad = 0f };
            var rCtrZ = MakeRoad(22, RoadClass.Local, 6f, new(120f, 80f), new(120f, 100f));
            RoadNetworkConditioner.MutationPushClearOfBuildings(new List<RoadPolyline> { rCell, rCtrX, rCtrZ }, new List<WorldSimBuildingMeta> { bEdge, bTall, bWide });
            Assert.That(rCell.pointsXZ[0].x, Is.EqualTo(33.0f).Within(1e-3f)); // penX == penZ pushes Z, not X (kills penX <= penZ!)
            Assert.That(rCell.pointsXZ[0].y, Is.GreaterThan(36.0f));
            Assert.That(rCtrX.pointsXZ[0].x, Is.GreaterThan(85.0f));
            Assert.That(rCtrZ.pointsXZ[0].y, Is.GreaterThan(85.0f));

            // 5. L351 & L390: shared hub averaging (pts[0] + pts[^1]) and backward slope clamp down to y[0]!
            const int gw = 20, gh = 12;
            var hGrid = new float[gw * gh];
            Array.Fill(hGrid, 10f);
            for (var x = 0; x < 6; x++) for (var z = 0; z < gh; z++) hGrid[z * gw + x] = 18f; // cliff at x=6 (world 12)
            var terr = new WorldTerrainSampler(hGrid, gw, gh, 2f, 0f, 0f);
            var steep = MakeRoad(30, RoadClass.Local, 6f, new(9.5f, 10), new(10, 10), new(12, 10));
            RoadNetworkConditioner.MutationSolveTerrainConformingGrades(new List<RoadPolyline> { steep }, terr);
            Assert.That(steep.profileY[0], Is.LessThan(18.0f)); // backward pass clamped y[0] down to ~17.91!

            // 6. SpireSmoothing: non-square grid (20x12), invalid buildings JSON (L51/L55), negative heights spire & pit (L98/155-171)!
            using var badB1 = JsonDocument.Parse(@"{""buildings"":""oops""}");
            Assert.That(TerrainRoadLotGrader.MutationBuildLockedRoadAndPadMask(badB1.RootElement, new float[gw * gh], gw, gh, 2f, 0f, 0f)[0], Is.False);
            using var badB2 = JsonDocument.Parse(@"{""buildings"":[{""rect"":""oops""}]}");
            Assert.That(TerrainRoadLotGrader.MutationBuildLockedRoadAndPadMask(badB2.RootElement, new float[gw * gh], gw, gh, 2f, 0f, 0f)[0], Is.False);

            var negH = new float[gw * gh];
            Array.Fill(negH, -10f);
            var negRaw = (float[])negH.Clone();
            negH[6 * gw + 10] = -4f;  // +6m graded spire on negative baseline!
            negH[6 * gw + 14] = -16f; // -6m graded pit on negative baseline!
            var rwZero = new float[gw * gh];
            var uwOne = new float[gw * gh];
            Array.Fill(uwOne, 1f);
            using var emptyDoc = JsonDocument.Parse("{}");
            TerrainRoadLotGrader.MutationSmoothGradedBoundaryAndSpires(emptyDoc.RootElement, negH, negRaw, rwZero, uwOne, gw, gh, 2f, 0f, 0f);
            Assert.That(negH[6 * gw + 10], Is.LessThan(-7.5f));
            Assert.That(negH[6 * gw + 14], Is.GreaterThan(-12.5f));
        }
    }
}
