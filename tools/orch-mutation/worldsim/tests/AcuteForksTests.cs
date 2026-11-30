using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ZomberaOrchHub.WorldSim;

namespace OrchMutation.WorldSim.Tests
{
    [TestFixture]
    public sealed class AcuteForksTests
    {
        [Test]
        public void IsAcuteJunctionFillet_ExactBoundaryAt053()
        {
            Assert.That(RoadMeshStreamBuilder.MutationIsAcuteJunctionFillet(new Vector2(1f, 0f), new Vector2(0.531f, MathF.Sqrt(1f - 0.531f * 0.531f))), Is.True);
            Assert.That(RoadMeshStreamBuilder.MutationIsAcuteJunctionFillet(new Vector2(1f, 0f), new Vector2(0.529f, MathF.Sqrt(1f - 0.529f * 0.529f))), Is.False);
            Assert.That(RoadMeshStreamBuilder.MutationIsAcuteJunctionFillet(new Vector2(1f, 0f), new Vector2(-1f, 0f)), Is.False);
        }

        [Test]
        public void ResolveRoadAcuteForkSides_PicksTightestAcuteLeftRightAndHandlesInvalidJunctions()
        {
            var startPartners = new[]
            {
                new Vector2(0.64f, 0.77f),
                new Vector2(0.87f, 0.50f),
                new Vector2(0.77f, -0.64f),
                new Vector2(-1f, 0.1f)
            };
            var endPartners = new[] { new Vector2(-0.85f, -0.52f), new Vector2(-0.80f, 0.60f) };

            var res = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                new Vector2(0f, 0f), new Vector2(50f, 0f), startPartners, endPartners);
            Assert.That(res.LeftStart, Is.EqualTo(11));
            Assert.That(res.RightStart, Is.EqualTo(12));
            Assert.That(res.LeftEnd, Is.EqualTo(21));
            Assert.That(res.RightEnd, Is.EqualTo(20));

            // Out-of-bounds junction indices or missing self arm return -1
            var badIdx = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                Vector2.zero, new Vector2(50f, 0f), startPartners, endPartners, startJunc: -1, endJunc: 9);
            Assert.That(badIdx, Is.EqualTo((-1, -1, -1, -1)));

