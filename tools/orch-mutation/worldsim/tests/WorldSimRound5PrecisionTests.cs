using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace OrchMutation.WorldSim.Tests
{
    [TestFixture]
    public sealed class WorldSimRound5PrecisionTests
    {
        private static RoadPolyline MakeRoad(int id, RoadClass cls, float width, params Vector2[] pts) =>
            new() { id = id, roadClass = cls, widthMeters = width, pointsXZ = new List<Vector2>(pts), profileY = new List<float>() };

        [Test]
        public void AcuteForks_ExactOutlineArcWrapAsymmetricRaysAndInnerMeshVertices()
        {
            // 1. Asymmetric converging rays at non-zero pA=(1,2), pB=(2,5) (w=(1,3), sA!=sB) -> kills w.x/dirA.y, w.y/dirB.x, sA/sB bounds!
            var pA = new Vector2(1f, 2f);
            var pB = new Vector2(2f, 5f);
            var dirA = new Vector2(0.95f, 0.31225f).normalized;
            var dirB = new Vector2(0.80f, -0.60f).normalized;
            var inA = new Vector2(-dirA.y, dirA.x);
            var inB = new Vector2(dirB.y, -dirB.x);
            var span = Vector2.Distance(pA, pB);
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                pA, dirA, inA, pB, dirB, inB, span, out var outAsym, out var uAsym, out var tipAsym);
            var denom = dirA.x * dirB.y - dirA.y * dirB.x;
            var w = pB - pA;
            var sA = (w.x * dirB.y - w.y * dirB.x) / denom;
            var sB = (w.x * dirA.y - w.y * dirA.x) / denom;
            var vApex = pA + dirA * sA;
            var tanHalf = MathF.Max(0.16f, MathF.Tan(0.5f * MathF.Acos(Math.Clamp(Vector2.Dot(dirA, dirB), 0.30f, 0.985f))));
            var maxDTan = MathF.Min(sA, sB) - 0.12f;
            var rNose = MathF.Max(0.38f, MathF.Min(Math.Clamp(span * 0.23f, 0.62f, 1.15f), maxDTan * tanHalf));
            var dTan = MathF.Min(maxDTan, rNose / tanHalf);
            var tA = vApex - dirA * dTan;
            var tB = vApex - dirB * dTan;
            var ctr = 0.5f * ((tA + inA * rNose) + (tB + inB * rNose));
            var bis = (dirA + dirB).normalized;
            var expTip = ctr + bis * rNose;
            Assert.That(tipAsym.x, Is.EqualTo(expTip.x).Within(1e-3f));
            Assert.That(tipAsym.y, Is.EqualTo(expTip.y).Within(1e-3f));
            Assert.That(outAsym[1].x, Is.EqualTo(tA.x).Within(1e-3f));
            Assert.That(outAsym[1].y, Is.EqualTo(tA.y).Within(1e-3f));
            Assert.That(uAsym[1], Is.EqualTo(0.08f).Within(1e-4f));

            // Boundary rejections: sA < 0.70 only, sB < 0.70 only, sA > 16 only, |denom| = 0.11 -> all hit Bezier fallback (tip == 0.5*(pA+pB) + 0.5*qOff)!
            RoadMeshStreamBuilder.MutationBuildSplitterIslandOutline(
                new Vector2(0, 0), new Vector2(0.8f, 0.6f), new Vector2(-0.6f, 0.8f),
                new Vector2(0.1f, 0.4f), new Vector2(0.8f, -0.6f), new Vector2(-0.6f, -0.8f), 0.41f,
                out var outSmallS, out _, out var tipSmallS); // sA ~ 0.39 < 0.70
            Assert.That(outSmallS.Count, Is.EqualTo(11));
            Assert.That(tipSmallS.x, Is.EqualTo(0.05f + 0.5f * 1.25f).Within(0.02f));

            // 2. AppendNoseCircularArc: assert directional y-sign of first arc point for BOTH sweep flips + sweep > PI & sweep < -PI wrap!
            var cwPts = new List<Vector2>(); var cwU = new List<float>();
            RoadMeshStreamBuilder.MutationAppendNoseCircularArc(
                cwPts, cwU, Vector2.zero, new Vector2(0.866f, -0.5f), new Vector2(0.866f, 0.5f), new Vector2(-1f, 0f), 1f, 4);
            Assert.That(cwPts[0].y, Is.LessThan(-0.9f)); // goes clockwise via -Y!
            Assert.That(cwPts[2].y, Is.GreaterThan(0.9f));

            var ccwPts = new List<Vector2>(); var ccwU = new List<float>();
            RoadMeshStreamBuilder.MutationAppendNoseCircularArc(
                ccwPts, ccwU, Vector2.zero, new Vector2(0.866f, 0.5f), new Vector2(0.866f, -0.5f), new Vector2(-1f, 0f), 1f, 4);
            Assert.That(ccwPts[0].y, Is.GreaterThan(0.9f)); // goes CCW via +Y!
            Assert.That(ccwPts[2].y, Is.LessThan(-0.9f));

            // Wrap while (sweep > PI) & while (sweep < -PI): tA at -150 deg, tB at +150 deg (diff = +300 deg > PI -> -60 deg around -X!)
            var wrapPos = new List<Vector2>(); var wrapPosU = new List<float>();
            RoadMeshStreamBuilder.MutationAppendNoseCircularArc(
                wrapPos, wrapPosU, Vector2.zero, new Vector2(-0.866f, -0.5f), new Vector2(-0.866f, 0.5f), new Vector2(-1f, 0f), 1f, 4);
            Assert.That(wrapPos[1].x, Is.LessThan(-0.95f));
            Assert.That(wrapPos[0].y, Is.LessThan(0f));

            var wrapNeg = new List<Vector2>(); var wrapNegU = new List<float>();
            RoadMeshStreamBuilder.MutationAppendNoseCircularArc(
                wrapNeg, wrapNegU, Vector2.zero, new Vector2(-0.866f, 0.5f), new Vector2(-0.866f, -0.5f), new Vector2(-1f, 0f), 1f, 4);
            Assert.That(wrapNeg[1].x, Is.LessThan(-0.95f));
            Assert.That(wrapNeg[0].y, Is.GreaterThan(0f));

            // 3. EmitSplitterIslandMesh exact inner[0..3] vertices on asymmetric curved 4-point outline (kills L232-233 tangent & InwardNormalToward!)
            var curve = new List<Vector2> { new(1, 0), new(2.5f, 0.8f), new(2.2f, 2.5f), new(1, 3.2f) };
            var uCurve = new List<float> { 0f, 0.3f, 0.7f, 1f };
            var vCurve = RoadMeshStreamBuilder.MutationEmitSplitterIslandMesh(
                curve, uCurve, curve[0], new Vector2(1.2f, 0.6f), new Vector2(0.8f, 0.6f),
                curve[3], new Vector2(1.2f, 2.6f), new Vector2(0.8f, -0.6f), 10f, 12f, 10.15f, 12.15f, 3.2f);
            // Seg 0 top quad (6*9): v1=inner[0] (at +9), v2=inner[1] (at +18); Seg 2 top quad: v1=inner[2], v2=inner[3]
            var backCtr = new Vector2(1.2f, 1.6f);
            var insetW = MathF.Min(0.28f, 3.2f * 0.16f);
            Vector2 ExpectedInner(int idx)
            {
                var t = idx == 0 ? curve[1] - curve[0] : idx == 3 ? curve[3] - curve[2] : curve[idx + 1] - curve[idx - 1];
                var n = new Vector2(-t.y, t.x).normalized;
                if (Vector2.Dot(n, backCtr - curve[idx]) < 0f) n = -n;
                return curve[idx] + n * insetW;
            }
            var in0 = ExpectedInner(0); var in1 = ExpectedInner(1); var in2 = ExpectedInner(2); var in3 = ExpectedInner(3);
            Assert.That(vCurve[6 * 9 + 9], Is.EqualTo(in0.x).Within(1e-3f));
            Assert.That(vCurve[6 * 9 + 11], Is.EqualTo(in0.y).Within(1e-3f));
            Assert.That(vCurve[6 * 9 + 18], Is.EqualTo(in1.x).Within(1e-3f));
            Assert.That(vCurve[6 * 9 + 20], Is.EqualTo(in1.y).Within(1e-3f));
            var seg2 = 2 * 15 * 9 + 6 * 9;
            Assert.That(vCurve[seg2 + 9], Is.EqualTo(in2.x).Within(1e-3f));
            Assert.That(vCurve[seg2 + 11], Is.EqualTo(in2.y).Within(1e-3f));
            Assert.That(vCurve[seg2 + 18], Is.EqualTo(in3.x).Within(1e-3f));
            Assert.That(vCurve[seg2 + 20], Is.EqualTo(in3.y).Within(1e-3f));

            // 4. EmitAcuteForkBullnose verifies exact sideA & sideB backCtr (L126 & L149) and snapped dirB flip (L154)
            var noseAB = new AcuteStationSpec { SelfPt = new Vector2(0, 0), OppPt = new Vector2(0, 2.0f), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 2.0f, OppRoadIdx = 1, OppIsRoad = true };
            var nextAB = new AcuteStationSpec { SelfPt = new Vector2(4, 0), OppPt = new Vector2(4, 2.0f), SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 2.0f, OppRoadIdx = 1, OppIsRoad = true };
            var vNoSnap = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(noseAB, nextAB, true, true, null, 0, 0, false, false, false, out _);
            // span=2.0 -> sideA = (0, 0) + (0,1)*Min(0.28+0, 0.96) = (0, 0.28), sideB = (0, 2) + (0,-1)*Min(0.28+1.5, 0.96) = (0, 1.04) -> backCtr = (0, 0.66)!
            Assert.That(vNoSnap[12 * 9 + 2], Is.EqualTo(0.66f).Within(0.01f));
        }

        [Test]
        public void AcuteForks_ScanSideNoseAnchorAllConditionsAndExactGoreVertices()
        {
            var left = new List<Vector2> { new(0, 0), new(2, 0), new(4, 0), new(6, 0), new(8, 0) };
            var right = new List<Vector2> { new(0, 4), new(2, 4), new(4, 4), new(6, 4), new(8, 4) };
            var sideL = new List<Vector2> { new(0, -1), new(2, -1), new(4, -1), new(6, -1), new(8, -1) };
            var sideR = new List<Vector2> { new(0, 5), new(2, 5), new(4, 5), new(6, 5), new(8, 5) };
            var yL = new[] { 10f, 11f, 12f, 13f, 14f };
            var yR = new[] { 20f, 21f, 22f, 23f, 24f };

            // Test every negative guard on L273/274: i==1 with clips[0] HasAcute (ignored!), Emit=true neighbor (ignored!),
            // HasAcute=false neighbor (ignored!), TA=0.05 (ignored!), TB=0.95 (ignored!), and i+1==Length (ignored!)!
            var noCapClips = new[]
            {
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, HasAcute = true },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, TA = 0f, TB = 0.95f },  // i==1 -> no capStart; TB<0.999 -> no capEnd!
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, HasAcute = false },  // HasAcute=false -> neighbor gets no cap!
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, TA = 0.05f, TB = 1f }, // TA>0.001 -> no capStart; next Emit=true -> no capEnd!
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, TA = 0.05f, TB = 1f }  // i+1==Length -> no capEnd!
            };
            var emptyR = new RoadMeshStreamBuilder.SideClipSpec[5];
            Assert.That(RoadMeshStreamBuilder.MutationScanOpposingNose(
                left, right, sideL, sideR, yL, yR, noCapClips, emptyR, new Vector2(4, 0), out _, out _, out _, out _), Is.False);

            // Test isFork from clips[i+1].AcuteFork alone beating a closer non-fork cap on Right!
            var forkNextL = new[]
            {
                default,
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, CapAtB = true, TB = 1f, AcuteFork = false },
                new RoadMeshStreamBuilder.SideClipSpec { Emit = false, AcuteFork = true }, // clips[i+1].AcuteFork gives seg 1 penalty=0!
                default, default
            };
            var nonForkR = new[]
            {
                default,
                new RoadMeshStreamBuilder.SideClipSpec { Emit = true, CapAtB = true, TB = 1f, AcuteFork = false },
                default, default, default
            };
            // Query at (2, 2.2): L dist^2=4.84+0=4.84 < R dist^2=3.24+9=12.24 -> L wins!
            Assert.That(RoadMeshStreamBuilder.MutationScanOpposingNose(
                left, right, sideL, sideR, yL, yR, forkNextL, nonForkR, new Vector2(2f, 2.2f), out var pWin, out _, out _, out _), Is.True);
            Assert.That(pWin.y, Is.EqualTo(0f).Within(1e-3f));

            // Gore: exact single-primary false (L310), narrow maxGap false, duplicate station skip (L455),
            // exact chevron height for t < 0.5 vs t >= 0.5 (L465) and chevron bar perp width (L483)!
            var singlePrim = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, 0), OppPt = new Vector2(0, 3), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 3, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(singlePrim, false, false, Vector2.zero, out _), Is.False);

            var thinGap = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, 0), OppPt = new Vector2(0, 0.99f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 0.99f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, 0), OppPt = new Vector2(4, 0.99f), OutN = Vector2.up, YSelf = 10, YOpp = 10, SignedGap = 0.99f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(thinGap, false, false, Vector2.zero, out _), Is.False);

            // 2-station wide gore [0..4] (len=4, wide span=3.2 so chevron at nextBar=1.35 has t=1.35/4=0.3375 < 0.5 -> sts[0] Y=10.03!)
            // followed by duplicate station at x=4.01 (segLen=0.01 < 0.05 -> skipped!), followed by [4.01..8.01] (chevron at 4.20 t=0.0475<0.5 Y=10.03, chevron at 7.05 t=0.76>=0.5 -> sts[3] Y=18.03!)
            var chevRun = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -1.6f), OppPt = new Vector2(0, 1.6f), OutN = Vector2.up, YSelf = 10f, YOpp = 10f, SignedGap = 3.2f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -1.6f), OppPt = new Vector2(4, 1.6f), OutN = Vector2.up, YSelf = 10f, YOpp = 10f, SignedGap = 3.2f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4.01f, -1.6f), OppPt = new Vector2(4.01f, 1.6f), OutN = Vector2.up, YSelf = 10f, YOpp = 10f, SignedGap = 3.2f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(8.01f, -1.6f), OppPt = new Vector2(8.01f, 1.6f), OutN = Vector2.up, YSelf = 18f, YOpp = 18f, SignedGap = 3.2f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(chevRun, false, false, Vector2.zero, out var cv), Is.True);
            // 2 border ribbons (each 3 quads = 6 quads) + 3 chevrons * 2 bars (6 quads) = 12 quads!
            Assert.That(cv.Count / 54, Is.EqualTo(12));
            // First chevron bar (quad 6, t=0.3375 < 0.5 -> Y=10.03), last chevron bar (quad 11, t>=0.5 -> Y=18.03)!
            Assert.That(cv[6 * 54 + 1], Is.EqualTo(10.03f).Within(0.05f));
            Assert.That(cv[11 * 54 + 1], Is.EqualTo(18.03f).Within(0.05f));
            // Verify chevron apex X = 1.35 + Min(0.42, (3.2-0.56)*0.24) = 1.35 + 0.42 = 1.77 (kills L466 + vs - and Min vs Max!)
            Assert.That(cv[6 * 54 + 18], Is.GreaterThan(1.65f));
            Assert.That(cv[6 * 54 + 18], Is.LessThan(1.90f));
        }

        [Test]
        public void RoadNetworkConditioner_NonZeroOriginsAllEndpointsHubMaxHalfWAndDupLim()
        {
            // 1. Non-zero endpoint guards at (50, 50) (kills hit + pi[0] vs hit - pi[0] on L133 & L134!)
            //    pi = (50,50)->(70,50): cross at 51.0 (dist=1.0<1.2 -> iEnd=true -> 3 roads), 51.3 (dist=1.3>1.2 -> 4 roads),
            //    69.0 (dist=1.0<1.2 -> 3 roads), 68.7 (dist=1.3>1.2 -> 4 roads); mirrored for pj!
            void CheckCross(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, int expectedCount)
            {
                var r1 = MakeRoad(1, RoadClass.Local, 6f, a0, a1);
                var r2 = MakeRoad(2, RoadClass.Local, 6f, b0, b1);
                Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { r1, r2 }).Count, Is.EqualTo(expectedCount));
            }
            CheckCross(new(50, 50), new(70, 50), new(51.0f, 40), new(51.0f, 60), 3);
            CheckCross(new(50, 50), new(70, 50), new(51.3f, 40), new(51.3f, 60), 4);
            CheckCross(new(50, 50), new(70, 50), new(69.0f, 40), new(69.0f, 60), 3);
            CheckCross(new(50, 50), new(70, 50), new(68.7f, 40), new(68.7f, 60), 4);
            // Reverse road order tests pj[0] & pj[^1] on L134!
            CheckCross(new(51.0f, 40), new(51.0f, 60), new(50, 50), new(70, 50), 3);
            CheckCross(new(69.0f, 40), new(69.0f, 60), new(50, 50), new(70, 50), 3);
            // Reversed-coord diagonal AABB crossing (b0.x > b1.x and b0.y > b1.y) + 4-side AABB misses (L130-131)
            CheckCross(new(50, 50), new(70, 70), new(70, 50), new(50, 70), 4);
            CheckCross(new(50, 50), new(60, 60), new(45, 50), new(48, 60), 2); // maxB.x < minAx - 1.5
            CheckCross(new(50, 50), new(60, 60), new(62, 50), new(65, 60), 2); // minB.x > maxAx + 1.5
            CheckCross(new(50, 50), new(60, 60), new(50, 45), new(60, 48), 2); // maxB.y < minAz - 1.5
            CheckCross(new(50, 50), new(60, 60), new(50, 62), new(60, 65), 2); // minB.y > maxAz + 1.5

            // 2. checkedPairs dedup across multiple shared grid cells (kills L113 << 32 | hi!)
            var longA = MakeRoad(10, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(100, 100));
            var longB = MakeRoad(11, RoadClass.Local, 6f, new Vector2(0, 100), new Vector2(100, 0));
            var longC = MakeRoad(12, RoadClass.Local, 6f, new Vector2(20, 0), new Vector2(20, 100));
            var split3 = RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { longA, longB, longC });
            Assert.That(split3.Count, Is.EqualTo(9)); // each road crosses the other 2 once -> 3 + 3 + 3 = 9!

            // 3. DeduplicateParallelOverlaps t in [-0.02..1.02] boundary (L74)
            var hw = MakeRoad(20, RoadClass.Highway, 10f, new Vector2(20, 0), new Vector2(40, 0));
            var justBefore = MakeRoad(21, RoadClass.Local, 6f, new Vector2(18.0f, 1f), new Vector2(21.6f, 1f)); // mid x=19.8 -> t=-0.01 (in [-0.02..1.02] -> dropped!)
            var farBefore = MakeRoad(22, RoadClass.Local, 6f, new Vector2(4.0f, 1f), new Vector2(10.0f, 1f));   // mid x=7, dist=13 > lim=6.88 -> kept!
            var farAfter = MakeRoad(23, RoadClass.Local, 6f, new Vector2(50.0f, 1f), new Vector2(56.0f, 1f));   // mid x=53, dist=13 > lim=6.88 -> kept!
            var dRes = RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { hw, justBefore, farBefore, farAfter });
            Assert.That(dRes.Count, Is.EqualTo(3));

            // 4. DeduplicateShortVertices at non-zero (50, 50) (kills L245 src[p] + dst[^1]!)
            var nz = MakeRoad(30, RoadClass.Local, 6f, new(50, 50), new(50.8f, 50), new(55, 50), new(59.2f, 50), new(60, 50));
            RoadNetworkConditioner.MutationDeduplicateShortVertices(new List<RoadPolyline> { nz }, 1.0f);
            Assert.That(nz.pointsXZ.Count, Is.EqualTo(3));
            Assert.That(nz.pointsXZ[1].x, Is.EqualTo(55f));

            // 5. HasCoincidentKeptEdge: MathF.Max(hw=6, m.Hw=3)+2.5 = 8.5 -> midDist=7.0 dropped, 9.0 kept (kills L221-222 Max->Min & +2.5->-2.5!)
            var wideArt = MakeRoad(40, RoadClass.Highway, 12f, new(50, 50), new(70, 50), new(90, 50)); // hw=6
            var mid7 = MakeRoad(41, RoadClass.Arterial, 6f, new(50, 50), new(70, 57f), new(90, 50));   // hw=3, dist=7 < 8.5 -> dropped!
            var mid9 = MakeRoad(42, RoadClass.Arterial, 6f, new(50, 50), new(70, 59f), new(90, 50));   // hw=3, dist=9 > 8.5 -> kept!
            var revBadEnd = MakeRoad(43, RoadClass.Local, 6f, new(90, 50), new(70, 51f), new(50, 60f)); // a==m.B, b!=m.A -> kept!
            Assert.That(RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(new List<RoadPolyline> { wideArt, mid7, mid9, revBadEnd }, null).Count, Is.EqualTo(3));

            // 6. BuildWeldedHubMembers & SyncWeldedHubs: wide road (w=12->hw=6) + narrow road (w=4->hw=2.4) at BOTH start & end hubs -> kills L297-299 & L313!
            var hubBldg = new List<WorldSimBuildingMeta> { new() { X = 20f, Z = 20f, Width = 4f, Depth = 4f, YawRad = 0f } };
            // Clear with hw=6: 2 + 6*0.62 + 1.40 = 7.12m (vs hw=2.4 -> 4.888m)!
            var narrowEnd = MakeRoad(50, RoadClass.Local, 4f, new(20, 0), new(20, 22));    // end at (20,22)
            var wideStart = MakeRoad(51, RoadClass.Highway, 12f, new(20, 22), new(20, 45)); // start at (20,22) updates sa.MaxHalfW to 6!
            RoadNetworkConditioner.MutationPushClearOfBuildings(new List<RoadPolyline> { narrowEnd, wideStart }, hubBldg);
            Assert.That(narrowEnd.pointsXZ[^1].y, Is.EqualTo(27.12f).Within(0.08f));
            Assert.That(wideStart.pointsXZ[0].y, Is.EqualTo(27.12f).Within(0.08f));

            // Reverse so wide road meets at its END (sb.MaxHalfW updated on L299!)
            var narrowStart = MakeRoad(52, RoadClass.Local, 4f, new(20, 22), new(20, 45));
            var wideEnd = MakeRoad(53, RoadClass.Highway, 12f, new(20, 0), new(20, 22));
            RoadNetworkConditioner.MutationPushClearOfBuildings(new List<RoadPolyline> { narrowStart, wideEnd }, hubBldg);
            Assert.That(narrowStart.pointsXZ[0].y, Is.EqualTo(27.12f).Within(0.08f));
        }
    }
}
