using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    [TestFixture]
    public sealed class TrafficLaneGraphBuilderTests
    {
        private static TrafficLaneGraphSettings Settings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 1.5f,
                LeftHandTraffic = true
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

        private static List<RoadPolyline> FourWayCrossing()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 50f)),
                Road(1, new Vector2(0f, 0f), new Vector2(0f, -50f)),
                Road(2, new Vector2(0f, 0f), new Vector2(50f, 0f)),
                Road(3, new Vector2(0f, 0f), new Vector2(-50f, 0f))
            };
        }

        private static List<RoadPolyline> TwoByTwoGrid()
        {
            var roads = new List<RoadPolyline>(12);
            var id = 0;
            for (var z = 0; z <= 100; z += 50)
            {
                roads.Add(Road(id++, new Vector2(0f, z), new Vector2(50f, z)));
                roads.Add(Road(id++, new Vector2(50f, z), new Vector2(100f, z)));
            }

            for (var x = 0; x <= 100; x += 50)
            {
                roads.Add(Road(id++, new Vector2(x, 0f), new Vector2(x, 50f)));
                roads.Add(Road(id++, new Vector2(x, 50f), new Vector2(x, 100f)));
            }

            return roads;
        }

        private static TrafficNode RequireNode(
            TrafficLaneGraph graph,
            float x,
            float z,
            float tolerance = 0.01f)
        {
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var node = graph.Nodes[i];
                if (Mathf.Abs(node.Position.x - x) <= tolerance &&
                    Mathf.Abs(node.Position.z - z) <= tolerance)
                    return node;
            }

            Assert.Fail($"No node near ({x}, {z}).");
            return null;
        }

        [Test]
        public void FourWayCrossing_WeldsToOneDegreeFourNode()
        {
            var graph = TrafficLaneGraphBuilder.Build(FourWayCrossing(), Settings());

            Assert.AreEqual(5, graph.NodeCount);
            Assert.AreEqual(8, graph.LaneCount);

            var centre = RequireNode(graph, 0f, 0f);
            Assert.AreEqual(4, centre.Degree);
            Assert.AreEqual(4, centre.LaneEnds.Count);
            Assert.AreEqual(4, centre.LaneStarts.Count);
        }

        [Test]
        public void FourWayCrossing_HasNoUTurnSuccessor()
        {
            var graph = TrafficLaneGraphBuilder.Build(FourWayCrossing(), Settings());
            var centre = RequireNode(graph, 0f, 0f);

            for (var i = 0; i < centre.LaneEnds.Count; i++)
            {
                var incomingId = centre.LaneEnds[i];
                var incoming = graph.Lanes[incomingId];
                var successors = graph.GetSuccessors(incomingId);

                Assert.AreEqual(3, successors.Count);
                for (var s = 0; s < successors.Count; s++)
                {
                    Assert.AreNotEqual(TrafficTurnKind.UTurn, successors[s].Turn);
                    Assert.AreNotEqual(incoming.RoadIndex, graph.Lanes[successors[s].LaneId].RoadIndex);
                }
            }

            var hasStraight = false;
            for (var i = 0; i < centre.LaneEnds.Count; i++)
            {
                var successors = graph.GetSuccessors(centre.LaneEnds[i]);
                for (var s = 0; s < successors.Count; s++)
                    hasStraight |= successors[s].Turn == TrafficTurnKind.Straight;
            }

            Assert.IsTrue(hasStraight);
        }

        [Test]
        public void EndpointsStraddlingCellBoundary_WeldTogether()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(-10f, 0f), new Vector2(2.9f, 0f)),
                Road(1, new Vector2(3.3f, 0f), new Vector2(10f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(3, graph.NodeCount);
            Assert.AreEqual(4, graph.LaneCount);

            // Two-pass welding puts the node at the cluster centroid: (2.9 + 3.3) / 2 = 3.1.
            var welded = RequireNode(graph, 3.1f, 0f);
            Assert.AreEqual(2, welded.Degree);
            Assert.AreEqual(2, welded.LaneStarts.Count);
            Assert.AreEqual(2, welded.LaneEnds.Count);

            // Road 0's forward lane continues straight onto road 1's forward lane.
            var successors = graph.GetSuccessors(0);
            Assert.AreEqual(1, successors.Count);
            Assert.AreEqual(2, successors[0].LaneId);
            Assert.AreEqual(TrafficTurnKind.Straight, successors[0].Turn);
        }

        [Test]
        public void LeftHandTraffic_LaneLiesLeftOfCentreline()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 100f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(2, graph.LaneCount);
            Assert.AreEqual(-1.5f, graph.SamplePosition(0, 10f).x, 0.01f);
            Assert.AreEqual(1.5f, graph.SamplePosition(1, 10f).x, 0.01f);

            var forwardTangent = graph.SampleTangent(0, 10f);
            var reverseTangent = graph.SampleTangent(1, 10f);
            Assert.AreEqual(1f, forwardTangent.z, 0.01f);
            Assert.AreEqual(-1f, reverseTangent.z, 0.01f);
        }

        [Test]
        public void RightHandTraffic_LaneLiesRightOfCentreline()
        {
            var settings = Settings();
            settings.LeftHandTraffic = false;
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 100f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, settings);

            Assert.AreEqual(1.5f, graph.SamplePosition(0, 10f).x, 0.01f);
            Assert.AreEqual(-1.5f, graph.SamplePosition(1, 10f).x, 0.01f);
        }

        [Test]
        public void NearestLaneQuery_ReturnsLaneAndDistanceAlong()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 100f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            var found = graph.TryGetNearestLane(new Vector3(-1.4f, 0f, 10f), out var laneId, out var along);
            Assert.IsTrue(found);
            Assert.AreEqual(0, laneId);
            Assert.AreEqual(10f, along, 0.25f);
        }

        [Test]
        public void DeadEnd_HasUTurnSuccessor()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 30f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());
            var end = RequireNode(graph, 0f, 30f);

            Assert.AreEqual(1, end.Degree);
            var successors = graph.GetSuccessors(0);
            Assert.AreEqual(1, successors.Count);
            Assert.AreEqual(1, successors[0].LaneId);
            Assert.AreEqual(TrafficTurnKind.UTurn, successors[0].Turn);
        }

        [Test]
        public void TwoByTwoGrid_IsFullyReachableWithNoOrphans()
        {
            var graph = TrafficLaneGraphBuilder.Build(TwoByTwoGrid(), Settings());

            Assert.AreEqual(9, graph.NodeCount);
            Assert.AreEqual(24, graph.LaneCount);
            Assert.AreEqual(4, RequireNode(graph, 50f, 50f).Degree);
            Assert.AreEqual(3, RequireNode(graph, 50f, 0f).Degree);
            Assert.AreEqual(2, RequireNode(graph, 0f, 0f).Degree);

            Assert.AreEqual(24, graph.ComputeReachability(0));
            Assert.AreEqual(0, graph.CountOrphanLanes());
        }

        [Test]
        public void DisconnectedRoad_IsCountedAsOrphan()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 30f)),
                Road(1, new Vector2(500f, 0f), new Vector2(500f, 30f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(2, graph.ComputeReachability(0));
            Assert.AreEqual(2, graph.CountOrphanLanes());
        }

        [Test]
        public void EmptyInput_ReturnsEmptyGraph()
        {
            var graph = TrafficLaneGraphBuilder.Build(null, Settings());

            Assert.AreEqual(0, graph.LaneCount);
            Assert.AreEqual(0, graph.NodeCount);
            Assert.AreEqual(0, graph.ComputeReachability(0));
            Assert.AreEqual(0, graph.CountOrphanLanes());
            Assert.IsFalse(graph.TryGetNearestLane(Vector3.zero, out var laneId, out var along));
            Assert.AreEqual(-1, laneId);
            Assert.AreEqual(0f, along, 0f);

            var emptyList = TrafficLaneGraphBuilder.Build(new List<RoadPolyline>(), Settings());
            Assert.IsTrue(emptyList.IsEmpty);
        }

        [Test]
        public void NetworkSource_ReturnsEmptyWhenBuilderAbsent()
        {
            Assert.AreEqual(0, TrafficNetworkSource.Resolve(null).Count);
            Assert.IsFalse(TrafficNetworkSource.TryResolve(null, out var polylines));
            Assert.AreEqual(0, polylines.Count);
            Assert.IsTrue(TrafficNetworkSource.Build(null, Settings()).IsEmpty);
        }

        [Test]
        public void RoadClassAndLaneCountFilter_VehicleRoadsOnly()
        {
            var local = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 30f))
            };
            var arterialOnly = Settings();
            arterialOnly.RoadClassFilter = TrafficRoadClassFilter.Arterial;
            Assert.IsTrue(TrafficLaneGraphBuilder.Build(local, arterialOnly).IsEmpty);

            var narrow = new List<RoadPolyline>
            {
                new RoadPolyline
                {
                    id = 1,
                    roadClass = RoadClass.Local,
                    widthMeters = 2f,
                    pointsXZ = new List<Vector2> { new Vector2(0f, 0f), new Vector2(0f, 30f) }
                }
            };
            Assert.IsTrue(TrafficLaneGraphBuilder.Build(narrow, Settings()).IsEmpty);
        }
    }
}
