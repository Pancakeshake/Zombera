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
    public sealed class WorldSimRound3PrecisionTests
    {
        private static JsonElement ParseJson(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        private static RoadPolyline MakeRoad(int id, RoadClass cls, float width, params Vector2[] pts) =>
            new() { id = id, roadClass = cls, widthMeters = width, pointsXZ = new List<Vector2>(pts), profileY = new List<float>() };

        [Test]
        public void SpireSmoothing_All4HaloDirectionsDeepPitClampAndSmallRectLock()
        {
            const int w = 17, h = 17;
            var raw = new float[w * h];
            var cur = new float[w * h];
            var urban = new float[w * h];
            urban[8 * w + 8] = 1f;
            cur[8 * w + 8] = 1f;

            var dist = TerrainRoadLotGrader.MutationBuildGradedHaloDistance(cur, raw, urban, w, h);
            Assert.That(dist[8 * w + 7], Is.EqualTo(1));  // -1 (W)
            Assert.That(dist[8 * w + 9], Is.EqualTo(1));  // +1 (E)
            Assert.That(dist[7 * w + 8], Is.EqualTo(1));  // -w (S)
            Assert.That(dist[9 * w + 8], Is.EqualTo(1));  // +w (N)
            Assert.That(dist[8 * w + 2], Is.EqualTo(6));
            Assert.That(dist[2 * w + 8], Is.EqualTo(6));
            Assert.That(dist[14 * w + 8], Is.EqualTo(6));
            Assert.That(dist[8 * w + 14], Is.EqualTo(6));

            // Deep pit (cur = 5f, neighbors = 10f -> maxDiff = maxN - cur = 5 > maxStep, clamped up to lo = maxN - maxStep)
            var h5 = new float[25];
            var hd5 = new sbyte[25];
            Array.Fill(h5, 10f);
            Array.Fill(hd5, (sbyte)2);
            var k = 12;
            h5[k] = 5.0f;
            var pitNext = TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h5, hd5, k, 0.5f, 5, 1.0f);
            // avg8=10, lap=-5, isSteep=true, hd<=3 -> effW=0.85, next=5+5*0.58*0.85=7.465, lo=9.0 -> next += (9-7.465)*0.72*0.85
            var expNext = 5.0f + 5.0f * (0.58f * 0.85f);
            expNext += (9.0f - expNext) * (0.72f * 0.85f);
            Assert.That(pitNext, Is.EqualTo(expNext).Within(1e-3f));

            // Tiny valid building (rw=0.2, rd=0.2 > 0.1) MUST lock its cell!
            var smallB = ParseJson(@"{""buildings"":[{""rect"":[10,10,0.2,0.2]}]}");
            var locked = TerrainRoadLotGrader.MutationBuildLockedRoadAndPadMask(smallB, new float[w * h], w, h, 2f, 0f, 0f);
            Assert.That(locked[5 * w + 5], Is.True);
        }

        [Test]
        public void AcuteForks_VerifiesReversedWindingInnerCurbInterpolatedSnapYAndGoreGeometry()
        {
            // 1. Reversed pA/pB flips inN sign so inner curb STILL points inward toward backCtr (parallel fallback with explicit SegDir)!
            var noseFwd = new AcuteStationSpec { SelfPt = new Vector2(0, 0), OppPt = new Vector2(0, 3), SegDir = new Vector2(1, 0), YSelf = 10, YOpp = 10, SignedGap = 3, OppRoadIdx = 1, OppIsRoad = true };
            var noseRev = new AcuteStationSpec { SelfPt = new Vector2(0, 3), OppPt = new Vector2(0, 0), SegDir = new Vector2(-1, 0), YSelf = 10, YOpp = 10, SignedGap = 3, OppRoadIdx = 1, OppIsRoad = true };
            var nextFwd = new AcuteStationSpec { SelfPt = new Vector2(4, 0), OppPt = new Vector2(4, 3), SegDir = new Vector2(1, 0), YSelf = 10, YOpp = 10, SignedGap = 3, OppRoadIdx = 1, OppIsRoad = true };
            var nextRev = new AcuteStationSpec { SelfPt = new Vector2(4, 3), OppPt = new Vector2(4, 0), SegDir = new Vector2(1, 0), YSelf = 10, YOpp = 10, SignedGap = 3, OppRoadIdx = 1, OppIsRoad = true };

            var vFwd = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(noseFwd, nextFwd, false, false, null, 0, 0, false, false, false, out var tipF);
            var vRev = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(noseRev, nextRev, false, false, null, 0, 0, false, false, false, out var tipR);
            Assert.That(vFwd.Count, Is.EqualTo(vRev.Count));
            Assert.That(tipF.x, Is.EqualTo(Math.Clamp(3f * 0.68f, 1.25f, 3.20f) * 0.5f).Within(1e-3f));
            Assert.That(tipR.x, Is.EqualTo(tipF.x).Within(1e-3f));
            // Verify Bezier arc mid-curb vertex X is strictly less than tipF.x (inner inset points inward!)
            var seg5Base = 5 * 15 * 9;
            var arc5X = vFwd[seg5Base + 0];
            var inner5X = vFwd[seg5Base + 6 * 9 + 9];
            Assert.That(arc5X, Is.EqualTo(tipF.x).Within(1e-3f));
            Assert.That(inner5X, Is.LessThan(arc5X - 0.15f));
            Assert.That(vRev[seg5Base + 6 * 9 + 9], Is.LessThan(tipR.x - 0.15f));

            // 2. Interpolated opposing snap Y on Left (t=0.4: 10 + 4*0.4 = 11.6) AND Right (t=0.6: 20 + 4*0.6 = 22.4)!
            var vSnapL = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(noseFwd, nextFwd, false, false, new Vector2(0.2f, 3.2f), 10f, 14f, false, false, false, out _, snapT: 0.4f);
            var maxYL = MaxStride(vSnapL, 1, 9);
            Assert.That(maxYL, Is.EqualTo(11.63f).Within(1e-2f)); // 11.6 + 0.03

            var vSnapR = RoadMeshStreamBuilder.MutationEmitAcuteForkBullnose(noseFwd, nextFwd, false, false, new Vector2(0.2f, 3.2f), 20f, 24f, true, true, false, out _, snapT: 0.6f);
            var maxYR = MaxStride(vSnapR, 1, 9);
            Assert.That(maxYR, Is.EqualTo(22.43f).Within(1e-2f)); // 22.4 + 0.03

            // 3. Gore chevron midpoint forward offset & height interpolation (YSelf=10 vs YOpp=14) & k=0 narrow abort
            var k0Narrow = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -0.25f), OppPt = new Vector2(0, 0.25f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 0.5f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -1.5f), OppPt = new Vector2(4, 1.5f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 10, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(k0Narrow, false, false, Vector2.zero, out _), Is.False);

            // Single primary station returns false
            var onePrim = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -1.5f), OppPt = new Vector2(0, 1.5f), SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(4, -1.5f), OppPt = new Vector2(4, 1.5f), SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = false }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(onePrim, false, false, Vector2.zero, out _), Is.False);

            // Wide gore with sloped height across YSelf=10 -> YOpp=14 and duplicate station (segLen < 0.05 skipped!)
            var sloped = new List<AcuteStationSpec>
            {
                new() { SelfPt = new Vector2(0, -1.5f), OppPt = new Vector2(0, 1.5f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 14, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(0.01f, -1.5f), OppPt = new Vector2(0.01f, 1.5f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 10, YOpp = 14, SignedGap = 3.0f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(3, -1.4f), OppPt = new Vector2(3, 1.4f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 11, YOpp = 15, SignedGap = 2.8f, OppIsRoad = true, IsPrimaryTaper = true },
                new() { SelfPt = new Vector2(6, -1.3f), OppPt = new Vector2(6, 1.3f), OutN = Vector2.up, SegDir = Vector2.right, YSelf = 12, YOpp = 16, SignedGap = 2.6f, OppIsRoad = true, IsPrimaryTaper = true }
            };
            Assert.That(RoadMeshStreamBuilder.MutationTryEmitPaintedGoreV(sloped, false, false, Vector2.zero, out var vSlope), Is.True);
            Assert.That(MaxStride(vSlope, 1, 9), Is.GreaterThan(15.0f));
            Assert.That(MinStride(vSlope, 1, 9), Is.LessThan(11.0f));
        }

        [Test]
        public void RoadNetworkConditioner_ExactQuarterSamplePush_CrossingEndpointGuards_AndLaplacianSmoothing()
        {
            // 1. Mid-segment quarter-sample push asymmetry: building at x=45 (frac=0.25 of 40->60) moves pts[0] MORE than pts[1]!
            var bNearStart = new WorldSimBuildingMeta { X = 45f, Z = 0.5f, Width = 4f, Depth = 4f, YawRad = 0f };
            var segA = MakeRoad(1, RoadClass.Local, 6f, new Vector2(40, 0), new Vector2(60, 0));
            RoadNetworkConditioner.MutationPushClearOfBuildings(new List<RoadPolyline> { segA }, new List<WorldSimBuildingMeta> { bNearStart });
            Assert.That(MathF.Abs(segA.pointsXZ[0].y), Is.GreaterThan(MathF.Abs(segA.pointsXZ[1].y) + 0.1f));

            // Building at x=55 (frac=0.75 of 40->60) moves pts[1] MORE than pts[0]!
            var bNearEnd = new WorldSimBuildingMeta { X = 55f, Z = 0.5f, Width = 4f, Depth = 4f, YawRad = 0f };
            var segB = MakeRoad(2, RoadClass.Local, 6f, new Vector2(40, 0), new Vector2(60, 0));
            RoadNetworkConditioner.MutationPushClearOfBuildings(new List<RoadPolyline> { segB }, new List<WorldSimBuildingMeta> { bNearEnd });
            Assert.That(MathF.Abs(segB.pointsXZ[1].y), Is.GreaterThan(MathF.Abs(segB.pointsXZ[0].y) + 0.1f));

            // 2. DeduplicateParallelOverlaps: parallel road running BEFORE, OVERLAPPING, and AFTER a highway splits into 2 surviving runs!
            var hwMid = MakeRoad(10, RoadClass.Highway, 10f, new Vector2(20, 0), new Vector2(40, 0));
            var fullLocal = MakeRoad(11, RoadClass.Local, 6f, new Vector2(0, 1f), new Vector2(60, 1f));
            var dedup = RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { hwMid, fullLocal });
            Assert.That(dedup.Count, Is.EqualTo(3)); // hwMid + left tail [0..~20] + right tail [~40..60]!

            // 3. SplitMidSpanCrossings: crossing 0.8m (< 1.2m) from road A's END splits ONLY road B (3 roads), while 2.0m splits BOTH (4 roads)!
            var rAEnd = MakeRoad(20, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(20, 0));
            var rBHitEnd = MakeRoad(21, RoadClass.Local, 6f, new Vector2(19.2f, -10), new Vector2(19.2f, 10));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { rAEnd, rBHitEnd }).Count, Is.EqualTo(3));

            var rAMid = MakeRoad(22, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(20, 0));
            var rBHitMid = MakeRoad(23, RoadClass.Local, 6f, new Vector2(18.0f, -10), new Vector2(18.0f, 10));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { rAMid, rBHitMid }).Count, Is.EqualTo(4));

            // TryIntersect2D outside each of t<-0.005, t>1.005, u<-0.005, u>1.005
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(2, 0), new Vector2(10, 0), new Vector2(0, -5), new Vector2(0, 5), out _, out _, out _), Is.False); // t < 0
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(0, 0), new Vector2(8, 0), new Vector2(10, -5), new Vector2(10, 5), out _, out _, out _), Is.False); // t > 1
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(0, 0), new Vector2(10, 0), new Vector2(5, 2), new Vector2(5, 8), out _, out _, out _), Is.False);  // u < 0
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(new Vector2(0, 0), new Vector2(10, 0), new Vector2(5, -8), new Vector2(5, -2), out _, out _, out _), Is.False); // u > 1

            // 4. RemoveDuplicateAndLoopEdges: long local detour (len>45) kept, arterial detour on opposite side kept, short local detour (len<=45 & maxDist<=14) pruned!
            var baseArt = MakeRoad(30, RoadClass.Arterial, 8f, new Vector2(0, 0), new Vector2(20, 0), new Vector2(40, 0));
            var longLocalDetour = MakeRoad(31, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(20, 12f), new Vector2(40, 0)); // len ~46.6 > 45 -> kept!
            var artDetour = MakeRoad(32, RoadClass.Arterial, 8f, new Vector2(0, 0), new Vector2(20, -10f), new Vector2(40, 0));   // Arterial, 10m > lim=6.5 -> kept!
            var baseShort = MakeRoad(33, RoadClass.Arterial, 8f, new Vector2(100, 0), new Vector2(115, 0), new Vector2(130, 0));
            var shortLocalDetour = MakeRoad(34, RoadClass.Local, 6f, new Vector2(100, 0), new Vector2(115, 8f), new Vector2(130, 0)); // len=34 <= 45, dist=8 <= 14 -> pruned!
            var keptD = RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(
                new List<RoadPolyline> { baseArt, longLocalDetour, artDetour, baseShort, shortLocalDetour }, null);
            Assert.That(keptD.Count, Is.EqualTo(4));

            // 5. SolveTerrainConformingGrades Laplacian smoothing pulls a single-point terrain bump down toward neighbors!
            const int w = 16, h = 16;
            var heights = new float[w * h];
            Array.Fill(heights, 10f);
            heights[5 * w + 5] = 10.6f; // bump at world (11, 11)
            var terrain = new WorldTerrainSampler(heights, w, h, 2f, 0f, 0f);
            var bumpRoad = MakeRoad(40, RoadClass.Local, 6f, new Vector2(7, 11), new Vector2(9, 11), new Vector2(11, 11), new Vector2(13, 11), new Vector2(15, 11));
            RoadNetworkConditioner.MutationSolveTerrainConformingGrades(new List<RoadPolyline> { bumpRoad }, terrain);
            var bumpTy = terrain.Sample(11, 11);
            Assert.That(bumpRoad.profileY[2], Is.LessThan(bumpTy + 0.02f)); // Smoothed below raw bump+0.08!
            Assert.That(bumpRoad.profileY[2], Is.GreaterThan(10.08f));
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
