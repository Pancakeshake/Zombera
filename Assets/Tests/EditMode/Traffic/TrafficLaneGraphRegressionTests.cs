using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Regressions for the two lane-graph bugs found by the offline harness: duplicate roads exposing
    ///     a U-turn at degree 3+, and an input-order-dependent greedy welder.
    /// </summary>
    [TestFixture]
    public sealed class TrafficLaneGraphRegressionTests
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
                // These two fixtures exercise welder/turn-fallback rules; splitting at junctions would add
                // arms to their clusters and is covered by TrafficLaneGraphJunctionSplitTests.
                SplitAtJunctions = false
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

        private static TrafficNode FindNode(TrafficLaneGraph graph, float x, float z)
        {
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var node = graph.Nodes[i];
                if (Mathf.Abs(node.Position.x - x) <= 0.01f &&
                    Mathf.Abs(node.Position.z - z) <= 0.01f)
                    return node;
            }

            Assert.Fail($"No node near ({x}, {z}).");
            return null;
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

        private static void AssertNoUTurnAtHighDegree(TrafficLaneGraph graph, TrafficLaneGraphSettings settings)
        {
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.EndNodeId < 0 || lane.EndNodeId >= graph.NodeCount) continue;
                if (graph.Nodes[lane.EndNodeId].Degree < 3) continue;

                foreach (var successor in lane.Successors)
                {
                    Assert.AreNotEqual(TrafficTurnKind.UTurn, successor.Turn,
                        $"lane {i} left a degree-3+ node with a U-turn");
                    Assert.Less(Mathf.Abs(successor.TurnAngleDegrees), settings.UTurnAngleDegrees - 1e-3f,
                        $"lane {i} left a degree-3+ node with a near-reversal");
                }
            }
        }

        private static string DegreeMultiset(TrafficLaneGraph graph)
        {
            var degrees = new List<int>(graph.NodeCount);
            for (var i = 0; i < graph.NodeCount; i++) degrees.Add(graph.Nodes[i].Degree);
            degrees.Sort();
            return string.Join(",", degrees);
        }

        [Test]
        public void DuplicateCollinearRoads_ProducesNoUTurnAtDegree3()
        {
            // Minimal input from tests.md FAILURE 1: R1 duplicates R0 and R2 duplicates it reversed.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                Road(1, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                Road(2, new Vector2(10f, 0f), new Vector2(0f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(2, graph.DroppedDuplicateRoadCount);
            Assert.AreEqual(2, graph.LaneCount);
            Assert.AreEqual(2, graph.NodeCount);
            Assert.AreEqual(0, graph.StrandedLaneCount);
            AssertNoUTurnAtHighDegree(graph, Settings());
        }

        [Test]
        public void DuplicateReversedRoad_IsDroppedAndCounted()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                Road(1, new Vector2(10f, 0f), new Vector2(0f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(1, graph.DroppedDuplicateRoadCount);
            Assert.AreEqual(2, graph.LaneCount);
            Assert.AreEqual(2, graph.NodeCount);
        }

        [Test]
        public void WeldChain_NodeCountAndDegreesAreOrderIndependent()
        {
            // Minimal input from tests.md FAILURE 2: start endpoints 1.4 m apart in a 1.5 m weld radius.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(-3.1f, 0f), new Vector2(70f, 30f)),
                Road(1, new Vector2(-4.5f, 0f), new Vector2(70f, 0f)),
                Road(2, new Vector2(-1.7f, 0f), new Vector2(70f, -30f))
            };

            int[][] orders =
            {
                new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 },
                new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 }
            };

            TrafficLaneGraph reference = null;
            for (var i = 0; i < orders.Length; i++)
            {
                var shuffled = new List<RoadPolyline>(3);
                for (var p = 0; p < orders[i].Length; p++) shuffled.Add(roads[orders[i][p]]);

                var graph = TrafficLaneGraphBuilder.Build(shuffled, Settings());
                if (reference == null)
                {
                    reference = graph;
                    continue;
                }

                Assert.AreEqual(reference.NodeCount, graph.NodeCount, "order " + i + " node count");
                Assert.AreEqual(DegreeMultiset(reference), DegreeMultiset(graph), "order " + i + " degrees");
                Assert.AreEqual(reference.StrandedLaneCount, graph.StrandedLaneCount, "order " + i + " stranded");
            }

            Assert.AreEqual(4, reference.NodeCount);
            Assert.AreEqual("1,1,1,3", DegreeMultiset(reference));
            // Three endpoints 1.4 m apart chain into one cluster 2.8 m wide: every pair is inside the
            // 1.5 m weld radius, but the cluster reach is nearly two radii, which is what the count flags.
            Assert.AreEqual(1, reference.OversizedClusterCount);
            Assert.AreEqual(2.8f, reference.MaxClusterDiameterMeters, 0.01f);
            AssertNoUTurnAtHighDegree(reference, Settings());
        }

        [Test]
        public void StrandedLaneCount_IsZeroOnCleanTwoByTwoGrid()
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

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(9, graph.NodeCount);
            Assert.AreEqual(24, graph.LaneCount);
            Assert.AreEqual(0, graph.DroppedDuplicateRoadCount);
            Assert.AreEqual(0, graph.StrandedLaneCount);
            Assert.AreEqual(0, graph.CountOrphanLanes());
        }

        [Test]
        public void Fallback_ReturnsNoUTurnAtDegree3AndLeavesLaneStranded()
        {
            // At the origin, all three outgoing arms are within 30 degrees of the incoming direction, so
            // every candidate is a near-reversal or the same road reversed. The fallback must add none.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                Road(1, new Vector2(0f, 0f), new Vector2(10f, 2f)),
                Road(2, new Vector2(60f, 5f), new Vector2(0f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(0, graph.DroppedDuplicateRoadCount);
            Assert.AreEqual(3, FindNode(graph, 0f, 0f).Degree);
            Assert.AreEqual(3, graph.StrandedLaneCount);
            AssertNoUTurnAtHighDegree(graph, Settings());

            // A dead end (degree 1) still keeps its U-turn.
            var deadEndLane = FindLane(graph, 0, TrafficLane.ForwardDirection);
            Assert.AreEqual(1, deadEndLane.Successors.Count);
            Assert.AreEqual(TrafficTurnKind.UTurn, deadEndLane.Successors[0].Turn);
        }
    }
}
