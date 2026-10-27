using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Query and junction edge cases: the nearest-lane ring limit, the exact U-turn angle boundary,
    ///     the <see cref="JunctionRecord" /> arm path versus the tangent fallback, and orphan counting
    ///     across disconnected components.
    /// </summary>
    [TestFixture]
    public sealed class TrafficLaneGraphQueryTests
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

        private static TrafficLaneSuccessor FindSuccessorToRoad(
            TrafficLaneGraph graph,
            TrafficLane lane,
            int roadIndex,
            out bool found)
        {
            found = false;
            foreach (var successor in lane.Successors)
            {
                if (!graph.IsValidLane(successor.LaneId)) continue;
                if (graph.Lanes[successor.LaneId].RoadIndex != roadIndex) continue;
                found = true;
                return successor;
            }

            return default;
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

        [Test]
        public void NearestLane_ExpandsToTheConfiguredMaximumRing()
        {
            // Cell size 12 m, query 100 m west of the lane: cells 0 and 8 differ by 8, so only ring 8 of
            // the default 8-ring budget can contain the lane.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 100f))
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());
            var query = new Vector3(100f, 0f, 50f);

            var found = graph.TryGetNearestLane(query, out var laneId, out var along);

            Assert.IsTrue(found);
            Assert.AreEqual(1, laneId);
            Assert.AreEqual(50f, along, 0.5f);
            Assert.AreEqual(98.5f, Vector3.Distance(query, graph.SamplePosition(laneId, along)), 0.5f);
        }

        [Test]
        public void ExactUTurnThreshold_IsDropped_AndJustAboveKeepsTheCandidate()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(-10f, 0f), new Vector2(0f, 0f)),
                Road(1, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                Road(2, new Vector2(0f, 0f), new Vector2(0f, 10f))
            };

            var baseline = TrafficLaneGraphBuilder.Build(roads, Settings());
            var incoming = FindLane(baseline, 0, TrafficLane.ForwardDirection);
            var north = FindSuccessorToRoad(baseline, incoming, 2, out var hasNorth);
            Assert.IsTrue(hasNorth);
            var boundaryAngle = Mathf.Abs(north.TurnAngleDegrees);
            Assert.AreEqual(90f, boundaryAngle, 1e-4f);

            var atBoundary = Settings();
            atBoundary.UTurnAngleDegrees = boundaryAngle;
            var boundaryGraph = TrafficLaneGraphBuilder.Build(roads, atBoundary);
            FindSuccessorToRoad(
                boundaryGraph,
                FindLane(boundaryGraph, 0, TrafficLane.ForwardDirection),
                2,
                out var stillPresent);
            Assert.IsFalse(stillPresent, "a turn exactly at UTurnAngleDegrees must be treated as a U-turn");

            var above = Settings();
            above.UTurnAngleDegrees = boundaryAngle + 0.5f;
            var aboveGraph = TrafficLaneGraphBuilder.Build(roads, above);
            FindSuccessorToRoad(
                aboveGraph,
                FindLane(aboveGraph, 0, TrafficLane.ForwardDirection),
                2,
                out var presentAbove);
            Assert.IsTrue(presentAbove, "below the threshold the same turn is a legal candidate");
        }

        [Test]
        public void ExactUTurnThreshold_IsClassifiedAsUTurnAtADeadEnd()
        {
            // A dead-end reverse lane turns a full 180 degrees. Setting the threshold to exactly 180
            // makes the >= / > boundary observable: the turn is still a U-turn at the boundary.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 30f))
            };
            var settings = Settings();
            settings.UTurnAngleDegrees = 180f;

            var graph = TrafficLaneGraphBuilder.Build(roads, settings);
            var lane = FindLane(graph, 0, TrafficLane.ForwardDirection);

            Assert.AreEqual(1, lane.Successors.Count);
            Assert.AreEqual(180f, Mathf.Abs(lane.Successors[0].TurnAngleDegrees), 1e-4f);
            Assert.AreEqual(TrafficTurnKind.UTurn, lane.Successors[0].Turn);
        }

        [Test]
        public void JunctionRecords_ArmPathDiffersFromTangentFallback()
        {
            // Four arms whose endpoints weld at the origin (0.4 m gaps, inside the 0.5 m default), so the
            // record at (0,0) resolves.
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(50f, 0f), new Vector2(0.2f, 0f)),
                Road(1, new Vector2(-50f, 0f), new Vector2(-0.2f, 0f)),
                Road(2, new Vector2(0f, 50f), new Vector2(0f, 0.2f)),
                Road(3, new Vector2(0f, -50f), new Vector2(0f, -0.2f))
            };

            var tangentGraph = TrafficLaneGraphBuilder.Build(roads, Settings());
            var tangent = FindSuccessorToRoad(
                tangentGraph, FindLane(tangentGraph, 0, TrafficLane.ForwardDirection), 1, out var tangentFound);
            Assert.IsTrue(tangentFound);
            Assert.AreEqual(0f, Mathf.Abs(tangent.TurnAngleDegrees), 0.01f);
            Assert.AreEqual(TrafficTurnKind.Straight, tangent.Turn);

            // The record's outward directions are rotated 35 degrees from the lane tangents, so the arm
            // path must report a 35-degree turn where the fallback reports a straight continuation.
            var records = new List<JunctionRecord>
            {
                new JunctionRecord(
                    new Vector2(0f, 0f),
                    JunctionKind.X,
                    RotateAll(35f,
                        new Vector2(1f, 0f), new Vector2(-1f, 0f),
                        new Vector2(0f, 1f), new Vector2(0f, -1f)),
                    6f)
            };
            var armedSettings = Settings();
            armedSettings.JunctionRecords = records;
            var armedGraph = TrafficLaneGraphBuilder.Build(roads, armedSettings);
            var armed = FindSuccessorToRoad(
                armedGraph, FindLane(armedGraph, 0, TrafficLane.ForwardDirection), 1, out var armedFound);

            Assert.AreEqual(tangentGraph.LaneCount, armedGraph.LaneCount);
            Assert.IsTrue(armedFound);
            Assert.AreEqual(35f, Mathf.Abs(armed.TurnAngleDegrees), 0.01f);
            Assert.AreNotEqual(TrafficTurnKind.Straight, armed.Turn);
        }

        [Test]
        public void CountOrphanLanes_LargestComponentWinsAcrossDisconnectedParts()
        {
            var roads = TwoByTwoGrid();
            roads.Add(Road(99, new Vector2(500f, 0f), new Vector2(500f, 30f)));

            var graph = TrafficLaneGraphBuilder.Build(roads, Settings());

            Assert.AreEqual(11, graph.NodeCount);
            Assert.AreEqual(26, graph.LaneCount);
            Assert.AreEqual(24, graph.ComputeReachability(0));
            Assert.AreEqual(2, graph.CountOrphanLanes());
        }

        private static Vector2[] RotateAll(float degrees, params Vector2[] directions)
        {
            var radians = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians);
            var sin = Mathf.Sin(radians);
            var rotated = new Vector2[directions.Length];
            for (var i = 0; i < directions.Length; i++)
            {
                rotated[i] = new Vector2(
                    directions[i].x * cos - directions[i].y * sin,
                    directions[i].x * sin + directions[i].y * cos);
            }

            return rotated;
        }
    }
}
