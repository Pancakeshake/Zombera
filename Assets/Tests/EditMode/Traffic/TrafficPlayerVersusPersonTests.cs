using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The player is a squad body too: the binding feeds the roster to the people list, and the pure
    ///     motion core can see a finite player gap and a finite person gap in the same tick. The nearer
    ///     obstacle must name the reported state, and the player's own body must be excluded from the list.
    /// </summary>
    [TestFixture]
    public sealed class TrafficPlayerVersusPersonTests
    {
        private static TrafficLaneGraph BuildStraight(out List<RoadPolyline> roads)
        {
            roads = new List<RoadPolyline>
            {
                new()
                {
                    id = 1,
                    roadClass = RoadClass.Highway,
                    widthMeters = 6f,
                    pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
                }
            };
            return TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true,
                BuildOppositeDirectionLanes = true
            });
        }

        private static int ForwardLane(TrafficLaneGraph graph)
        {
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                if (graph.Lanes[laneId].Direction == TrafficLane.ForwardDirection)
                    return laneId;
            }

            Assert.Fail("fixture needs a forward lane");
            return -1;
        }

        private static TrafficMotionState StepState(float playerGap, float personGap)
        {
            var graph = BuildStraight(out var roads);
            var settings = new TrafficMotionSettings { PeopleCorridorHalfWidthMeters = 1.5f };
            var kinematics = TrafficCarKinematics.OnLane(ForwardLane(graph), 100f, 5f);
            var obstacles = new TrafficMotionObstacles(float.PositiveInfinity, playerGap, false, null,
                personGap);
            var result = TrafficCarMotion.Step(graph, roads, ref kinematics, 1f / 30f, settings, obstacles, 0);
            return result.State;
        }

        [Test]
        public void BothAhead_PlayerNearer_ReadsStoppedForPlayer()
        {
            Assert.That(StepState(playerGap: 4f, personGap: 6f),
                Is.EqualTo(TrafficMotionState.StoppedForPlayer),
                "the person branch must not overwrite the nearer player's state");
        }

        [Test]
        public void BothAhead_PersonNearer_ReadsStoppedForPerson()
        {
            Assert.That(StepState(playerGap: 6f, personGap: 4f),
                Is.EqualTo(TrafficMotionState.StoppedForPerson),
                "the nearer person must name the state");
        }

        [Test]
        public void EachAlone_KeepsItsOwnState()
        {
            Assert.That(StepState(4f, float.PositiveInfinity),
                Is.EqualTo(TrafficMotionState.StoppedForPlayer));
            Assert.That(StepState(float.PositiveInfinity, 4f),
                Is.EqualTo(TrafficMotionState.StoppedForPerson));
        }

        [Test]
        public void SquadBody_IsAPedestrianExceptWhenItIsThePlayer()
        {
            Assert.That(TrafficSimulation.CountsAsTrafficPerson(true, false, false), Is.True,
                "a living, unseated squad member is a pedestrian");
            Assert.That(TrafficSimulation.CountsAsTrafficPerson(true, false, true), Is.False,
                "the player's own unit is already the player route, not a pedestrian");
            Assert.That(TrafficSimulation.CountsAsTrafficPerson(false, false, false), Is.False);
            Assert.That(TrafficSimulation.CountsAsTrafficPerson(true, true, false), Is.False);
        }
    }
}