            var noSelf = RoadMeshStreamBuilder.MutationResolveRoadAcuteForkSides(
                Vector2.zero, new Vector2(50f, 0f), startPartners, endPartners, includeSelfArm: false);
            Assert.That(noSelf, Is.EqualTo((-1, -1, -1, -1)));
        }

        [Test]
        public void IsInAcuteForkTrimZone_ChecksReachClearanceOtherRoadAndDegenerateSegment()
        {
            var segs = new[]
            {
                (99, new Vector2(0f, 0f), new Vector2(40f, 0f), 10f), // Wrong RoadIdx must be skipped!
                (10, new Vector2(0f, 0f), new Vector2(30f, 0f), 2f),
                (20, new Vector2(80f, 0f), new Vector2(80f, 0f), 2f)  // Zero-length segment tests l2 <= 1e-5!
            };

            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(5f, 3f), 5f, 100f, -1, -1, segs), Is.False);
            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(10f, 6.7f), 28.0f, 100f, 10, -1, segs), Is.True);  // clear=4.7 < 4.75, dist=28 <= 28
            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(10f, 6.7f), 28.1f, 100f, 10, -1, segs), Is.False); // dist > 28
            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(10f, 6.8f), 10f, 100f, 10, -1, segs), Is.False);   // clear=4.8 >= 4.75
            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(80f, 6.5f), 72.0f, 100f, -1, 20, segs), Is.True);  // end dist=28, clear=4.5 < 4.75
            Assert.That(RoadMeshStreamBuilder.MutationIsInAcuteForkTrimZone(new Vector2(80f, 6.5f), 71.9f, 100f, -1, 20, segs), Is.False); // end dist=28.1 > 28
        }

        [Test]
        public void EmitAcuteForkBullnose_VerifiesExactGeometryColorsHeightsAndOpposingSnap()
        {
            var nose = new AcuteStationSpec
            {
                SelfPt = new Vector2(0f, 0f), OppPt = new Vector2(0f, 3.0f),
                SegDir = new Vector2(4f, 0.5f).normalized,
                YSelf = 10.0f, YOpp = 11.0f, SignedGap = 3.0f, OppRoadIdx = 1, OppIsRoad = true
            };
            var next = new AcuteStationSpec
            {
                SelfPt = new Vector2(4f, 0.5f), OppPt = new Vector2(4f, 2.5f),
                YSelf = 10.0f, YOpp = 11.0f, SignedGap = 2.0f, OppRoadIdx = 1, OppIsRoad = true
            };

            // Sidewalk bullnose without snap: parallel rays -> 10-seg Bezier (50 tris) + 2 seam tris = 52 tris!
            var vSw = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nose, next, true, true, null, 0f, 0f, false, false, false, out var tip);
            Assert.That(vSw.Count / 27, Is.EqualTo(52));
            Assert.That(tip.x, Is.GreaterThan(0.80f));
            Assert.That(tip.y, Is.EqualTo(1.5f).Within(1e-3f));
            // Check min/max Y spans [10.0, 11.0 + CurbLip] and watertight seamA offset (-0.06 along dirA)
            var maxYSw = MaxStride(vSw, 1, 9);
            var minXSw = MinStride(vSw, 0, 9);
            Assert.That(maxYSw, Is.GreaterThan(11.10f));
            Assert.That(minXSw, Is.LessThan(-0.04f));

            // Converging rays (|denom| > 0.12) trigger circular-arc splitter island outline!
            var noseConv = new AcuteStationSpec
            {
                SelfPt = new Vector2(0f, 0f), OppPt = new Vector2(0f, 3.0f),
                SegDir = new Vector2(0.95f, 0.3122f), YSelf = 10f, YOpp = 10f, SignedGap = 3.0f, OppRoadIdx = 1, OppIsRoad = true
            };
            var nextConv = new AcuteStationSpec
            {
                SelfPt = new Vector2(3.8f, 1.25f), OppPt = new Vector2(3.8f, 1.75f),
                SegDir = new Vector2(0.95f, 0.3122f), YSelf = 10f, YOpp = 10f, SignedGap = 0.5f, OppRoadIdx = 1, OppIsRoad = true
            };
            var vConv = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(noseConv, nextConv, true, true, null, 0f, 0f, false, false, false, out var tipConv);
            Assert.That(vConv.Count / 27, Is.GreaterThanOrEqualTo(42));
            Assert.That(tipConv.x, Is.GreaterThan(1.0f));
            Assert.That(tipConv.y, Is.EqualTo(1.5f).Within(0.15f));

            // No-sidewalk bullnose has lower top height (+0.03 instead of CurbLipHeightM)
            var vNoSw = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nose, next, false, false, null, 0f, 0f, false, false, false, out _);
            Assert.That(MaxStride(vNoSw, 1, 9), Is.EqualTo(11.03f).Within(1e-3f));

            // Opposing snap on Right side (CapAtB=true) pulls pB to (0.5, 3.5) and YRight=12.5!
            var vSnapR = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nose, next, true, true, new Vector2(0.5f, 3.5f), 11.5f, 12.5f, true, true, false, out var tipR);
            Assert.That(vSnapR.Count / 27, Is.EqualTo(52));
            Assert.That(tipR.y, Is.GreaterThan(tip.y + 0.05f));
            Assert.That(MaxStride(vSnapR, 1, 9), Is.GreaterThan(12.60f));

            // Suppressed opposing road ignores snap!
            var vSup = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nose, next, true, true, new Vector2(0.5f, 3.5f), 11.5f, 12.5f, true, true, true, out var tipSup);
            Assert.That(tipSup.y, Is.EqualTo(tip.y).Within(1e-3f));

            // Guard checks: narrow (< 1.40), wide boundary (<= 7.05 vs > 7.05), non-road
            var narrow = new AcuteStationSpec { SelfPt = Vector2.zero, OppPt = new Vector2(0f, 1.39f), SignedGap = 1.39f, OppIsRoad = true };
            Assert.That(RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(narrow, next, true, true, null, 0f, 0f, false, false, false, out _).Count, Is.EqualTo(0));
            var wide = new AcuteStationSpec { SelfPt = Vector2.zero, OppPt = new Vector2(0f, 7.11f), SegDir = Vector2.right, SignedGap = 7.11f, OppIsRoad = true };
            Assert.That(RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(wide, next, true, true, null, 0f, 0f, false, false, false, out _).Count, Is.EqualTo(0));
            var nonRoad = new AcuteStationSpec { SelfPt = Vector2.zero, OppPt = new Vector2(0f, 3.0f), SignedGap = 3.0f, OppIsRoad = false };
            Assert.That(RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(nonRoad, next, true, true, null, 0f, 0f, false, false, false, out _).Count, Is.EqualTo(0));
        }

        [Test]
        public void TryEmitPaintedGoreV_VerifiesTrimmingApexClosingOpenVChevronsAndVertexBounds()
        {
            // 1. Converging wedge with bullnose trim, sloped heights (YSelf=10, YOpp=11), wide enough for chevrons!
            var run = new List<AcuteStationSpec>();
            for (var k = 0; k <= 8; k++)
            {
                var x = k * 2.0f;
                var halfGap = 2.2f - k * 0.27f; // 4.4m -> 0.08m (converges past halfGore<=0.04 at k=7!)
                run.Add(new AcuteStationSpec
                {
                    SelfPt = new Vector2(x, -halfGap), OppPt = new Vector2(x, halfGap),
                    OutN = new Vector2(0f, 1f), SegDir = new Vector2(1f, 0f),
                    YSelf = 10f + k * 0.1f, YOpp = 11f + k * 0.1f, SignedGap = halfGap * 2f,
                    OppRoadIdx = 1, OppIsRoad = true, IsPrimaryTaper = true
                });
            }

            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(run, true, false, new Vector2(1.5f, 0f), out var verts), Is.True);
            Assert.That(verts.Count / 27, Is.GreaterThan(28));
            // Verify gore starts ahead of noseTip (x=1.5 + 0.25 = 1.75) and paints white (0.89, 0.90, 0.91)
            Assert.That(MinStride(verts, 0, 9), Is.GreaterThan(1.5f));
            Assert.That(verts[6], Is.EqualTo(0.89f).Within(1e-3f));
            Assert.That(verts[7], Is.EqualTo(0.90f).Within(1e-3f));
            Assert.That(verts[8], Is.EqualTo(0.91f).Within(1e-3f));

            // Reversed order (endAtNose=true) produces identical tri count
            var rev = new List<AcuteStationSpec>(run);
            rev.Reverse();
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(rev, false, true, new Vector2(1.5f, 0f), out var vRev), Is.True);
            Assert.That(vRev.Count, Is.EqualTo(verts.Count));

            // 2. Open-end closing: prevHalf in (0.05..1.25] adds extra apex extension; prevHalf > 1.25 does NOT!
            var openNarrow = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -1.5f), OppPt = new Vector2(0, 1.5f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -1.0f), OppPt = new Vector2(4, 1.0f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 2.0f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(openNarrow, false, false, Vector2.zero, out var vOpen), Is.True);
            Assert.That(MaxStride(vOpen, 0, 9), Is.GreaterThan(4.8f)); // Extended into smooth V-point past x=4!

            var openWide = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -2.0f), OppPt = new Vector2(0, 2.0f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 4.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -1.9f), OppPt = new Vector2(4, 1.9f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 3.8f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(openWide, false, false, Vector2.zero, out var vWide), Is.True);
            Assert.That(MaxStride(vWide, 0, 9), Is.LessThan(4.25f)); // prevHalf=1.62 > 1.25 -> NO synthetic V-point!

            // 3. Narrow gore (span < 1.70m, maxGap >= 1.01m) emits borders ONLY (no chevrons!)
            var borderOnly = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -0.60f), OppPt = new Vector2(0, 0.60f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 1.20f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -0.55f), OppPt = new Vector2(4, 0.55f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 1.10f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(borderOnly, false, false, Vector2.zero, out var vBorder), Is.True);
            Assert.That(vBorder.Count / 27, Is.EqualTo(8)); // 2 borders * 2 segments * 2 tris = 8 tris (0 chevrons!)

            // 4. Reject too-narrow or single-station runs
            var tiny = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -0.4f), OppPt = new Vector2(0, 0.4f), SignedGap = 0.8f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -0.3f), OppPt = new Vector2(4, 0.3f), SignedGap = 0.6f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(tiny, false, false, Vector2.zero, out _), Is.False);
        }

        private static float MinStride(List<float> v, int off, int stride)
        {
            var m = float.MaxValue;
            for (var i = off; i < v.Count; i += stride) if (v[i] < m) m = v[i];
            return m;
        }

        private static float MaxStride(List<float> v, int off, int stride)
        {
            var m = float.MinValue;
            for (var i = off; i < v.Count; i += stride) if (v[i] > m) m = v[i];
            return m;
        }
    }
}
