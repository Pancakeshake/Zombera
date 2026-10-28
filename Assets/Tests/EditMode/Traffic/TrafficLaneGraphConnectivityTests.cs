using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The "a city's road network is closed" invariants on synthetic layouts: ring road, grid, T, X and
    ///     cul-de-sac. Every lane must have a successor, every successor that shares the lane's welded node
    ///     must be joinable at zero gap, and the whole layout must be one strongly connected component.
    /// </summary>
    [TestFixture]
    public sealed class TrafficLaneGraphConnectivityTests
    {
        private static TrafficLaneGraphSettings Settings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 6f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                JunctionSplitToleranceMeters = 0.5f,
                JunctionMergeLengthMeters = 5f,
                MinimumLaneLengthMeters = 0.25f,
                LeftHandTraffic = true,
                SplitAtJunctions = true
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

        /// <summary>
        ///     A ring with two cross streets: a bare two-way ring has two independent one-way loops (the
        ///     two carriageways only meet at dead ends), which is why a real ring city also has cross
        ///     streets. The cross streets give the two directions the junction turns that join them.
        /// </summary>
        private static List<RoadPolyline> RingRoad()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(100f, 0f)),
                Road(1, new Vector2(100f, 0f), new Vector2(100f, 100f)),
                Road(2, new Vector2(100f, 100f), new Vector2(0f, 100f)),
                Road(3, new Vector2(0f, 100f), new Vector2(0f, 0f)),
                Road(4, new Vector2(0f, 50f), new Vector2(100f, 50f)),
                Road(5, new Vector2(50f, 0f), new Vector2(50f, 100f))
            };
        }

        private static List<RoadPolyline> TJunction()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(100f, 0f)),
                Road(1, new Vector2(50f, 0f), new Vector2(50f, 50f))
            };
        }

        private static List<RoadPolyline> XCrossing()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(100f, 0f)),
                Road(1, new Vector2(50f, -50f), new Vector2(50f, 50f))
            };
        }

        private static List<RoadPolyline> Grid()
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

        private static List<RoadPolyline> CulDeSac()
        {
            return new List<RoadPolyline> { Road(0, new Vector2(0f, 0f), new Vector2(0f, 60f)) };
        }

        private static void AssertClosed(TrafficLaneGraph graph)
        {
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                Assert.Greater(lane.Successors.Count, 0, $"lane {laneId} has no successor");
                foreach (var successor in lane.Successors)
                {
                    Assert.IsTrue(graph.IsValidLane(successor.LaneId), $"lane {laneId} successor is invalid");
                    var next = graph.Lanes[successor.LaneId];
                    if (next.StartNodeId != lane.EndNodeId) continue;
                    // A lane end and a lane start at the same welded node must be directly joinable: that
                    // is the builder contract the old offset-endpoint geometry broke.
                    var gap = TrafficSuccessorPolicy.ConnectorGapMeters(graph, laneId, successor.LaneId);
                    Assert.LessOrEqual(gap, 0.001f,
                        $"lane {laneId} -> {successor.LaneId} shares node {lane.EndNodeId} but gap={gap:F3} m");
                }
            }

            Assert.AreEqual(0, graph.CountOrphanLanes());
            Assert.IsTrue(graph.IsStronglyConnected, "the layout must be one strongly connected component");
            Assert.AreEqual(1, graph.CountStronglyConnectedComponents());
        }

        [Test]
        public void RingRoad_IsClosedAndStronglyConnected()
        {
            AssertClosed(TrafficLaneGraphBuilder.Build(RingRoad(), Settings()));
        }

        [Test]
        public void Grid_IsClosedAndStronglyConnected()
        {
            AssertClosed(TrafficLaneGraphBuilder.Build(Grid(), Settings()));
        }

        [Test]
        public void TJunction_IsClosedAndStronglyConnected()
        {
            AssertClosed(TrafficLaneGraphBuilder.Build(TJunction(), Settings()));
        }

        [Test]
        public void XCrossing_IsClosedAndStronglyConnected()
        {
            AssertClosed(TrafficLaneGraphBuilder.Build(XCrossing(), Settings()));
        }

        [Test]
        public void CulDeSac_KeepsUTurnAndStaysClosed()
        {
            var graph = TrafficLaneGraphBuilder.Build(CulDeSac(), Settings());
            AssertClosed(graph);

            var hasUTurn = false;
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                foreach (var successor in lane.Successors)
                    hasUTurn |= successor.Turn == TrafficTurnKind.UTurn;
            }

            Assert.IsTrue(hasUTurn, "a true dead end stays closed only through a U-turn connector");
        }

        [Test]
        public void TwoSeparatedNetworks_AreTwoComponents()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 60f)),
                Road(1, new Vector2(500f, 0f), new Vector2(500f, 60f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());
            Assert.AreEqual(2, graph.CountStronglyConnectedComponents());
            Assert.AreEqual(2, graph.CountOrphanLanes());
        }
    }
}
