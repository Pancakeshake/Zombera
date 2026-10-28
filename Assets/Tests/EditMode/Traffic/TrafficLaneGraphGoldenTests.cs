using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Golden tests for lane-graph construction: exact counts, positions and offset geometry for
    ///     multi-point roads, the length floor, dedupe boundaries and deterministic node ids. Each case
    ///     makes one previously untested branch observable through a number, so losing that branch fails
    ///     a test instead of only changing a free-running invariant.
    /// </summary>
    [TestFixture]
    public sealed class TrafficLaneGraphGoldenTests
    {
        private static TrafficLaneGraphSettings Settings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 6f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 1.5f,
                MinimumLaneLengthMeters = 0.25f,
                LeftHandTraffic = true,
                RoadClassFilter = TrafficRoadClassFilter.All,
                // These goldens pin the offset polyline length/position around a corner, which the
                // junction-node merge intentionally shortens at each end. The merge is covered by
                // TrafficLaneGraphConnectivityTests; here the old offset geometry is the control.
                LaneEndsAtJunctionNodes = false
            };
        }

        private static RoadPolyline Road(int id, params Vector2[] points)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = RoadClass.Local,
                widthMeters = 6f,
                pointsXZ = new List<Vector2>(points)
            };
        }

        private static TrafficLane FindLane(TrafficLaneGraph graph, int roadIndex, int direction)
        {
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.RoadIndex == roadIndex && lane.Direction == direction) return lane;
            }

            Assert.Fail($"No lane for road {roadIndex} direction {direction}.");
            return null;
        }

        private static void AssertNode(TrafficLaneGraph graph, float x, float z, float tolerance = 0.01f)
        {
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var node = graph.Nodes[i];
                if (Mathf.Abs(node.Position.x - x) <= tolerance &&
                    Mathf.Abs(node.Position.z - z) <= tolerance)
                    return;
            }

            Assert.Fail($"No node near ({x}, {z}).");
        }

        private static List<RoadPolyline> LShapedRoad()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(20f, 0f), new Vector2(20f, 20f))
            };
        }

        [Test]
        public void MultiPointRoad_ProducesExactLaneAndNodeCounts()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(20f, 0f), new Vector2(20f, 20f)),
                Road(1, new Vector2(20f, 20f), new Vector2(40f, 20f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(4, graph.LaneCount);
            Assert.AreEqual(3, graph.NodeCount);
            Assert.AreEqual(0, graph.DroppedDuplicateRoadCount);
            Assert.AreEqual(37f, FindLane(graph, 0, TrafficLane.ForwardDirection).Length, 0.01f);
            Assert.AreEqual(43f, FindLane(graph, 0, TrafficLane.ReverseDirection).Length, 0.01f);
            AssertNode(graph, 0f, 0f);
            AssertNode(graph, 20f, 20f);
            AssertNode(graph, 40f, 20f);
        }

        [Test]
        public void MultiPointRoad_LaneStaysOffsetFromTheCentreline()
        {
            var graph = TrafficLaneGraphBuilder.Build(LShapedRoad(), Settings());
            Assert.AreEqual(2, graph.LaneCount);

            var forward = FindLane(graph, 0, TrafficLane.ForwardDirection);
            var point = graph.SamplePosition(forward.Id, 10f);
            // 1.5 m left of the eastbound first leg; a centreline fallback would return z == 0.
            Assert.AreEqual(10f, point.x, 0.01f);
            Assert.AreEqual(1.5f, point.z, 0.01f);
        }

        [Test]
        public void MinimumLaneLength_DropsTheInsideLaneOnly()
        {
            var settings = Settings();
            // The centreline is 20 + 20 = 40 m. The inside lane miter-cuts the corner to 37 m and the
            // outside lane runs 43 m, so a 40 m floor must keep exactly one lane, not both and not none.
            settings.MinimumLaneLengthMeters = 40f;

            var graph = TrafficLaneGraphBuilder.Build(LShapedRoad(), settings);

            Assert.AreEqual(1, graph.LaneCount);
            Assert.AreEqual(2, graph.NodeCount);
            Assert.AreEqual(43f, graph.Lanes[0].Length, 0.01f);
        }

        [Test]
        public void ContainedRoad_IsNotTreatedAsDuplicate()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(5f, 0f)),
                Road(1, new Vector2(0f, 0f), new Vector2(6f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(0, graph.DroppedDuplicateRoadCount);
            Assert.AreEqual(4, graph.LaneCount);
            Assert.AreEqual(2, graph.NodeCount);
        }

        [Test]
        public void PartiallyOverlappingClosedLoop_IsNotTreatedAsDuplicate()
        {
            // Both polylines cover the same ground, but their endpoints differ; one-sided containment
            // must not be enough to drop the straight road.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(10f, 0f), new Vector2(0f, 0f)),
                Road(1, new Vector2(10f, 0f), new Vector2(0f, 0f))
            };

            var settings = Settings();
            // This case is about whole-road dedupe; the junction pre-pass would split the loop at (10,0)
            // and make the second road a duplicate of a piece, which is a different (correct) behaviour.
            settings.SplitAtJunctions = false;
            var graph = TrafficLaneGraphBuilder.Build(roads, settings);

            Assert.AreEqual(0, graph.DroppedDuplicateRoadCount);
            Assert.AreEqual(4, graph.LaneCount);
            Assert.AreEqual(2, graph.NodeCount);
        }

        [Test]
        public void NearDuplicatePair_KeepsCanonicallyFirstRoadInEitherInputOrder()
        {
            var near = Road(2, new Vector2(0f, 0f), new Vector2(10f, 0.1f));
            var exact = Road(1, new Vector2(0f, 0f), new Vector2(10f, 0f));
            var nearFirst = TrafficLaneGraphBuilder.Build(
                new List<RoadPolyline> { near, exact }, Settings());
            var exactFirst = TrafficLaneGraphBuilder.Build(
                new List<RoadPolyline> { exact, near }, Settings());

            Assert.AreEqual(1, nearFirst.DroppedDuplicateRoadCount);
            Assert.AreEqual(1, exactFirst.DroppedDuplicateRoadCount);
            Assert.AreEqual(2, nearFirst.LaneCount);
            Assert.AreEqual(2, exactFirst.LaneCount);
            // The canonical sort keeps the z == 0 road; without it the kept road follows input order.
            Assert.AreEqual(1.5f, nearFirst.SamplePosition(0, 5f).z, 0.01f);
            Assert.AreEqual(1.5f, exactFirst.SamplePosition(0, 5f).z, 0.01f);
            Assert.AreEqual(1, nearFirst.Lanes[0].RoadIndex);
            Assert.AreEqual(0, exactFirst.Lanes[0].RoadIndex);
        }

        [Test]
        public void NodeIds_FollowCanonicalOrderNotEndpointDiscoveryOrder()
        {
            // Input road order is (0,0)->(100,0), then (50,0)->(60,0). Endpoint discovery would create
            // ids (0,0), (100,0), (50,0), (60,0); canonical cluster order is lexicographic.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(100f, 0f)),
                Road(1, new Vector2(50f, 0f), new Vector2(60f, 0f))
            };
            var expected = new[]
            {
                new Vector2(0f, 0f), new Vector2(50f, 0f), new Vector2(60f, 0f), new Vector2(100f, 0f)
            };

            int[][] orders = { new[] { 0, 1 }, new[] { 1, 0 } };
            foreach (var order in orders)
            {
                var input = new List<RoadPolyline> { roads[order[0]], roads[order[1]] };
                var graph = TrafficLaneGraphBuilder.Build(input, Settings());
                Assert.AreEqual(4, graph.NodeCount);
                for (var i = 0; i < expected.Length; i++)
                {
                    Assert.AreEqual(expected[i].x, graph.Nodes[i].Position.x, 0.01f,
                        "order " + order[0] + order[1] + " node " + i + " x");
                    Assert.AreEqual(expected[i].y, graph.Nodes[i].Position.z, 0.01f,
                        "order " + order[0] + order[1] + " node " + i + " z");
                }
            }
        }

        [Test]
        public void DiagonalEndpoints_WeldInsideRadiusAndStaySeparateOutside()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                // (10,0)-(10.9,0.9): 1.27 m apart, inside the 1.5 m radius.
                Road(1, new Vector2(10.9f, 0.9f), new Vector2(20f, 0f)),
                Road(2, new Vector2(100f, 0f), new Vector2(110f, 0f)),
                // (110,0)-(111.4,1.4): 1.98 m apart, outside the radius (a squared-difference metric
                // would wrongly see 0 separation here).
                Road(3, new Vector2(111.4f, 1.4f), new Vector2(120f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(7, graph.NodeCount);
            AssertNode(graph, 10.45f, 0.45f);
            AssertNode(graph, 110f, 0f);
            AssertNode(graph, 111.4f, 1.4f);
            Assert.AreEqual(Mathf.Sqrt(1.62f), graph.MaxClusterDiameterMeters, 0.01f);
        }

        [Test]
        public void TwoEndpointWeld_IsInsideRadiusAndNotOversized()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(-10f, 0f), new Vector2(0f, 0f)),
                Road(1, new Vector2(1.4f, 0f), new Vector2(10f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(3, graph.NodeCount);
            Assert.AreEqual(0, graph.OversizedClusterCount);
            Assert.AreEqual(1.4f, graph.MaxClusterDiameterMeters, 0.01f);
        }

        [Test]
        public void WeldAtExactlyTheRadius_IsNotOversized()
        {
            // "Exceeds the weld radius" is strict: a direct pair 1.5 m apart is a legal single weld.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(-10f, 0f), new Vector2(0f, 0f)),
                Road(1, new Vector2(1.5f, 0f), new Vector2(10f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(3, graph.NodeCount);
            Assert.AreEqual(1.5f, graph.MaxClusterDiameterMeters, 1e-4f);
            Assert.AreEqual(0, graph.OversizedClusterCount);
        }

        [Test]
        public void SettingsDefaults_KeepDocumentedTuning()
        {
            var settings = new TrafficLaneGraphSettings();
            Assert.IsTrue(settings.LeftHandTraffic);
            Assert.AreEqual(0.5f, settings.WeldRadiusMeters, 0f);
            Assert.AreEqual(150f, settings.UTurnAngleDegrees, 0f);
            Assert.AreEqual(8, settings.SpatialHashQueryRings);
        }
    }
}
