using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Motion rules of the traffic MVP: arc-length lane joins, the 8 m spacing rule, junction yielding,
    ///     the player corridor and the no-U-turn successor preference.
    /// </summary>
    [TestFixture]
    public sealed class TrafficCarMotionTests
    {
        private static TrafficLaneGraphSettings LaneSettings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true
            };
        }

        private static TrafficMotionSettings MotionSettings()
        {
            return new TrafficMotionSettings
            {
                HighwaySpeedMetersPerSecond = 13f,
                ArterialSpeedMetersPerSecond = 11f,
                LocalSpeedMetersPerSecond = 8f,
                AccelerationMetersPerSecondSquared = 3f,
                BrakingMetersPerSecondSquared = 6f,
                MinimumGapMeters = 8f,
                MaximumConnectorGapMeters = 1.5f,
                PlayerStopDistanceMeters = 7f,
                PlayerCorridorHalfWidthMeters = 2f,
                JunctionReservationTimeoutSeconds = 6f,
                SuccessorLookAheadMeters = 10f,
                MaximumLaneJoinsPerStep = 2
            };
        }

        private static RoadPolyline Road(int id, float zStart, float zEnd)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = RoadClass.Local,
                widthMeters = 6f,
                pointsXZ = new List<Vector2> { new(0f, zStart), new(0f, zEnd) }
            };
        }

        private static List<RoadPolyline> StraightRoad(float length = 200f)
        {
            return new List<RoadPolyline> { Road(0, 0f, length) };
        }

        /// <summary>Two collinear roads meeting end to end: lane 0's successor is lane 2's forward lane.</summary>
        private static List<RoadPolyline> TwoConnectedRoads()
        {
            return new List<RoadPolyline> { Road(0, 0f, 30f), Road(1, 30f, 60f) };
        }

        [Test]
        public void Advance_AcrossLaneJoin_ConsumesArcLengthIntoSuccessor()
        {
            var roads = TwoConnectedRoads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var lane = graph.Lanes[0];
            var successor = TrafficSuccessorPolicy.Choose(graph, 0, 0);
            Assert.GreaterOrEqual(successor, 0, "lane 0 must continue onto the second road");

            var connector = TrafficSuccessorPolicy.ConnectorGapMeters(graph, 0, successor);
            var kinematics = TrafficCarKinematics.OnLane(0, lane.Length - 1f, 0f);
            kinematics.NextLaneId = successor;

            // 1 m still on lane 0, then the connector, then 2 m into the successor.
            TrafficArcLength.Advance(graph, ref kinematics, 1f + connector + 2f, 1.5f, 3);

            Assert.AreEqual(successor, kinematics.LaneId);
            Assert.AreEqual(2f, kinematics.DistanceAlong, 0.05f);
            Assert.IsTrue(TrafficArcLength.TrySample(graph, kinematics, out var position, out _));
            var expected = graph.Lanes[successor].SamplePosition(2f);
            Assert.AreEqual(expected.z, position.z, 0.1f);
            Assert.AreEqual(expected.x, position.x, 0.05f);
        }

        [Test]
        public void Step_FollowingStoppedLeader_NeverClosesBelowMinimumGap()
        {
            var roads = StraightRoad();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var settings = MotionSettings();
            var follower = TrafficCarKinematics.OnLane(0, 0f, 12f);
            var leaderDistance = 100f;

            for (var step = 0; step < 1200; step++)
            {
                var gap = leaderDistance - follower.DistanceAlong;
                Assert.GreaterOrEqual(gap, settings.MinimumGapMeters - 0.05f,
                    $"gap {gap:F3} m at step {step}");

                var obstacles = new TrafficMotionObstacles(gap, float.PositiveInfinity, false);
                TrafficCarMotion.Step(graph, roads, ref follower, 0.05f, settings, obstacles, step);
            }

            Assert.Less(follower.Speed, 0.5f, "a car at the minimum gap must be effectively stopped");
            Assert.GreaterOrEqual(leaderDistance - follower.DistanceAlong, settings.MinimumGapMeters - 0.05f);
        }

        [Test]
        public void Step_BlockedJunction_StopsBeforeLaneEndAndNeverJoins()
        {
            var roads = TwoConnectedRoads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var settings = MotionSettings();
            var lane = graph.Lanes[0];
            var successor = TrafficSuccessorPolicy.Choose(graph, 0, 0);
            Assert.GreaterOrEqual(successor, 0);

            var kinematics = TrafficCarKinematics.OnLane(0, lane.Length - 5f, 4f);
            kinematics.NextLaneId = successor;
            var blocked = new TrafficMotionObstacles(float.PositiveInfinity, float.PositiveInfinity, true);

            for (var step = 0; step < 200; step++)
                TrafficCarMotion.Step(graph, roads, ref kinematics, 0.05f, settings, blocked, step);

            Assert.AreEqual(0, kinematics.LaneId, "a car must not enter a junction that denied it");
            Assert.AreEqual(lane.Length - 2.5f, kinematics.DistanceAlong, 0.05f);
            Assert.Less(kinematics.Speed, 0.01f);
        }

        [Test]
        public void SuccessorChoice_SkipsUTurnWhenAStraightSuccessorExists()
        {
            var successors = new[]
            {
                new TrafficLaneSuccessor(7, TrafficTurnKind.UTurn, 180f),
                new TrafficLaneSuccessor(9, TrafficTurnKind.Straight, 0f)
            };

            for (var seed = -8; seed <= 8; seed++)
                Assert.AreEqual(9, TrafficSuccessorPolicy.Choose(successors, seed));
        }

        [Test]
        public void Step_PlayerInCorridor_BrakesToZeroWithoutDrivingThrough()
        {
            var roads = StraightRoad();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var settings = MotionSettings();
            var kinematics = TrafficCarKinematics.OnLane(0, 4f, 8f);

            for (var step = 0; step < 200; step++)
            {
                var playerGap = Mathf.Max(0.1f, 4.5f - (kinematics.DistanceAlong - 4f));
                TrafficCarMotion.Step(graph, roads, ref kinematics, 0.05f, settings,
                    new TrafficMotionObstacles(float.PositiveInfinity, playerGap, false), step);
            }

            Assert.Less(kinematics.Speed, 0.01f);
            Assert.LessOrEqual(kinematics.DistanceAlong, 4f + 2.5f + 0.05f,
                "the car must stop before the player, not past them");
        }

        [Test]
        public void SuccessorChoice_NeverTakesUTurnWhileAnotherLaneExists()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, 0f, 50f),
                new()
                {
                    id = 1,
                    roadClass = RoadClass.Local,
                    widthMeters = 6f,
                    pointsXZ = new List<Vector2> { new(0f, 50f), new(50f, 50f) }
                },
                new()
                {
                    id = 2,
                    roadClass = RoadClass.Local,
                    widthMeters = 6f,
                    pointsXZ = new List<Vector2> { new(0f, 50f), new(-50f, 50f) }
                }
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());

            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var successors = graph.GetSuccessors(laneId);
                var hasNonUTurn = false;
                for (var i = 0; i < successors.Count; i++)
                    hasNonUTurn |= successors[i].Turn != TrafficTurnKind.UTurn;
                if (!hasNonUTurn) continue;

                for (var seed = -12; seed <= 12; seed++)
                {
                    var chosen = TrafficSuccessorPolicy.Choose(graph, laneId, seed, out var turn);
                    Assert.GreaterOrEqual(chosen, 0);
                    Assert.AreNotEqual(TrafficTurnKind.UTurn, turn,
                        $"lane {laneId} picked a U-turn at seed {seed}");
                }
            }
        }

        [Test]
        public void Spacing_LookAheadIntoSuccessorLane_CountsRemainingPlusConnector()
        {
            var roads = TwoConnectedRoads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var lane = graph.Lanes[0];
            var successor = TrafficSuccessorPolicy.Choose(graph, 0, 0);
            Assert.GreaterOrEqual(successor, 0);

            var follower = TrafficCarKinematics.OnLane(0, lane.Length - 4f, 3f);
            follower.NextLaneId = successor;
            var leader = TrafficCarKinematics.OnLane(successor, 3f, 0f);

            var gap = TrafficSpacing.GapAhead(graph, follower, leader, 1.5f);
            var expected = 4f + TrafficSuccessorPolicy.ConnectorGapMeters(graph, 0, successor) + 3f;
            Assert.AreEqual(expected, gap, 0.05f);
        }

        [Test]
        public void Step_TrueDeadEnd_TakesTheGraphUTurnAndNeverStalls()
        {
            var roads = StraightRoad(120f);
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var settings = MotionSettings();
            var forward = graph.Lanes[0];
            var successors = graph.GetSuccessors(0);

            // A true cul-de-sac keeps a graph U-turn connector, and the lane end now sits exactly on the
            // welded node, so the opposite carriageway is a zero-gap successor. No nearby-start shortcut
            // is needed or allowed.
            Assert.AreEqual(1, successors.Count);
            Assert.AreEqual(TrafficTurnKind.UTurn, successors[0].Turn);
            Assert.AreEqual(0f, TrafficSuccessorPolicy.ConnectorGapMeters(graph, 0, successors[0].LaneId), 0.001f);

            var kinematics = TrafficCarKinematics.OnLane(0, forward.Length - 0.5f, 3f);
            var usedJunctionJoin = false;
            for (var step = 0; step < 120 && kinematics.LaneId == 0; step++)
            {
                var result = TrafficCarMotion.Step(graph, roads, ref kinematics, 0.05f, settings,
                    TrafficMotionObstacles.Clear, step);
                usedJunctionJoin |= result.UsedJunctionJoin;
            }

            Assert.IsFalse(usedJunctionJoin, "the builder's graph successor must be used, not a wide rescue");
            Assert.AreNotEqual(0, kinematics.LaneId, "the car must not stall at the dead end");
            Assert.AreEqual(TrafficLane.ReverseDirection, graph.Lanes[kinematics.LaneId].Direction,
                "with no through lane available the car U-turns onto the opposite carriageway");
        }

        [Test]
        public void ChooseNext_PrefersAJoinableSuccessorOverADeadEnd()
        {
            var graph = TrafficLaneGraphBuilder.Build(TwoConnectedRoads(), LaneSettings());
            var successors = graph.GetSuccessors(0);
            Assert.GreaterOrEqual(successors.Count, 1);

            var choice = TrafficSuccessorPolicy.ChooseNext(graph, 0, 0, 1.5f, 6f);

            Assert.Greater(choice.LaneId, 0);
            Assert.LessOrEqual(choice.ConnectorGapMeters, 1.5f + 0.01f);
            Assert.IsFalse(choice.UsesJunctionJoin,
                "lane 0 continues straight onto the second road, so no wider search is needed");
        }

        [Test]
        public void ChooseNext_UsesTheGraphUTurnEvenWithNoWideSearchRadius()
        {
            // The dead end's U-turn is a real graph successor with a zero connector gap; the wide-search
            // radius is irrelevant now and must never be the reason a continuation exists.
            var graph = TrafficLaneGraphBuilder.Build(StraightRoad(120f), LaneSettings());
            var choice = TrafficSuccessorPolicy.ChooseNext(graph, 0, 0, 1.5f, 0f);

            Assert.GreaterOrEqual(choice.LaneId, 0);
            Assert.AreEqual(TrafficTurnKind.UTurn, choice.Turn);
            Assert.IsFalse(choice.UsesJunctionJoin);
        }

        [Test]
        public void PlayerCorridor_RequiresAheadInsideHalfWidth()
        {
            var car = Vector3.zero;
            var tangent = Vector3.forward;

            Assert.IsTrue(TrafficCarMotion.IsPlayerInCorridor(car, tangent, new Vector3(0f, 0f, 5f), 7f, 2f));
            Assert.IsTrue(TrafficCarMotion.IsPlayerInCorridor(car, tangent, new Vector3(1.9f, 0f, 6.9f), 7f, 2f));
            Assert.IsFalse(TrafficCarMotion.IsPlayerInCorridor(car, tangent, new Vector3(2.1f, 0f, 5f), 7f, 2f));
            Assert.IsFalse(TrafficCarMotion.IsPlayerInCorridor(car, tangent, new Vector3(0f, 0f, 8f), 7f, 2f));
            Assert.IsFalse(TrafficCarMotion.IsPlayerInCorridor(car, tangent, new Vector3(0f, 0f, -5f), 7f, 2f));
        }

        [Test]
        public void SpeedToStop_GrowsWithTheSquareRootOfDistance()
        {
            Assert.AreEqual(0f, TrafficCarMotion.SpeedToStop(0f, 6f), 0.001f);
            Assert.AreEqual(Mathf.Sqrt(2f * 6f * 10f), TrafficCarMotion.SpeedToStop(10f, 6f), 0.001f);
        }
    }
}
