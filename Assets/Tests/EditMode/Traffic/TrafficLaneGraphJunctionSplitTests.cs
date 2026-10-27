using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Regression tests for the T/X junction pre-pass: an endpoint on another road's interior and two
    ///     interiors crossing must become shared nodes, so the welder can join networks it cannot see
    ///     from endpoints alone.
    /// </summary>
    [TestFixture]
    public sealed class TrafficLaneGraphJunctionSplitTests
    {
        private static TrafficLaneGraphSettings Settings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 6f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                MinimumLaneLengthMeters = 0.25f,
                LeftHandTraffic = true,
                RoadClassFilter = TrafficRoadClassFilter.All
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

        private static TrafficNode RequireNode(TrafficLaneGraph graph, float x, float z)
        {
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var node = graph.Nodes[i];
                if (Mathf.Abs(node.Position.x - x) <= 0.01f && Mathf.Abs(node.Position.z - z) <= 0.01f)
                    return node;
            }

            Assert.Fail($"No node near ({x}, {z}).");
            return null;
        }

        private static List<RoadPolyline> Crossing()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 50f), new Vector2(100f, 50f)),
                Road(1, new Vector2(50f, 0f), new Vector2(50f, 100f))
            };
        }

        [Test]
        public void InteriorCrossing_IsSplitIntoOneDegreeFourNode()
        {
            var graph = TrafficLaneGraphBuilder.Build(Crossing(), Settings());

            // Four road ends + the inserted crossing node: without the split this is 4 nodes / 2 components.
            Assert.AreEqual(5, graph.NodeCount);
            Assert.AreEqual(8, graph.LaneCount);
            var centre = RequireNode(graph, 50f, 50f);
            Assert.AreEqual(4, centre.Degree);
            Assert.AreEqual(4, centre.LaneEnds.Count);
            Assert.AreEqual(4, centre.LaneStarts.Count);
            Assert.AreEqual(0, graph.CountOrphanLanes());
            Assert.AreEqual(graph.LaneCount, graph.ComputeReachability(0));
        }

        [Test]
        public void InteriorCrossing_HasNoUTurnAndEveryApproachTurnsThreeWays()
        {
            var graph = TrafficLaneGraphBuilder.Build(Crossing(), Settings());
            var centre = RequireNode(graph, 50f, 50f);
            for (var i = 0; i < centre.LaneEnds.Count; i++)
            {
                var successors = graph.GetSuccessors(centre.LaneEnds[i]);
                Assert.AreEqual(3, successors.Count);
                foreach (var successor in successors)
                    Assert.AreNotEqual(TrafficTurnKind.UTurn, successor.Turn);
            }
        }

        [Test]
        public void EndpointOnInterior_IsSplitIntoDegreeThreeNode()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(100f, 0f)),
                Road(1, new Vector2(50f, 0f), new Vector2(50f, 50f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(4, graph.NodeCount);
            Assert.AreEqual(6, graph.LaneCount);
            var centre = RequireNode(graph, 50f, 0f);
            Assert.AreEqual(3, centre.Degree);
            Assert.AreEqual(3, centre.LaneStarts.Count);
            Assert.AreEqual(3, centre.LaneEnds.Count);
            Assert.AreEqual(0, graph.CountOrphanLanes());

            // The split pieces still point at the original road, so turn attribution is unchanged.
            for (var i = 0; i < graph.LaneCount; i++)
                Assert.LessOrEqual(graph.Lanes[i].RoadIndex, 1);
        }

        [Test]
        public void DiagonalCrossing_IsSplit()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(100f, 100f)),
                Road(1, new Vector2(0f, 100f), new Vector2(100f, 0f))
            };

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(5, graph.NodeCount);
            Assert.AreEqual(4, RequireNode(graph, 50f, 50f).Degree);
            Assert.AreEqual(0, graph.CountOrphanLanes());
        }

        [Test]
        public void SplitCanBeDisabled_LeavingTheCrossingUnlinked()
        {
            var settings = Settings();
            settings.SplitAtJunctions = false;

            var graph = TrafficLaneGraphBuilder.Build(Crossing(), settings);

            Assert.AreEqual(4, graph.NodeCount);
            Assert.AreEqual(4, graph.LaneCount);
            Assert.AreEqual(2, graph.CountOrphanLanes());
        }

        [Test]
        public void Split_IsOrderIndependent()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 50f), new Vector2(100f, 50f)),
                Road(1, new Vector2(50f, 0f), new Vector2(50f, 100f)),
                Road(2, new Vector2(0f, 20f), new Vector2(100f, 20f))
            };

            int[][] orders =
            {
                new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 },
                new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 }
            };

            var reference = TrafficLaneGraphBuilder.Build(roads, Settings());
            foreach (var order in orders)
            {
                var shuffled = new List<RoadPolyline>(3);
                for (var i = 0; i < order.Length; i++) shuffled.Add(roads[order[i]]);
                var graph = TrafficLaneGraphBuilder.Build(shuffled, Settings());
                Assert.AreEqual(reference.LaneCount, graph.LaneCount, "order " + string.Join("", order));
                Assert.AreEqual(reference.NodeCount, graph.NodeCount, "order " + string.Join("", order));
                Assert.AreEqual(Degrees(reference), Degrees(graph), "order " + string.Join("", order));
            }
        }

        [Test]
        public void SettingsDefaults_UseHalfMetreWeldAndSplitJunctions()
        {
            var settings = new TrafficLaneGraphSettings();
            Assert.AreEqual(0.5f, settings.WeldRadiusMeters, 0f);
            Assert.IsTrue(settings.SplitAtJunctions);
            Assert.AreEqual(0.5f, settings.JunctionSplitToleranceMeters, 0f);
        }

        private static string Degrees(TrafficLaneGraph graph)
        {
            var degrees = new List<int>(graph.NodeCount);
            for (var i = 0; i < graph.NodeCount; i++) degrees.Add(graph.Nodes[i].Degree);
            degrees.Sort();
            return string.Join(",", degrees);
        }
    }
}
