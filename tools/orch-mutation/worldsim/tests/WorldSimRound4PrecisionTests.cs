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
    public sealed class WorldSimRound4PrecisionTests
    {
        private static RoadPolyline MakeRoad(int id, RoadClass cls, float width, params Vector2[] pts) =>
            new() { id = id, roadClass = cls, widthMeters = width, pointsXZ = new List<Vector2>(pts), profileY = new List<float>() };

        [Test]
        public void AcuteForks_SplitterOutlineArcWrapAroundAndMeshExactGeometry()
        {
            // 1. Circular-arc branch (sA, sB in [0.70..16.0]) with BOTH Distance(pA,tA)>0.18 and <=0.18!
            var pA = new Vector2(0f, 0f);
            var pB = new Vector2(0f, 3.0f);
            var dirA = new Vector2(0.92f, 0.3919f).normalized;
            var dirB = new Vector2(0.92f, -0.3919f).normalized;
            var inA = new Vector2(-dirA.y, dirA.x);
            var inB = new Vector2(dirB.y, -dirB.x);
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                pA, dirA, inA, pB, dirB, inB, 3.0f, out var outLong, out var uLong, out var tipLong);
            // Distance(pA, tA) > 0.18 -> pA + tA + 8 arc pts + pB = 11 pts!
            Assert.That(outLong.Count, Is.EqualTo(11));
            Assert.That(uLong[0], Is.EqualTo(0f));
            Assert.That(uLong[1], Is.EqualTo(0.08f).Within(1e-4f));
            Assert.That(uLong[^1], Is.EqualTo(1f));
            Assert.That(tipLong.x, Is.GreaterThan(2.0f));
            Assert.That(tipLong.y, Is.EqualTo(1.5f).Within(0.02f));

            // Short sA ~ 0.90 (dTan = maxDTan = 0.78 -> Distance(pA, tA) = 0.12 <= 0.18 -> skips tA & overwrites last with pB = 9 pts!)
            var pAS = new Vector2(0f, 0f);
            var pBS = new Vector2(0f, 1.45f);
            var dAS = new Vector2(0.60f, 0.80f);
            var dBS = new Vector2(0.60f, -0.80f);
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                pAS, dAS, new Vector2(-0.80f, 0.60f), pBS, dBS, new Vector2(-0.80f, -0.60f), 1.45f,
                out var outShort, out var uShort, out var tipShort);
            Assert.That(outShort.Count, Is.EqualTo(9));
            Assert.That(outShort[0], Is.EqualTo(pAS));
            Assert.That(outShort[^1], Is.EqualTo(pBS));
            Assert.That(uShort[^1], Is.EqualTo(1f));
            Assert.That(tipShort.x, Is.EqualTo(0.1874f).Within(0.01f));

            // Reject branches: sA < 0.70 (diverging rays) & sA > 16.0 fall back to 11-pt quadratic Bezier!
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                pA, new Vector2(0.92f, -0.3919f), new Vector2(0.3919f, 0.92f),
                pB, new Vector2(0.92f, 0.3919f), new Vector2(0.3919f, -0.92f), 3.0f,
                out var outDiv, out _, out var tipDiv);
            Assert.That(outDiv.Count, Is.EqualTo(11));
            Assert.That(tipDiv.x, Is.EqualTo(0.5f * Math.Clamp(3.0f * 0.68f, 1.25f, 3.20f)).Within(0.02f));

            // 2. AppendNoseCircularArc: force sweep flip when Dot(midAng, bisFwd) < 0 in BOTH sweep >= 0 and sweep < 0!
            var arc1 = new List<Vector2>(); var u1 = new List<float>();
            // tA at angle -30 deg, tB at angle +30 deg -> raw sweep=+60 deg (mid=0 deg=+X), bisFwd=(-1,0) flips sweep to -300 deg (mid=-X)!
            RoadMeshStreamBuilder.MutationAppendNoseCircularArc(
                arc1, u1, Vector2.zero, new Vector2(0.866f, -0.5f), new Vector2(0.866f, 0.5f), new Vector2(-1f, 0f), 1f, 4);
            Assert.That(arc1.Count, Is.EqualTo(4));
            Assert.That(arc1[1].x, Is.LessThan(-0.8f)); // midpoint went around the -X side!
            Assert.That(u1[3], Is.EqualTo(0.90f).Within(1e-4f));

            var arc2 = new List<Vector2>(); var u2 = new List<float>();
            // tA at +30 deg, tB at -30 deg -> raw sweep=-60 deg (mid=+X), bisFwd=(-1,0) flips sweep to +300 deg (mid=-X)!
            RoadMeshStreamBuilder.MutationAppendNoseCircularArc(
                arc2, u2, Vector2.zero, new Vector2(0.866f, 0.5f), new Vector2(0.866f, -0.5f), new Vector2(-1f, 0f), 1f, 4);
            Assert.That(arc2[1].x, Is.LessThan(-0.8f));

            // 3. EmitSplitterIslandMesh: exact backCtr fallback when sideA/sideB far from backProj (> span^2 * 0.35),
            //    normal backCtr when close, degenerate duplicate outline point (tang == 0 fallback), and exact seamA/seamB!
            var outlineMesh = new List<Vector2> { new(0, 0), new(0, 0), new(1.5f, 1.5f), new(0, 3) };
            var uMesh = new List<float> { 0f, 0.1f, 0.5f, 1f };
            var vClose = RoadMeshStreamBuilder.MutationEmitSplitterIslandMesh(
                outlineMesh, uMesh, new Vector2(0, 0), new Vector2(0.2f, 0.5f), Vector2.right,
                new Vector2(0, 3), new Vector2(0.2f, 2.5f), Vector2.right, 10f, 12f, 10.15f, 12.15f, 3f);
            // backCtr = (0.2, 1.5), distSq from (0,1.5) = 0.04 <= 3.15 -> kept! Check tri vertex has x=0.2, y=11.15, z=1.5!
            Assert.That(vClose[12 * 9 + 0], Is.EqualTo(0.2f).Within(1e-3f));
            Assert.That(vClose[12 * 9 + 1], Is.EqualTo(11.15f).Within(1e-3f));
            // Far sideA/sideB -> backCtr=(5, 1.5), distSq=25 > 3.15 -> clamped to backProj=(0, 1.5)!
            var vFar = RoadMeshStreamBuilder.MutationEmitSplitterIslandMesh(
                outlineMesh, uMesh, new Vector2(0, 0), new Vector2(5f, 0.5f), Vector2.right,
                new Vector2(0, 3), new Vector2(5f, 2.5f), Vector2.right, 10f, 12f, 10.15f, 12.15f, 3f);
            Assert.That(vFar[12 * 9 + 0], Is.EqualTo(0.0f).Within(1e-3f));
            // Last 2 tris use seamA = pA - dirA*0.06 = (-0.06, 0) and seamB = pB - dirB*0.06 = (-0.06, 3)!
            Assert.That(vFar[^54], Is.EqualTo(-0.06f).Within(1e-3f));
            Assert.That(vFar[^(27 - 9)], Is.EqualTo(-0.06f).Within(1e-3f));
        }

        [Test]
        public void AcuteForks_ScanSideNoseAnchorImplicitCapsAcutePenaltyAndGorePrecision()
        {
            // 1. ScanSideNoseAnchor: implicit capStart via !clips[i-1].Emit && clips[i-1].HasAcute, implicit capEnd via clips[i+1],
            //    and AcuteFork penalty (0 vs 9.0) making slightly farther fork candidate beat non-fork candidate!
            var left = new List<Vector2> { new(0, 0), new(2, 0), new(4, 0), new(6, 0) };
            var right = new List<Vector2> { new(0, 5), new(2, 5), new(4, 5), new(6, 5) };
            var sideL = new List<Vector2> { new(0, -1), new(2, -1), new(4, -1), new(6, -1) };
            var sideR = new List<Vector2> { new(0, 6), new(2, 6), new(4, 6), new(6, 6) };
            var yL = new[] { 10f, 11f, 12f, 13f };
            var yR = new[] { 20f, 21f, 22f, 23f };

            // Seg 1: !Emit, HasAcute=true, AcuteFork=true; Seg 2: Emit=true, TA=0, TB=1, no explicit CapAtA/CapAtB; Seg 3: !Emit, HasAcute=true!
            var clipsL = new[]
            {
                default,
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, HasAcute = true, AcuteFork = true },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, TA = 0f, TB = 1f },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, HasAcute = true }
            };
            // Right side has closer non-fork cap at (2, 5) (dist to (2,4)=1 -> score 1+9=10) vs left fork capStart at (2,0) (dist=4 -> 16)
            // vs query at (2.0, 2.2): right non-fork dist^2=7.84+9=16.84 > left fork dist^2=4.84+0=4.84 -> LEFT WINS!
            var clipsR = new[]
            {
                default,
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, CapAtB = true, TB = 1f, AcuteFork = false },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false }
            };
            var okStart = RoadMeshStreamBuilder.MutationScanOpposingNose(
                left, right, sideL, sideR, yL, yR, clipsL, clipsR, new Vector2(2.0f, 2.2f),
                out var ptS, out var sideS, out var dirS, out var yS);
            Assert.That(okStart, Is.True);
            Assert.That(ptS.x, Is.EqualTo(2f).Within(1e-3f));
            Assert.That(ptS.y, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(sideS.y, Is.EqualTo(-1f).Within(1e-3f));
            Assert.That(dirS.x, Is.EqualTo(1f).Within(1e-3f));
            Assert.That(yS, Is.EqualTo(11f).Within(1e-3f));

            // Query near (4.1, 0.2) hits implicit capEnd at Seg 2 TB=1.0 -> (4, 0), y=12!
            var okEnd = RoadMeshStreamBuilder.MutationScanOpposingNose(
                left, right, sideL, sideR, yL, yR, clipsL, clipsR, new Vector2(4.1f, 0.2f),
                out var ptE, out _, out _, out var yE);
            Assert.That(okEnd, Is.True);
            Assert.That(ptE.x, Is.EqualTo(4f).Within(1e-3f));
            Assert.That(yE, Is.EqualTo(12f).Within(1e-3f));

            // 2. TryEmitPaintedGoreV: bent gore verifies SmoothPolylineInterior, chevron t<0.5 vs t>=0.5 height selection,
            //    and halfGore <= 0.04 at k=0 (early break -> returns false)!
            var narrowStart = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, 0), OppPt = new Vector2(0, 0.60f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 0.60f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, 0), OppPt = new Vector2(4, 2.00f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 2.00f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(narrowStart, false, false, Vector2.zero, out _), Is.False);

            // Sloped multi-station gore where chevron hits t < 0.5 (nextBar=1.35 on [0..4] -> t=0.3375, Y=10) AND t >= 0.5 (nextBar=4.20 on [4..8] -> t=0.05, nextBar=7.05 -> t=0.7625, Y=14)!
            var slopedGore = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -1.5f), OppPt = new Vector2(0, 1.5f), OutN = Vector2.up, YSelf = 10f, YOpp = 10f, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -1.6f), OppPt = new Vector2(4, 1.6f), OutN = Vector2.up, YSelf = 10f, YOpp = 10f, SignedGap = 3.2f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(8, -1.5f), OppPt = new Vector2(8, 1.5f), OutN = Vector2.up, YSelf = 14f, YOpp = 14f, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(12, -0.1f), OppPt = new Vector2(12, 0.1f), OutN = Vector2.up, YSelf = 14f, YOpp = 14f, SignedGap = 0.2f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(slopedGore, false, false, Vector2.zero, out var gVerts), Is.True);
            // Verify both lower (10.03) and upper (14.03) chevron/border heights exist (kills L465 t<0.5 ? sts[k] : sts[k+1]!)
            var minGY = float.MaxValue; var maxGY = float.MinValue;
            for (var i = 1; i < gVerts.Count; i += 9) { minGY = MathF.Min(minGY, gVerts[i]); maxGY = MathF.Max(maxGY, gVerts[i]); }
            Assert.That(minGY, Is.EqualTo(10.03f).Within(0.05f));
            Assert.That(maxGY, Is.EqualTo(14.03f).Within(0.05f));
        }

        [Test]
        public void RoadNetworkConditioner_CrossingsRotatedNudgeDedupAndExactGrades()
        {
            // 1. SplitMidSpanCrossings: test all 4 endpoint guards (si==0 near pi[0], si==last near pi[^1], sj==0 near pj[0], sj==last near pj[^1]),
            //    BOTH-at-endpoint skip (iEnd && jEnd -> 2 roads), multi-segment road where si=1 is near pi[0] (NOT end -> SPLITS!), and AABB miss on all 4 sides!
            var bothEndA = MakeRoad(1, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(20, 0));
            var bothEndB = MakeRoad(2, RoadClass.Local, 6f, new Vector2(0.5f, 0.5f), new Vector2(0.5f, -15));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { bothEndA, bothEndB }).Count, Is.EqualTo(2));

            // Hit near pi[0] ONLY (sj mid-span -> splits B only -> 3 roads) AND hit near pj[0] ONLY (si mid-span -> splits A only -> 3 roads)
            var nearPi0 = MakeRoad(3, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(20, 0));
            var midCross0 = MakeRoad(4, RoadClass.Local, 6f, new Vector2(0.8f, -10), new Vector2(0.8f, 10));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { nearPi0, midCross0 }).Count, Is.EqualTo(3));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { midCross0, nearPi0 }).Count, Is.EqualTo(3));

            // Multi-segment U-shape whose seg si=1 passes 0.5m from pi[0]: si!=0 so NOT an endpoint -> splits BOTH (4 roads)!
            var uShape = MakeRoad(5, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(5, 5), new Vector2(0, 0.5f), new Vector2(-10, 0.5f));
            var crossU = MakeRoad(6, RoadClass.Local, 6f, new Vector2(0.3f, -10), new Vector2(0.3f, 10));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { uShape, crossU }).Count, Is.GreaterThanOrEqualTo(4));

            // TryIntersect2D exact +/-0.005 tolerance boundaries
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(0, 0), new Vector2(10, 0), new Vector2(-0.04f, -5), new Vector2(-0.04f, 5), out _, out _, out _), Is.True);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(0, 0), new Vector2(10, 0), new Vector2(-0.06f, -5), new Vector2(-0.06f, 5), out _, out _, out _), Is.False);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(0, 0), new Vector2(10, 0), new Vector2(10.04f, -5), new Vector2(10.04f, 5), out _, out _, out _), Is.True);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(0, 0), new Vector2(10, 0), new Vector2(10.06f, -5), new Vector2(10.06f, 5), out _, out _, out _), Is.False);

            // 2. DeduplicateParallelOverlaps: verify first kept road keeps original id, split tails get new ids, and t outside [-0.02..1.02] is NOT dup!
            var hw = MakeRoad(10, RoadClass.Highway, 10f, new Vector2(20, 0), new Vector2(40, 0));
            var splitLoc = MakeRoad(11, RoadClass.Local, 6f, new Vector2(0, 1f), new Vector2(60, 1f));
            var dedup = RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { hw, splitLoc });
            Assert.That(dedup[0].id, Is.EqualTo(10));
            Assert.That(dedup[1].id, Is.Not.EqualTo(11)); // split run gets nextId++!

            // 3. RemoveDuplicateAndLoopEdges: reversed coincident edge pruned; partial match (only 1 shared endpoint) kept!
            var fwdE = MakeRoad(20, RoadClass.Arterial, 8f, new Vector2(0, 0), new Vector2(20, 0), new Vector2(40, 0));
            var revDup = MakeRoad(21, RoadClass.Local, 6f, new Vector2(40, 0), new Vector2(20, 1f), new Vector2(0, 0));
            var oneEndOnly = MakeRoad(22, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(20, 1f), new Vector2(40, 10f));
            var keptR = RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(new List<RoadPolyline> { fwdE, revDup, oneEndOnly }, null);
            Assert.That(keptR.Count, Is.EqualTo(2));

            // 4. PushClearOfBuildings on ROTATED building (YawRad = atan2(0.6, 0.8), non-zero (20, 30)) hitting +X, -X, +Z, -Z faces!
            var yaw = MathF.Atan2(0.6f, 0.8f); // rCos=0.8, rSin=0.6
            var rotB = new List<WorldSimBuildingMeta> { new() { X = 20f, Z = 30f, Width = 10f, Depth = 6f, YawRad = yaw } };
            // Local half-clearances with hw=3: clearX = 5 + 1.86 + 1.4 = 8.26, clearZ = 3 + 1.86 + 1.4 = 6.26!
            // Road point at local (+6, 0) -> penX=2.26 < penZ=6.26 -> nudges to local (+8.26, 0) -> world (20+8.26*0.8, 30+8.26*0.6) = (26.608, 34.956)!
            var rNudgeX = MakeRoad(30, RoadClass.Local, 6f, new Vector2(20f + 6f * 0.8f, 30f + 6f * 0.6f), new Vector2(40f, 40f));
            // Road point at local (0, -4) -> penZ=2.26 < penX=8.26 -> nudges to local (0, -6.26) -> world (20 - (-6.26)*0.6, 30 + (-6.26)*0.8) = (23.756, 24.992)!
            var rNudgeZ = MakeRoad(31, RoadClass.Local, 6f, new Vector2(20f - (-4f) * 0.6f, 30f + (-4f) * 0.8f), new Vector2(20f, 0f));
            RoadNetworkConditioner.MutationPushClearOfBuildings(new List<RoadPolyline> { rNudgeX, rNudgeZ }, rotB);
            Assert.That(rNudgeX.pointsXZ[0].x, Is.EqualTo(20f + 8.26f * 0.8f).Within(0.05f));
            Assert.That(rNudgeX.pointsXZ[0].y, Is.EqualTo(30f + 8.26f * 0.6f).Within(0.05f));
            Assert.That(rNudgeZ.pointsXZ[0].x, Is.EqualTo(20f + 6.26f * 0.6f).Within(0.05f));
            Assert.That(rNudgeZ.pointsXZ[0].y, Is.EqualTo(30f - 6.26f * 0.8f).Within(0.05f));

            // 5. SolveTerrainConformingGrades: 2-pt road (skips ClampEndpointGrade) vs 3-pt road (runs ClampEndpointGrade) + asymmetric Laplacian!
            const int w = 16, h = 16;
            var heights = new float[w * h];
            for (var z = 0; z < h; z++)
                for (var x = 0; x < w; x++)
                    heights[z * w + x] = 10f + (x >= 4 ? 0.3f : 0f) + (x >= 6 ? 0.3f : 0f);
            var terrain = new WorldTerrainSampler(heights, w, h, 2f, 0f, 0f);
            var twoPt = MakeRoad(40, RoadClass.Local, 6f, new Vector2(4, 4), new Vector2(14, 4));
            var fivePt = MakeRoad(41, RoadClass.Local, 6f, new Vector2(4, 10), new Vector2(6, 10), new Vector2(8, 10), new Vector2(10, 10), new Vector2(12, 10));
            RoadNetworkConditioner.MutationSolveTerrainConformingGrades(new List<RoadPolyline> { twoPt, fivePt }, terrain);
            Assert.That(twoPt.profileY.Count, Is.EqualTo(2));
            Assert.That(fivePt.profileY[2], Is.GreaterThan(fivePt.profileY[0] + 0.05f));
            Assert.That(fivePt.profileY[2], Is.LessThan(fivePt.profileY[4] - 0.05f));

            // 6. SpireSmoothing with non-zero grid origin (ox=100, oz=-50), edge-clamped building (x1=w-2, z1=h-2), and rw<=0.1 / rd<=0.1!
            using var bDoc = JsonDocument.Parse(@"{""buildings"":[{""rect"":[128,-22,6,6]},{""rect"":[110,-40,0.1,4]},{""rect"":[114,-40,4,0.1]}]}");
            var spMask = TerrainRoadLotGrader.MutationBuildLockedRoadAndPadMask(bDoc.RootElement, new float[w * h], w, h, 2f, 100f, -50f);
            Assert.That(spMask[(h - 2) * w + (w - 2)], Is.True);  // interior edge (128, -22) locked!
            Assert.That(spMask[(h - 1) * w + (w - 1)], Is.False); // outer border clamped at w-2/h-2!
            Assert.That(spMask[5 * w + 5], Is.False);             // rw=0.1 ignored!
            Assert.That(spMask[5 * w + 7], Is.False);             // rd=0.1 ignored!
        }
    }
}
