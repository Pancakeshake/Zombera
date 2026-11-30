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
    public sealed class WorldSimRound7PrecisionTests
    {
        private static RoadPolyline MakeRoad(int id, RoadClass cls, float width, params Vector2[] pts) =>
            new() { id = id, roadClass = cls, widthMeters = width, pointsXZ = new List<Vector2>(pts), profileY = new List<float>() };

        [Test]
        public void AcuteForks_Round7PrecisionKills()
        {
            // 1. L203-204: AppendNoseCircularArc with NON-ZERO center (10, -5) kills tA.y + center.y & tB.x + center.x!
            var nzArc = new List<Vector2>(); var nzU = new List<float>();
            var ctr = new Vector2(10f, -5f);
            RoadMeshStreamBuilder.MutationAppendNoseCircularArc(
                nzArc, nzU, ctr, ctr + new Vector2(0f, -1f), ctr + new Vector2(0f, 1f), Vector2.right, 1f, 4);
            Assert.That(nzArc[1].x, Is.EqualTo(11f).Within(1e-3f));
            Assert.That(nzArc[1].y, Is.EqualTo(-5f).Within(1e-3f));

            // 2. L227: span=3.0 (span*span*0.35 = 3.15 vs span/span*0.35 = 0.35) with (backCtr-backProj)^2 = 1.0 -> KEPT as backCtr!
            var out3 = new List<Vector2> { new(0, 0), new(1.5f, 1.5f), new(0, 3) };
            var vSpan3 = RoadMeshStreamBuilder.MutationEmitSplitterIslandMesh(
                out3, new List<float> { 0, 0.5f, 1 },
                new Vector2(0, 0), new Vector2(1f, 0.5f), Vector2.right,
                new Vector2(0, 3), new Vector2(1f, 2.5f), Vector2.right, 10, 10, 10.15f, 10.15f, 3f);
            Assert.That(vSpan3[12 * 9 + 0], Is.EqualTo(1.0f).Within(1e-3f));

            // 3. L148: oppG!=null (BaseSwSpan=0 -> swOpp=0.28) vs oppG==null (swOpp=0.28+1.5=1.78) changes sideB & backCtr!
            var nOpp = new AcuteStationSpec { SelfPt = new(0, 0), OppPt = new(0, 3), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 3, OppRoadIdx = 1, OppIsRoad = true };
            var nNext = new AcuteStationSpec { SelfPt = new(4, 0), OppPt = new(4, 3), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 3, OppRoadIdx = 1, OppIsRoad = true };
            var vWithOppG = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nOpp, nNext, true, true, new Vector2(0, 20), 10, 10, false, false, true, out _); // oppSuppressed=true -> no snap, oppG!=null!
            var vNoOppG = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nOpp, nNext, true, true, null, 0, 0, false, false, false, out _); // oppG==null!
            // With oppG (BaseSwSpan=0): sideB = 3 - 0.28 = 2.72 -> backCtr.y = 0.5*(0.28+2.72) = 1.50; without oppG: sideB = 3 - 1.44 = 1.56 -> backCtr.y = 0.92!
            Assert.That(vWithOppG[12 * 9 + 2], Is.EqualTo(1.50f).Within(0.02f));
            Assert.That(vNoOppG[12 * 9 + 2], Is.EqualTo(0.92f).Within(0.02f));

            // 4. L166-169: exact sA==0.70, sB==0.70, sA==16.0, and non-unit w=(3,6) with oblique dirs!
            // pA=(0,0) dirA=(1,0), pB=(0.70, 2.0) dirB=(0,-1) -> apex (0.70,0), sA=0.70, sB=2.0 -> circular arc (9 pts)!
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                Vector2.zero, Vector2.right, Vector2.up, new Vector2(0.70f, 2.0f), Vector2.down, Vector2.left, 2.12f,
                out var oSA70, out _, out _);
            Assert.That(oSA70.Count, Is.EqualTo(10)); // pA + 8 arc + pB (tA skipped because dTan=0.58 -> pA..tA=0.12<=0.18, tB..pB=1.42>0.18)!
            // Mirror sA=2.0, sB=0.70 exact
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                Vector2.zero, Vector2.right, Vector2.up, new Vector2(2.0f, 0.70f), Vector2.down, Vector2.left, 2.12f,
                out var oSB70, out _, out _);
            Assert.That(oSB70.Count, Is.EqualTo(10));
            // sA=16.0 exact (pA=(0,0) dirA=(1,0), pB=(16, 4) dirB=(0,-1) -> apex (16,0), sA=16, sB=4 -> circular arc, 11 pts with tA & tB, tip.x > 13)!
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                Vector2.zero, Vector2.right, Vector2.up, new Vector2(16f, 4f), Vector2.down, Vector2.left, 4f,
                out _, out _, out var tip16);
            Assert.That(tip16.x, Is.GreaterThan(13f));

            // 5. L382 (OutN != across/w), L347 (tipDist hits k=2 with acc=2.0 != 0), L455 (2-station segLen<0.05), L483 (bar end bR..bL width), L389 (prevHalf=1.25 exact), L310 (maxGap=1.01 exact)!
            var acc2Run = new List<AcuteStationSpec>
            {
                new() { SelfPt = new(0, -1.53f), OppPt = new(0, 1.53f), OutN = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 3.06f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new(2, -1.53f), OppPt = new(2, 1.53f), OutN = Vector2.right, YSelf = 12, YOpp = 12, SignedGap = 3.06f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new(6, -1.53f), OppPt = new(6, 1.53f), OutN = Vector2.right, YSelf = 16, YOpp = 16, SignedGap = 3.06f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            // noseTip at (3.85, 0) -> tipDist=4.0 hits k=2 (acc=2.0, step=4.0, f=(4-2)/4=0.5 -> starts at x=4.0, Y=14.03; prevHalf=1.53-0.28=1.25 exact -> closes apex!)
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(acc2Run, true, false, new Vector2(3.85f, 0f), out var av), Is.True);
            Assert.That(av[0], Is.EqualTo(4.0f).Within(0.08f));
            Assert.That(av[1], Is.EqualTo(14.03f).Within(0.08f));
            // Verify across/w = (0,1) was used (NOT OutN=(1,0)): first ribbon Y/Z lies near z = -1.25 (NOT z=0)!
            Assert.That(MathF.Abs(av[2]), Is.GreaterThan(1.0f));
            // Verify prevHalf == 1.25 exact closed the apex beyond x=6.0 (to ~7.81)!
            var maxAX = float.MinValue;
            for (var i = 0; i < av.Count; i += 9) maxAX = MathF.Max(maxAX, av[i]);
            Assert.That(maxAX, Is.GreaterThan(7.5f));
            // Verify chevron bar bR (v2, +18) to bL (v5, +45) exact width 0.21m (kills L483 p1+/-perp!)
            var qb = 4 * 54;
            var endW = Vector2.Distance(new Vector2(av[qb + 18], av[qb + 20]), new Vector2(av[qb + 45], av[qb + 47]));
            Assert.That(endW, Is.EqualTo(0.21f).Within(0.01f));

            // L455: 2-station wide gore with segLen=0.02 < 0.05 (prevHalf=1.72 > 1.25 -> stays 2 pts, segLen < 0.05 skipped!)
            var tiny2 = new List<AcuteStationSpec>
            {
                new() { SelfPt = new(0, -2f), OppPt = new(0, 2f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 4f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new(0.02f, -2f), OppPt = new(0.02f, 2f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 4f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(tiny2, false, false, Vector2.zero, out var t2v), Is.True);
            Assert.That(t2v.Count, Is.EqualTo(0));

            // L310: exact maxGap == 1.01f (0.56 + 0.45) returns true!
            var gap101 = new List<AcuteStationSpec>
            {
                new() { SelfPt = new(0, -0.505f), OppPt = new(0, 0.505f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 1.01f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new(4, -0.505f), OppPt = new(4, 0.505f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 1.01f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(gap101, false, false, Vector2.zero, out _), Is.True);

            // 6. L422-423: LerpAcuteStation exact SignedGap & AbsDot!
            var lerped = RoadMeshStreamBuilder.MutationLerpAcuteStation(
                new AcuteStationSpec { SelfPt = Vector2.zero, OppPt = Vector2.up, OutN = Vector2.up, SegDir = Vector2.right, SignedGap = 2f, AbsDot = 0.6f, OppIsRoad = true, IsPrimaryTaper = false },
                new AcuteStationSpec { SelfPt = Vector2.right, OppPt = new(1, 2), OutN = Vector2.up, SegDir = Vector2.right, SignedGap = 6f, AbsDot = 1.0f, OppIsRoad = true, IsPrimaryTaper = true },
                0.25f);
            Assert.That(lerped.SignedGap, Is.EqualTo(3.0f).Within(1e-4f));
            Assert.That(lerped.AbsDot, Is.EqualTo(0.7f).Within(1e-4f));

            // 7. L45 & L67: 2-arm junction (Arms.Count==2) finds partner; left-side partner with higher dot does NOT steal RightStart; straight-ahead (dot(lat,right)==0) goes Left!
            var twoArm = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                Vector2.zero, new Vector2(20, 0), new[] { new Vector2(0.8f, -0.6f) }, Array.Empty<Vector2>());
            Assert.That(twoArm.RightStart, Is.EqualTo(10));
            var lrArm = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                Vector2.zero, new Vector2(20, 0), new[] { new Vector2(0.8f, -0.6f), new Vector2(0.95f, 0.312f) }, Array.Empty<Vector2>());
            Assert.That(lrArm.LeftStart, Is.EqualTo(11));
            Assert.That(lrArm.RightStart, Is.EqualTo(10));
            var straightArm = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                Vector2.zero, new Vector2(20, 0), new[] { new Vector2(1f, 0f) }, Array.Empty<Vector2>());
            Assert.That(straightArm.RightStart, Is.EqualTo(-1));
            Assert.That(straightArm.LeftStart, Is.EqualTo(-1));
        }

        [Test]
        public void GradingAndSpire_Round7PrecisionKills()
        {
            // 1. L54 (all roads < 2.2m fallback returns original), L90 (60m highway indexed across 3 cells), L71 (dot=0.78 exact dropped), L83 (run==2.2m kept)!
            var tinyA = MakeRoad(1, RoadClass.Local, 6f, new(0, 0), new(1f, 0));
            var tinyB = MakeRoad(2, RoadClass.Local, 6f, new(0, 10), new(1f, 10));
            Assert.That(RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { tinyA, tinyB }).Count, Is.EqualTo(2));

            var longHw = MakeRoad(3, RoadClass.Highway, 10f, new(0, 0), new(60, 0));
            var midCellDup = MakeRoad(4, RoadClass.Local, 6f, new(26, 1f), new(34, 1f)); // cell x=1 (only indexed if steps >= 3 on L90!)
            var dot78Dup = MakeRoad(5, RoadClass.Local, 6f, new(10, 1f), new(10 + 10 * 0.78f, 1f + 10 * MathF.Sqrt(1f - 0.78f * 0.78f))); // dot=0.78 exact -> dropped!
            var tail22 = MakeRoad(6, RoadClass.Local, 6f, new(0, 1f), new(69.5f, 1f)); // clear tail beyond 66.88 is ~2.6m >= 2.2m -> kept!
            var dOut = RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { longHw, midCellDup, dot78Dup, tail22 });
            Assert.That(dOut.Count, Is.EqualTo(2)); // longHw + tail22's surviving tail!

            // 2. L133-134 exact 1.20m (16f * (1.20f/16f) = 1.20f exact -> sqrMag == 1.44f -> NOT < 1.44f -> splits BOTH -> 4 roads!)
            var rEqA = MakeRoad(10, RoadClass.Local, 6f, new(0, 0), new(16, 0));
            var rEqB = MakeRoad(11, RoadClass.Local, 6f, new(1.20f, -10), new(1.20f, 10));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { rEqA, rEqB }).Count, Is.EqualTo(4));
            var rEqC = MakeRoad(12, RoadClass.Local, 6f, new(-2.4f, 0), new(0, 0));
            var rEqD = MakeRoad(13, RoadClass.Local, 6f, new(-1.20f, -10), new(-1.20f, 10));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { rEqC, rEqD }).Count, Is.EqualTo(4));

            // 3. L182/L218/L219/L223/L231: 2-pt road kept, exact 2.20m endpoint dist kept, reversed non-zero edge pruned, exact len=45 & dist=14 pruned!
            var r2pt = MakeRoad(20, RoadClass.Arterial, 8f, new(50, 50), new(90, 50));
            var r1pt = MakeRoad(21, RoadClass.Local, 6f, new Vector2(0, 0));
            var rRevNz = MakeRoad(22, RoadClass.Local, 6f, new(90, 50), new(70, 51f), new(50, 50)); // reversed non-zero -> pruned!
            var rDist220 = MakeRoad(23, RoadClass.Local, 6f, new(52.20f, 50), new(70, 51f), new(90, 50)); // (a-m.A)^2 == 4.84 exact -> kept!
            Assert.That(RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(new List<RoadPolyline> { r2pt, r1pt, rRevNz, rDist220 }, null).Count, Is.EqualTo(2));

            var base36 = MakeRoad(24, RoadClass.Arterial, 8f, new(0, 0), new(18, 0), new(36, 0));
            var det45 = MakeRoad(25, RoadClass.Local, 6f, new(0, 0), new(18, 13.5f), new(36, 0)); // len = 2*22.5 = 45.0 exact -> pruned!
            var base20 = MakeRoad(26, RoadClass.Arterial, 8f, new(200, 0), new(210, 0), new(220, 0));
            var det14 = MakeRoad(27, RoadClass.Local, 6f, new(200, 0), new(210, 14.0f), new(220, 0)); // maxDist = 14.0 exact -> pruned!
            Assert.That(RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(new List<RoadPolyline> { base36, det45, base20, det14 }, null).Count, Is.EqualTo(2));

            // 4. L245 exact minDist boundary (sqrMag == min2 -> KEPT!) & L335 exact penX==0 / penZ==0 untouched!
            var eqV = MakeRoad(30, RoadClass.Local, 6f, new(0, 0), new(1, 0), new(2, 0));
            RoadNetworkConditioner.MutationDeduplicateShortVertices(new List<RoadPolyline> { eqV }, 1.0f);
            Assert.That(eqV.pointsXZ.Count, Is.EqualTo(3));

            var bZero = new WorldSimBuildingMeta { X = 0f, Z = 0f, Width = 4f, Depth = 4f, YawRad = 0f }; // hw=3 -> clear = 5.26f
            var rPen0X = MakeRoad(31, RoadClass.Local, 6f, new(5.26f, 0), new(20, 0));
            var rPen0Z = MakeRoad(32, RoadClass.Local, 6f, new(0, 5.26f), new(0, 20));
            RoadNetworkConditioner.MutationPushClearOfBuildings(new List<RoadPolyline> { rPen0X, rPen0Z }, new List<WorldSimBuildingMeta> { bZero });
            Assert.That(rPen0X.pointsXZ[0].x, Is.EqualTo(5.26f).Within(1e-4f));
            Assert.That(rPen0Z.pointsXZ[0].y, Is.EqualTo(5.26f).Within(1e-4f));

            // 5. L351: shared hub averages Road A start (pts[0] at ty=10.0) + Road B end (pts[^1] at ty=10.6) -> ~10.38!
            const int w = 16, h = 16;
            var hh = new float[w * h];
            for (var z = 0; z < h; z++) for (var x = 0; x < w; x++) hh[z * w + x] = x < 8 ? 10.0f : 10.6f; // jump at world x = 4.0 (cell=0.5)
            var terr = new WorldTerrainSampler(hh, w, h, 0.5f, 0f, 0f);
            // (3.9, 4) & (4.1, 4) are 0.2m apart -> same hub bucket, different raw terrain samples (10.0 vs 10.6)!
            var rHubA = MakeRoad(40, RoadClass.Local, 6f, new(3.9f, 4), new(1, 4));
            var rHubB = MakeRoad(41, RoadClass.Local, 6f, new(7, 4), new(4.1f, 4));
            RoadNetworkConditioner.MutationSolveTerrainConformingGrades(new List<RoadPolyline> { rHubA, rHubB }, terr);
            Assert.That(rHubA.profileY[0], Is.GreaterThan(10.18f));
            Assert.That(rHubB.profileY[^1], Is.LessThan(10.58f));

            // 6. SpireSmoothing L68 (non-zero ox=100, interior cell NOT over-locked) & L98 (negative rawHeights ungraded stays hd=127)!
            using var bDoc = JsonDocument.Parse(@"{""buildings"":[{""rect"":[108,8,4,4]}]}");
            var spM = TerrainRoadLotGrader.MutationBuildLockedRoadAndPadMask(bDoc.RootElement, new float[w * h], w, h, 2f, 100f, 0f);
            Assert.That(spM[4 * w + 4], Is.True);
            Assert.That(spM[4 * w + 10], Is.False); // kills (cx+rad-ox)*cell over-locking right half!

            var negSame = new float[w * h];
            Array.Fill(negSame, -10f);
            var hdNeg = TerrainRoadLotGrader.MutationBuildGradedHaloDistance(negSame, (float[])negSame.Clone(), new float[w * h], w, h);
            Assert.That(hdNeg[5 * w + 5], Is.EqualTo((sbyte)-1)); // kills heights[k] + rawHeights[k] on L98!
        }

        [Test]
        public void Round8_FinalSurgicalKillsAcrossAllThreeWorldSimFiles()
        {
            // 1. AcuteForks L23 (partner==0), L90/L100 (non-zero e.A, p.y+8 vs p.y-8), L117 (non-zero pA flip), L126 (selfBaseSwSpan), L146 (rawDirB==0), L166-167 (|denom|=0.08<=0.12 fallback!), L276 (i==1 clips[0].AcuteFork ignored), L294 (zero-len snap seg), L389 (prevHalf==0.05)!
            var trimSegs = new[] { (0, new Vector2(10f, 20f), new Vector2(20f, 20f), 3.0f) };
            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(15f, 16f), 5f, 40f, 0, -1, trimSegs), Is.True);
            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(15f, 16f), 35f, 40f, -1, 0, trimSegs), Is.True);

            var nNz = new AcuteStationSpec { SelfPt = new(10, 10), OppPt = new(10, 14), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 4, OppRoadIdx = -1, OppIsRoad = true };
            var nextBack = new AcuteStationSpec { SelfPt = new(6, 10), OppPt = new(10, 14), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 4, OppRoadIdx = -1, OppIsRoad = true };
            // nextBack.SelfPt - pA = (-4, 0) flips dirA to (-1,0) -> tip.x < 10; nextBack.OppPt == nNz.OppPt exercises rawDirB==0 -> falls back to dirA=(-1,0)!
            var vNz = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nNz, nextBack, true, true, null, 0, 0, false, false, false, out var tipNz, selfBaseSwSpan: 1.0f);
            Assert.That(tipNz.x, Is.LessThan(9.0f));
            // selfBaseSwSpan=1.0 -> sideA = 10 + 1.28 = 11.28, sideB = 14 - 1.78 = 12.22 -> backCtr.y = 11.75 (if CurbWidthM - 1.0 -> 10.75!)
            Assert.That(vNz[12 * 9 + 2], Is.EqualTo(11.75f).Within(0.05f));

            // Small |denom| = 0.08 <= 0.12: if |denom|>0.12 check removed, sA=10.0 triggers circular arc (tip.x ~ 8.8), whereas real code uses Bezier fallback (tip.x ~ 0.63)!
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                Vector2.zero, Vector2.right, Vector2.up, new Vector2(0f, 0.8f), new Vector2(0.9968f, -0.08f).normalized, new Vector2(-0.08f, -0.9968f).normalized, 0.8f,
                out _, out _, out var tipSmallDen);
            Assert.That(tipSmallDen.x, Is.LessThan(1.5f));

            // L276 i==1 with clips[0].AcuteFork=true ignored (loses to closer fork on right) + L294 zero-length edge -> bestDir==zero!
            var lDeg = new List<Vector2> { new(0, 0), new(2, 0), new(2, 0) };
            var rDeg = new List<Vector2> { new(0, 3), new(2, 3), new(4, 3) };
            var sL = new List<Vector2> { new(0, -1), new(2, -1), new(2, -1) };
            var sR = new List<Vector2> { new(0, 4), new(2, 4), new(4, 4) };
            var y3 = new[] { 10f, 11f, 12f };
            var cL0 = new[]
            {
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, AcuteFork = true },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, CapAtA = true, TA = 0f, AcuteFork = false }, // i==1: clips[0].AcuteFork MUST NOT apply -> penalty=9!
                default
            };
            var cR0 = new[]
            {
                default,
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, CapAtA = true, TA = 0f, AcuteFork = true }, // at (0,3) with penalty=0 -> beats (0,0) penalty=9 at query (0,1)!
                default
            };
            Assert.That(RoadMeshStreamBuilder.MutationScanOpposingNose(lDeg, rDeg, sL, sR, y3, y3, cL0, cR0, new Vector2(0, 1f), out var pRWin, out _, out _, out _), Is.True);
            Assert.That(pRWin.y, Is.EqualTo(3f).Within(1e-3f));
            var cLZero = new[] { default, default, new RoadMeshStreamBuilder.SideClipSpec { Emit = true, CapAtA = true, TA = 0f, AcuteFork = true } };
            Assert.That(RoadMeshStreamBuilder.MutationScanOpposingNose(lDeg, rDeg, sL, sR, y3, y3, cLZero, new RoadMeshStreamBuilder.SideClipSpec[3], new Vector2(2f, 0f), out _, out _, out var zeroDir, out _), Is.True);
            Assert.That(zeroDir, Is.EqualTo(Vector2.zero));

            // L389 prevHalf = 0.329-0.28 = 0.049 (<= 0.05 && > 0.04) does NOT append closing apex beyond x=4!
            var end05 = new List<AcuteStationSpec>
            {
                new() { SelfPt = new(0, -1.5f), OppPt = new(0, 1.5f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new(4, -0.329f), OppPt = new(4, 0.329f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 0.658f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(end05, false, false, Vector2.zero, out var vEnd05), Is.True);
            var max05 = float.MinValue;
            for (var i = 0; i < vEnd05.Count; i += 9) max05 = MathF.Max(max05, vEnd05[i]);
            Assert.That(max05, Is.LessThan(4.15f));

            // 2. Grading: L134 exact 1.20m on pj[0] & pj[^1], L182 exact id==20 kept, L218 exact 2.20m on a&b, L242 1-pt road kept at count 1, L48 2-pt road emitted, L351 shared hub exact!
            var pJ0A = MakeRoad(1, RoadClass.Local, 6f, new(1.20f, -10), new(1.20f, 10));
            var pJ0B = MakeRoad(2, RoadClass.Local, 6f, new(0, 0), new(16, 0));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { pJ0A, pJ0B }).Count, Is.EqualTo(4));
            var pJ1A = MakeRoad(3, RoadClass.Local, 6f, new(-1.20f, -10), new(-1.20f, 10));
            var pJ1B = MakeRoad(4, RoadClass.Local, 6f, new(-2.4f, 0), new(0, 0));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { pJ1A, pJ1B }).Count, Is.EqualTo(4));

            var keep2 = MakeRoad(20, RoadClass.Arterial, 8f, new(0, 0), new(40, 0));
            var drop1 = MakeRoad(21, RoadClass.Local, 6f, new Vector2(0, 0));
            var bDist22 = MakeRoad(22, RoadClass.Local, 6f, new(0, 0), new(20, 1f), new(42.2f, 0)); // (b - m.B)^2 == 4.84 exact -> kept!
            var aDist22 = MakeRoad(23, RoadClass.Local, 6f, new(2.2f, 0), new(20, 1f), new(40, 0)); // (a - m.A)^2 == 4.84 exact -> kept!
            var dedL = RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(new List<RoadPolyline> { keep2, drop1, bDist22, aDist22 }, null);
            Assert.That(dedL.Exists(r => r.id == 20), Is.True);
            Assert.That(dedL.Exists(r => r.id == 21), Is.False);
            Assert.That(dedL.Count, Is.EqualTo(3));

            var onePtDed = MakeRoad(30, RoadClass.Local, 6f, new Vector2(5, 5));
            RoadNetworkConditioner.MutationDeduplicateShortVertices(new List<RoadPolyline> { onePtDed }, 1f);
            Assert.That(onePtDed.pointsXZ.Count, Is.EqualTo(1));

            var twoPtKeep = MakeRoad(31, RoadClass.Local, 6f, new(0, 50), new(10, 50));
            var twoPtOther = MakeRoad(32, RoadClass.Local, 6f, new(0, 80), new(10, 80));
            Assert.That(RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { twoPtKeep, twoPtOther }).Count, Is.EqualTo(2));

            // L351: Two roads sharing exact same 2m hub bucket (2, 2): x=3.2 (ty=10.0) and x=4.8 (ty=10.5) -> hub avg 10.33!
            const int sw = 16;
            var jh = new float[sw * sw];
            for (var z = 0; z < sw; z++) for (var x = 0; x < sw; x++) jh[z * sw + x] = x < 8 ? 10.0f : 10.5f;
            var jTerr = new WorldTerrainSampler(jh, sw, sw, 0.5f, 0f, 0f);
            var hA = MakeRoad(40, RoadClass.Local, 6f, new(3.2f, 4), new(0.5f, 4));
            var hB = MakeRoad(41, RoadClass.Local, 6f, new(7.0f, 4), new(4.8f, 4));
            RoadNetworkConditioner.MutationSolveTerrainConformingGrades(new List<RoadPolyline> { hA, hB }, jTerr);
            Assert.That(hA.profileY[0], Is.EqualTo(10.33f).Within(0.02f));
            Assert.That(hB.profileY[1], Is.EqualTo(10.33f).Within(0.02f));

            // 3. SpireSmoothing EvaluateSmoothHaloCell exact boundaries (L155-171)!
            var g3 = new float[9];
            var hd3 = new sbyte[9];
            Array.Fill(hd3, (sbyte)1);
            // Neighbors: N=10, S=10, W=10, E=10 -> avg=10, minN=10, maxN=10, maxDiff=0; cur=11.25 -> lap=1.25 exact (NOT > 1.25), cur=11.30 -> lap=1.30 > 1.25 -> stronger blend!
            Array.Fill(g3, 10f);
            g3[4] = 11.25f;
            var v125 = TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(g3, hd3, 4, 0.20f, 3, 2.0f);
            g3[4] = 11.26f;
            var v126 = TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(g3, hd3, 4, 0.20f, 3, 2.0f);
            Assert.That(v126, Is.LessThan(v125)); // jumping past lap > 1.25 jumps blend weight up to 0.72, pulling height DOWN!

            // Asymmetric neighbors: (a) lo < hi (N=9, S=11 -> lo=9, hi=11 -> clamped=11 -> 11.5956); (b) lo > hi (N=6, S=14 -> clamped=0.5*(6+14)=10 -> 10.9836)!
            g3[1] = 9f; g3[7] = 11f; g3[3] = 10f; g3[5] = 10f; g3[4] = 15f;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(g3, hd3, 4, 0.20f, 3, 2.0f), Is.EqualTo(11.59558f).Within(1e-3f));
            g3[1] = 6f; g3[7] = 14f;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(g3, hd3, 4, 0.20f, 3, 2.0f), Is.EqualTo(10.98358f).Within(1e-3f));
            // Boundary haloDist==3 vs haloDist==4 when isSteep=true & lap<=1.25 (kills L165 <=3 -> <3 and || -> &&)
            Array.Fill(g3, 10f); g3[1] = 7.9f; g3[4] = 10.5f; // maxDiff=2.6>2.0 (isSteep), avg8=9.65 -> lap=0.85 <= 1.25!
            hd3[4] = 3; var vHd3 = TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(g3, hd3, 4, 0.20f, 3, 2.0f);
            hd3[4] = 4; var vHd4 = TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(g3, hd3, 4, 0.20f, 3, 2.0f);
            Assert.That(vHd3, Is.LessThan(vHd4 - 0.1f));
        }
    }
}
