using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The per-lane neighbour bucket must return exactly what the all-pairs
    ///     <see cref="TrafficSpacing.NearestGapAhead" /> returns, including after cars change lanes mid-tick.
    /// </summary>
    [TestFixture]
    public sealed class TrafficNeighbourIndexTests
    {
        private static List<RoadPolyline> CrossingRoads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 1, roadClass = RoadClass.Local, widthMeters = 10f,
                    pointsXZ = new List<Vector2> { new(-120f, 0f), new(120f, 0f) }
                },
                new()
                {
                    id = 2, roadClass = RoadClass.Arterial, widthMeters = 12f,
                    pointsXZ = new List<Vector2> { new(0f, -120f), new(0f, 120f) }
                }
            };
        }

        private static TrafficLaneGraph BuildCrossingGraph()
        {
            return TrafficLaneGraphBuilder.Build(CrossingRoads(), new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true
            });
        }

        [Test]
        public void BucketMatchesAllPairsBeforeAndAfterLaneMoves()
        {
            var graph = BuildCrossingGraph();
            Assert.That(graph.LaneCount, Is.GreaterThan(2));

            const int count = 40;
            var kinematics = new TrafficCarKinematics[count];
            var rng = new System.Random(4242);
            for (var i = 0; i < count; i++)
                kinematics[i] = RandomCar(graph, rng);

            for (var i = 0; i < count; i++)
            {
                if (rng.Next(3) != 0) continue;
                var successors = graph.GetSuccessors(kinematics[i].LaneId);
                if (successors.Count == 0) continue;
                kinematics[i].NextLaneId = successors[rng.Next(successors.Count)].LaneId;
            }

            var index = new TrafficNeighbourIndex(graph);
            index.Build(kinematics, count);
            AssertMatchesAllPairs(graph, index, kinematics, count);
            AssertRoomMatchesBruteForce(graph, index, kinematics, count);

            for (var move = 0; move < 12; move++)
            {
                var car = rng.Next(count);
                kinematics[car] = RandomCar(graph, rng);
                index.Move(car);
            }

            AssertMatchesAllPairs(graph, index, kinematics, count);
            AssertRoomMatchesBruteForce(graph, index, kinematics, count);
        }

        private static TrafficCarKinematics RandomCar(TrafficLaneGraph graph, System.Random rng)
        {
            var lane = graph.Lanes[rng.Next(graph.LaneCount)];
            return TrafficCarKinematics.OnLane(lane.Id,
                (float)rng.NextDouble() * lane.Length, 0f);
        }

        private static void AssertMatchesAllPairs(TrafficLaneGraph graph, TrafficNeighbourIndex index,
            TrafficCarKinematics[] kinematics, int count)
        {
            const float connectorLimit = 1.5f;
            for (var i = 0; i < count; i++)
            {
                var expected = BruteForceNearestGap(graph, kinematics, count, i, connectorLimit,
                    out var expectedLeader);
                var actual = index.NearestGapAhead(i, connectorLimit, out var leaderIndex);

                if (float.IsPositiveInfinity(expected))
                {
                    Assert.That(float.IsPositiveInfinity(actual), Is.True,
                        $"car {i} expected no leader, got gap {actual}");
                    Assert.That(leaderIndex, Is.EqualTo(-1), $"car {i} no leader index");
                    continue;
                }

                Assert.That(actual, Is.EqualTo(expected).Within(0.001f), $"car {i} gap");
                Assert.That(leaderIndex, Is.EqualTo(expectedLeader),
                    $"car {i} must pick the lowest-index leader among equal gaps");
                var leaderGap = TrafficSpacing.GapAhead(graph, kinematics[i], kinematics[leaderIndex],
                    connectorLimit);
                Assert.That(leaderGap, Is.EqualTo(actual).Within(0.001f),
                    $"car {i} leader index {leaderIndex} disagrees with the reported gap");
            }
        }

        private static float BruteForceNearestGap(TrafficLaneGraph graph,
            TrafficCarKinematics[] kinematics, int count, int i, float connectorLimit, out int leader)
        {
            var best = float.PositiveInfinity;
            leader = -1;
            for (var j = 0; j < count; j++)
            {
                if (j == i) continue;
                var gap = TrafficSpacing.GapAhead(graph, kinematics[i], kinematics[j], connectorLimit);
                if (float.IsPositiveInfinity(gap)) continue;
                if (gap > best) continue;
                if (gap == best && leader >= 0 && j >= leader) continue;
                best = gap;
                leader = j;
            }

            return best;
        }

        private static void AssertRoomMatchesBruteForce(TrafficLaneGraph graph, TrafficNeighbourIndex index,
            TrafficCarKinematics[] kinematics, int count)
        {
            const float clearance = 6f;
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var expected = true;
                for (var i = 0; i < count; i++)
                {
                    if (kinematics[i].LaneId != laneId) continue;
                    if (kinematics[i].DistanceAlong >= clearance) continue;
                    expected = false;
                    break;
                }

                Assert.That(index.HasRoomOnLane(laneId, clearance), Is.EqualTo(expected),
                    $"lane {laneId} room");
            }
        }
    }
}
