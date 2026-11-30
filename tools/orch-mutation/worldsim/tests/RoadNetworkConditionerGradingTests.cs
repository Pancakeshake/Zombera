using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace OrchMutation.WorldSim.Tests
{
    [TestFixture]
    public sealed class RoadNetworkConditionerGradingTests
    {
        private static RoadPolyline MakeRoad(int id, RoadClass cls, float width, params Vector2[] pts) =>
            new() { id = id, roadClass = cls, widthMeters = width, pointsXZ = new List<Vector2>(pts), profileY = new List<float>() };

        [Test]
        public void DeduplicateParallelOverlaps_ClassLengthAngleDistanceAndIdPreservation()
        {
            // Single road early exit
            var single = new List<RoadPolyline> { MakeRoad(7, RoadClass.Local, 6f, Vector2.zero, new Vector2(10, 0)) };
            Assert.That(RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(single).Count, Is.EqualTo(1));

            // Highway(5m hw) vs parallel Local(3m hw): lim = (5+3)*0.86 = 6.88m!
            // At y=6.5 (<6.88) dropped; at y=7.2 (>=6.88) kept; angled 45 deg (dot=0.707 < 0.78) kept!
            var hw = MakeRoad(1, RoadClass.Highway, 10f, new Vector2(0, 0), new Vector2(30, 0));
            var closeDup = MakeRoad(2, RoadClass.Local, 6f, new Vector2(0, 6.5f), new Vector2(30, 6.5f));
            var farPar = MakeRoad(3, RoadClass.Local, 6f, new Vector2(0, 7.2f), new Vector2(30, 7.2f));
            var angled = MakeRoad(4, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(20, 20));
            var partial = MakeRoad(5, RoadClass.Arterial, 8f, new Vector2(0, 2f), new Vector2(30, 2f), new Vector2(30, 22f));

            var res = RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { closeDup, farPar, angled, hw, partial });
            Assert.That(res[0].id, Is.EqualTo(1)); // Highest class emitted first preserves src.id!
            Assert.That(res.Exists(r => r.roadClass == RoadClass.Local && MathF.Abs(r.pointsXZ[0].y - 6.5f) < 0.2f), Is.False);
            Assert.That(res.Exists(r => r.roadClass == RoadClass.Local && MathF.Abs(r.pointsXZ[0].y - 7.2f) < 0.2f), Is.True);
            Assert.That(res.Exists(r => r.roadClass == RoadClass.Local && r.pointsXZ[^1].y > 18f), Is.True);
            Assert.That(res.Exists(r => r.roadClass == RoadClass.Arterial && r.pointsXZ[^1].y > 20f), Is.True);

            // Same-class tie-break keeps LONGER road over shorter overlapping road
            var shortL = MakeRoad(10, RoadClass.Local, 6f, new Vector2(100, 0), new Vector2(115, 0));
            var longL = MakeRoad(11, RoadClass.Local, 6f, new Vector2(100, 1f), new Vector2(140, 1f));
            var resTie = RoadNetworkConditioner.MutationDeduplicateParallelOverlaps(new List<RoadPolyline> { shortL, longL });
            Assert.That(resTie.Count, Is.EqualTo(1));
            Assert.That(resTie[0].id, Is.EqualTo(11));
        }

        [Test]
        public void SplitMidSpanCrossings_AndTryIntersect2D_CoversXCrossingTJointAABBAndParallel()
        {
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(
                new Vector2(0, 0), new Vector2(10, 0), new Vector2(5, -5), new Vector2(5, 5),
                out var t, out var u, out var hit), Is.True);
            Assert.That(t, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(u, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(hit.x, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(hit.y, Is.EqualTo(0f).Within(1e-4f));

            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(
                new Vector2(0, 0), new Vector2(10, 0), new Vector2(0, 2), new Vector2(10, 2), out _, out _, out _), Is.False);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(
                new Vector2(0, 0), new Vector2(2, 0), new Vector2(5, -5), new Vector2(5, 5), out _, out _, out _), Is.False);
            Assert.That(RoadNetworkConditioner.MutationTryIntersect2D(
                new Vector2(0, 0), new Vector2(10, 0), new Vector2(5, 2), new Vector2(5, 8), out _, out _, out _), Is.False);

            // X-crossing splits both -> 4 roads
            var rA = MakeRoad(1, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(30, 0));
            var rB = MakeRoad(2, RoadClass.Local, 6f, new Vector2(15, -15), new Vector2(15, 15));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { rA, rB }).Count, Is.EqualTo(4));

            // T-junction (endpoint of stem hits middle of trunk) splits trunk ONLY -> 3 roads!
            var trunk = MakeRoad(3, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(30, 0));
            var stem = MakeRoad(4, RoadClass.Local, 6f, new Vector2(15, 0), new Vector2(15, 15));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { trunk, stem }).Count, Is.EqualTo(3));

            // Disjoint segments in same grid bucket test AABB skips (both X and Z)
            var d1 = MakeRoad(5, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(5, 0));
            var d2 = MakeRoad(6, RoadClass.Local, 6f, new Vector2(10, 0), new Vector2(15, 0));
            var d3 = MakeRoad(7, RoadClass.Local, 6f, new Vector2(0, 10), new Vector2(5, 10));
            Assert.That(RoadNetworkConditioner.MutationSplitMidSpanCrossings(new List<RoadPolyline> { d1, d2, d3 }).Count, Is.EqualTo(3));
        }

        [Test]
        public void RemoveDuplicateAndLoopEdges_CoversSelfLoopsCoincidentForwardReverseAndDetourLimits()
        {
            // Width tie-break keeps wider Arterial (10m) over narrower Arterial (7m)
            var wideArt = MakeRoad(1, RoadClass.Arterial, 10f, new Vector2(0, 0), new Vector2(15, 0), new Vector2(30, 0));
            var thinArt = MakeRoad(2, RoadClass.Arterial, 7f, new Vector2(0.5f, 0.2f), new Vector2(15, 0.5f), new Vector2(29.8f, 0.1f));
            // Reversed coincident local edge
            var dupRev = MakeRoad(3, RoadClass.Local, 6f, new Vector2(30.1f, 0.1f), new Vector2(15, 0.5f), new Vector2(0.1f, 0.1f));
            // Local detour <= 45m with midpoint offset 10m (<= 14m) -> pruned!
            var localDetour = MakeRoad(4, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(15, 10f), new Vector2(30, 0));
            // Wide bow (> 14m) -> kept!
            var wideBow = MakeRoad(5, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(15, 18f), new Vector2(30, 0));
            // Self-loops: <35 pruned, 35..62 no building pruned, 35..62 with building kept, >=62 kept
            var tinyLoop = MakeRoad(6, RoadClass.Local, 6f, new Vector2(100, 0), new Vector2(108, 0), new Vector2(108, 8), new Vector2(100, 0));
            var midNoBldg = MakeRoad(7, RoadClass.Local, 6f, new Vector2(200, 0), new Vector2(212, 0), new Vector2(212, 12), new Vector2(200, 12), new Vector2(200, 0));
            var midWithBldg = MakeRoad(8, RoadClass.Local, 6f, new Vector2(300, 0), new Vector2(312, 0), new Vector2(312, 12), new Vector2(300, 12), new Vector2(300, 0));
            var bigLoop = MakeRoad(9, RoadClass.Local, 6f, new Vector2(400, 0), new Vector2(430, 0), new Vector2(430, 30), new Vector2(400, 30), new Vector2(400, 0));
            var bldgs = new List<WorldSimBuildingMeta> { new() { X = 315f, Z = 6f, Width = 6f, Depth = 6f } };

            var res = RoadNetworkConditioner.MutationRemoveDuplicateAndLoopEdges(
                new List<RoadPolyline> { thinArt, wideArt, dupRev, localDetour, wideBow, tinyLoop, midNoBldg, midWithBldg, bigLoop }, bldgs);
            Assert.That(res.Exists(r => r.id == 1), Is.True);
            Assert.That(res.Exists(r => r.id == 2), Is.False);
            Assert.That(res.Exists(r => r.id == 3), Is.False);
            Assert.That(res.Exists(r => r.id == 4), Is.False);
            Assert.That(res.Exists(r => r.id == 5), Is.True);
            Assert.That(res.Exists(r => r.id == 6), Is.False);
            Assert.That(res.Exists(r => r.id == 7), Is.False);
            Assert.That(res.Exists(r => r.id == 8), Is.True);
            Assert.That(res.Exists(r => r.id == 9), Is.True);
        }

        [Test]
        public void DeduplicateShortVertices_Subdivide_AndPushClearAllFourSidesPlusRotation()
        {
            var twoPt = MakeRoad(0, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(1, 0));
            RoadNetworkConditioner.MutationDeduplicateShortVertices(new List<RoadPolyline> { twoPt }, 1.35f);
            Assert.That(twoPt.pointsXZ.Count, Is.EqualTo(2));

            var shortV = MakeRoad(1, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(0.5f, 0), new Vector2(5, 0), new Vector2(9.6f, 0), new Vector2(10, 0));
            RoadNetworkConditioner.MutationDeduplicateShortVertices(new List<RoadPolyline> { shortV }, 1.35f);
            Assert.That(shortV.pointsXZ.Count, Is.EqualTo(3));

            var longR = MakeRoad(2, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(0.2f, 0), new Vector2(18f, 0), new Vector2(18.2f, 0));
            RoadNetworkConditioner.MutationSubdivideRoads(new List<RoadPolyline> { longR }, 4.5f);
            Assert.That(longR.pointsXZ.Count, Is.EqualTo(6)); // final short segment preserved!

            // Push clear on all 4 sides (+Z, -Z, +X, -X) + rotated building + welded hub + mid-segment crossing!
            var bCenter = new WorldSimBuildingMeta { X = 10f, Z = 0f, Width = 6f, Depth = 6f, YawRad = 0f };
            var bRot = new WorldSimBuildingMeta { X = 50f, Z = 0f, Width = 8f, Depth = 4f, YawRad = MathF.PI * 0.25f };

            var rPosZ = MakeRoad(3, RoadClass.Local, 6f, new Vector2(0, 1.5f), new Vector2(10, 1.5f), new Vector2(20, 1.5f)); // penZ < penX, lz > 0 -> push +Z
            var rNegZ = MakeRoad(4, RoadClass.Local, 6f, new Vector2(0, -1.5f), new Vector2(10, -1.5f), new Vector2(20, -1.5f)); // push -Z
            var rPosX = MakeRoad(5, RoadClass.Local, 6f, new Vector2(11.5f, -15), new Vector2(11.5f, 0), new Vector2(11.5f, 15)); // penX < penZ, lx > 0 -> push +X
            var rNegX = MakeRoad(6, RoadClass.Local, 6f, new Vector2(8.5f, -15), new Vector2(8.5f, 0), new Vector2(8.5f, 15));   // push -X
            var rMidCross = MakeRoad(7, RoadClass.Local, 6f, new Vector2(40f, 0f), new Vector2(60f, 0f)); // endpoints clear, mid-segment hits bRot!
            var hubA = MakeRoad(8, RoadClass.Local, 6f, new Vector2(0, 0), new Vector2(10, 0.5f));
            var hubB = MakeRoad(9, RoadClass.Local, 6f, new Vector2(10, 0.5f), new Vector2(20, 0));

            RoadNetworkConditioner.MutationPushClearOfBuildings(
                new List<RoadPolyline> { rPosZ, rNegZ, rPosX, rNegX, rMidCross, hubA, hubB },
                new List<WorldSimBuildingMeta> { bCenter, bRot });

            Assert.That(rPosZ.pointsXZ[1].y, Is.GreaterThan(6.0f));
            Assert.That(rNegZ.pointsXZ[1].y, Is.LessThan(-6.0f));
            Assert.That(rPosX.pointsXZ[1].x, Is.GreaterThan(16.0f));
            Assert.That(rNegX.pointsXZ[1].x, Is.LessThan(4.0f));
            Assert.That(Vector2.Distance(hubA.pointsXZ[^1], hubB.pointsXZ[0]), Is.LessThan(0.01f));
            Assert.That(MathF.Abs(rMidCross.pointsXZ[0].y) + MathF.Abs(rMidCross.pointsXZ[1].y), Is.GreaterThan(0.5f));
        }

        [Test]
        public void SolveTerrainConformingGrades_SharedHubAveragingSlopeClampAndEndpointClamp()
        {
            const int w = 24, h = 24;
            var heights = new float[w * h];
            for (var z = 0; z < h; z++)
            for (var x = 0; x < w; x++)
                heights[z * w + x] = x < 10 ? 10f : (x == 10 ? 14f : 18f);
            var terrain = new WorldTerrainSampler(heights, w, h, 2f, 0f, 0f);

            var r1 = MakeRoad(1, RoadClass.Local, 6f,
                new Vector2(6, 10), new Vector2(10, 10), new Vector2(14, 10), new Vector2(18, 10), new Vector2(22, 10), new Vector2(26, 10));
            var r2 = MakeRoad(2, RoadClass.Local, 6f,
                new Vector2(26, 10), new Vector2(30, 10), new Vector2(34, 10));
            RoadNetworkConditioner.MutationSolveTerrainConformingGrades(new List<RoadPolyline> { r1, r2 }, terrain);

            Assert.That(r1.profileY.Count, Is.EqualTo(6));
            Assert.That(r2.profileY[0], Is.EqualTo(18.08f).Within(0.05f));
            Assert.That(r1.profileY[^1], Is.InRange(17.75f, 18.10f));
            for (var i = 0; i < r1.pointsXZ.Count; i++)
            {
                var ty = terrain.Sample(r1.pointsXZ[i].x, r1.pointsXZ[i].y);
                Assert.That(r1.profileY[i], Is.InRange(ty - 0.19f, ty + 0.44f));
            }

            // ClampEndpointGrade: upper clamp, lower clamp, inside band, and lo > hi fallback
            Assert.That(RoadNetworkConditioner.MutationClampEndpointGrade(new Vector2(0, 0), new Vector2(2, 0), 12f, 10f, 10f), Is.EqualTo(10.36f).Within(1e-3f));
            Assert.That(RoadNetworkConditioner.MutationClampEndpointGrade(new Vector2(0, 0), new Vector2(2, 0), 8f, 10f, 10f), Is.EqualTo(9.82f).Within(1e-3f));
            Assert.That(RoadNetworkConditioner.MutationClampEndpointGrade(new Vector2(0, 0), new Vector2(2, 0), 10.1f, 10f, 10f), Is.EqualTo(10.1f).Within(1e-3f));
            Assert.That(RoadNetworkConditioner.MutationClampEndpointGrade(new Vector2(0, 0), new Vector2(2, 0), 20f, 15f, 10f), Is.EqualTo(10.43f).Within(1e-3f));
        }
    }
}
