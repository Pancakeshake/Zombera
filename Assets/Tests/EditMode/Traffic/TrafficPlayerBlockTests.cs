using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The player-block rules: honk once per block after 2.5 s, give up after 8 s and turn slowly onto
    ///     the lane's opposite-direction twin, propagate the block to the queue behind, and keep waiting when
    ///     there is no twin at all.
    /// </summary>
    [TestFixture]
    public sealed class TrafficPlayerBlockTests
    {
        private const float TickSeconds = 1f / 30f;

        private static RoadPolyline StraightRoad()
        {
            return new RoadPolyline
            {
                id = 1,
                roadClass = RoadClass.Local,
                widthMeters = 6f,
                pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
            };
        }

        private static List<RoadPolyline> Roads()
        {
            return new List<RoadPolyline> { StraightRoad() };
        }

        private static TrafficLaneGraphSettings LaneSettings(bool twoWay)
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true,
                BuildOppositeDirectionLanes = twoWay
            };
        }

        private static TrafficSimulationSettings Settings(int maxCars)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = maxCars,
                SpawnIntervalSeconds = 0.1f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 60f,
                DespawnSoftRadiusMeters = 120f,
                DespawnHardRadiusMeters = 200f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                Motion = new TrafficMotionSettings()
            };
        }

        private static TrafficSimulation SpawnCars(TrafficLaneGraph graph, List<RoadPolyline> roads, int count)
        {
            var simulation = new TrafficSimulation(graph, roads, Settings(count), 37);
            for (var tick = 0; tick < 400 && simulation.ActiveCount < count; tick++)
            {
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
            }

            Assert.That(simulation.ActiveCount, Is.EqualTo(count), "fixture must spawn the requested cars");
            return simulation;
        }

        /// <summary>Places cars at 8 m spacing behind the player, all on the forward lane of the same road.</summary>
        private static Vector3 PlaceQueue(TrafficSimulation simulation, TrafficLaneGraph graph, int laneId,
            float frontDistance, int count)
        {
            var lane = graph.Lanes[laneId];
            for (var i = 0; i < count; i++)
            {
                var car = simulation.Cars[i];
                var distance = frontDistance - 8f * i;
                car.Kinematics = TrafficCarKinematics.OnLane(laneId, distance, 0f);
                car.Position = lane.SamplePosition(distance);
                car.Tangent = lane.SampleTangent(distance);
                car.State = TrafficMotionState.Running;
            }

            return lane.SamplePosition(frontDistance + 2f);
        }

        private static void Step(TrafficSimulation simulation, Vector3 player, float seconds)
        {
            var ticks = Mathf.RoundToInt(seconds / TickSeconds);
            for (var tick = 0; tick < ticks; tick++)
                simulation.Step(TickSeconds, player, true, player, 0f);
        }

        [Test]
        public void LaneGraph_PairsEachLaneWithTheOppositeDirectionLaneOfTheSameRoad()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            Assert.That(graph.LaneCount, Is.EqualTo(2));

            var forward = graph.Lanes[0];
            var reverse = graph.Lanes[1];
            Assert.That(forward.TwinLaneId, Is.EqualTo(reverse.Id));
            Assert.That(reverse.TwinLaneId, Is.EqualTo(forward.Id));
            Assert.That(forward.Direction, Is.EqualTo(TrafficLane.ForwardDirection));
            Assert.That(reverse.Direction, Is.EqualTo(TrafficLane.ReverseDirection));
            Assert.That(graph.GetTwinDistanceAlong(0, 100f), Is.EqualTo(reverse.Length - 100f).Within(0.01f));
        }

        [Test]
        public void Network_WithoutOppositeDirectionLanes_HasNoTwin()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(false));
            Assert.That(graph.LaneCount, Is.EqualTo(1));
            Assert.That(graph.Lanes[0].TwinLaneId, Is.EqualTo(-1));
            Assert.That(graph.GetTwinDistanceAlong(0, 10f), Is.LessThan(0f));
        }

        [Test]
        public void PlayerBlock_HonksOnceThenTurnsOntoTheTwinLane()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 1);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);
            var car = simulation.Cars[0];

            Step(simulation, player, 2.6f);
            Assert.That(car.HonkCount, Is.EqualTo(1), "the first honk must land at 2.5 s of continuous block");
            Assert.That(simulation.HonkTotal, Is.EqualTo(1));
            Assert.That(car.IsTurningAround, Is.False, "2.5 s is a honk, not a give-up");

            Step(simulation, player, 5.5f);
            Assert.That(car.IsTurningAround, Is.True, "8 s of block must start the give-up U-turn");
            Assert.That(car.State, Is.EqualTo(TrafficMotionState.TurningAround));
            Assert.That(simulation.UTurnTotal, Is.EqualTo(1));

            var previous = car.Position;
            var maxJump = 0f;
            for (var tick = 0; tick < 130; tick++)
            {
                simulation.Step(TickSeconds, player, true, player, 0f);
                maxJump = Mathf.Max(maxJump, Vector3.Distance(previous, car.Position));
                previous = car.Position;
                if (!car.IsTurningAround) break;
            }

            Assert.That(maxJump, Is.LessThan(1f), "the timed manoeuvre must never teleport the car");
            Assert.That(car.IsTurningAround, Is.False);
            Assert.That(car.Kinematics.LaneId, Is.EqualTo(graph.Lanes[0].TwinLaneId));
            var lane = graph.Lanes[car.Kinematics.LaneId];
            Assert.That(Vector3.Distance(car.Position, lane.SamplePosition(car.Kinematics.DistanceAlong)),
                Is.LessThan(0.5f), "the U-turn must end on the twin lane");
            Assert.That(car.HonkCount, Is.EqualTo(1), "one block honks exactly once");
        }

        [Test]
        public void PlayerBlock_QueueBehindTurnsWithinTheBound()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 3);
            var player = PlaceQueue(simulation, graph, 0, 100f, 3);

            Step(simulation, player, 8.2f);
            Assert.That(simulation.UTurnTotal, Is.GreaterThanOrEqualTo(3),
                "the 2nd and 3rd cars are chain-blocked and give up with the leader");

            Step(simulation, player, 3.5f);
            var twinId = graph.Lanes[0].TwinLaneId;
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                var car = simulation.Cars[i];
                Assert.That(car.Kinematics.LaneId, Is.EqualTo(twinId), $"car {i} must end on the twin lane");
                Assert.That(car.HonkCount, Is.EqualTo(1), $"car {i} honks once per block");
            }

            Assert.That(simulation.BlockedNoTwinTotal, Is.EqualTo(0));
        }

        [Test]
        public void PlayerBlock_OneWayRoad_WaitsAndCountsBlockedNoTwin()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(false));
            var simulation = SpawnCars(graph, Roads(), 1);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);
            var car = simulation.Cars[0];

            Step(simulation, player, 12f);

            Assert.That(car.IsTurningAround, Is.False, "a one-way road has nowhere to turn");
            Assert.That(car.State, Is.EqualTo(TrafficMotionState.StoppedForPlayer));
            Assert.That(car.BlockedNoTwin, Is.True);
            Assert.That(simulation.BlockedNoTwinTotal, Is.EqualTo(1));
            Assert.That(simulation.UTurnTotal, Is.EqualTo(0));
            Assert.That(car.HonkCount, Is.EqualTo(1));
        }

        [Test]
        public void PlayerBlock_ConcurrentTurnsKeepDistinctLandings()
        {
            var roads = Roads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings(true));
            var simulation = SpawnCars(graph, roads, 3);
            var player = PlaceQueue(simulation, graph, 0, 100f, 2);
            var front = simulation.Cars[0];
            var rear = simulation.Cars[1];
            var blocker = simulation.Cars[2];
            var twin = graph.Lanes[graph.Lanes[0].TwinLaneId];
            MoveToLane(blocker, twin, twin.Id, twin.Length - 90f + 0.2f);
            blocker.IsParked = true;

            Step(simulation, player, 8.2f);

            Assert.That(front.IsTurningAround && rear.IsTurningAround, Is.True);
            Assert.That(front.UTurnPlan.TwinLaneId, Is.EqualTo(rear.UTurnPlan.TwinLaneId));
            Assert.That(Mathf.Abs(front.UTurnPlan.TwinDistanceAlong - rear.UTurnPlan.TwinDistanceAlong),
                Is.GreaterThanOrEqualTo(7.99f));
        }

        [Test]
        public void PlayerBlock_TwinMergeHeld_IsNotNoTwinAndRetriesEachSecond()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 4);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);
            var car = simulation.Cars[0];
            var twinId = graph.Lanes[0].TwinLaneId;
            var twin = graph.Lanes[twinId];
            var landing = twin.Length - (100f - 2f);

            var ticks = Mathf.RoundToInt(8.5f / TickSeconds);
            for (var tick = 0; tick < ticks; tick++)
            {
                simulation.Step(TickSeconds, player, true, player, 0f);
                PinBlockers(simulation, twin, twinId, landing);
            }

            Assert.That(car.IsTurningAround, Is.False, "a packed merge window must not start a turn");
            Assert.That(car.BlockedNoTwin, Is.False, "a held twin lane is not a lane without a twin");
            Assert.That(car.BlockedTwinHeld, Is.True, "the refusal is counted as a held twin merge");
            Assert.That(simulation.BlockedNoTwinTotal, Is.EqualTo(0));
            Assert.That(simulation.BlockedTwinHeldTotal, Is.GreaterThanOrEqualTo(1));

            // The blockers move on: the car must retry on its one-second cadence and clear.
            for (var i = 1; i < simulation.Cars.Count; i++)
                MoveToLane(simulation.Cars[i], graph.Lanes[0], 0, 60f - 8f * (i - 1));

            Step(simulation, player, 1.2f);
            Assert.That(car.IsTurningAround, Is.True,
                "a twin-held car must retry the merge each second, not wait forever");
        }

        private static void PinBlockers(TrafficSimulation simulation, TrafficLane twin, int twinId,
            float landing)
        {
            MoveToLane(simulation.Cars[1], twin, twinId, landing);
            MoveToLane(simulation.Cars[2], twin, twinId, landing - 8f);
            MoveToLane(simulation.Cars[3], twin, twinId, landing + 8f);
        }

        private static void MoveToLane(TrafficSimCar car, TrafficLane lane, int laneId, float distance)
        {
            car.Kinematics = TrafficCarKinematics.OnLane(laneId, distance, 0f);
            car.Position = lane.SamplePosition(distance);
            car.Tangent = lane.SampleTangent(distance);
            car.State = TrafficMotionState.Running;
        }

        [Test]
        public void PlayerBlock_PlayerLeavesBeforeGiveUp_NoUTurnAndCarResumes()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 1);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);
            var car = simulation.Cars[0];

            Step(simulation, player, 5f);
            Assert.That(car.IsTurningAround, Is.False);

            for (var tick = 0; tick < 180; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.UTurnTotal, Is.EqualTo(0), "no give-up once the player has gone");
            Assert.That(car.IsTurningAround, Is.False);
            Assert.That(car.Kinematics.Speed, Is.GreaterThan(1f), "the car must resume after the player leaves");
            Assert.That(car.PlayerBlockedSeconds, Is.EqualTo(0f));
        }

        [Test]
        public void PlayerBlock_TurnPathKeepsTwoMetresFromThePlayer()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 1);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);
            var car = simulation.Cars[0];

            Step(simulation, player, 8.2f);
            Assert.That(car.IsTurningAround, Is.True);

            for (var tick = 0; tick < 120 && car.IsTurningAround; tick++)
            {
                simulation.Step(TickSeconds, player, true, player, 0f);
                if (car.Kinematics.Speed <= 0.1f) continue;
                Assert.That(Vector3.Distance(car.Position, player), Is.GreaterThanOrEqualTo(2f - 0.001f),
                    $"tick {tick} put the manoeuvre inside the 2 m player ring");
            }
        }

        [Test]
        public void SuccessorChoice_SkipsAPlayerBlockedLaneWhileAnotherIsLegal()
        {
            var roads = new List<RoadPolyline>
            {
                StraightRoadAt(0, new Vector2(0f, 0f), new Vector2(0f, 50f)),
                StraightRoadAt(1, new Vector2(0f, 50f), new Vector2(0f, 100f)),
                StraightRoadAt(2, new Vector2(0f, 50f), new Vector2(50f, 50f))
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings(true));
            var successors = graph.GetSuccessors(0);
            Assert.That(successors.Count, Is.GreaterThanOrEqualTo(2), "fixture needs two legal continuations");

            var blocked = -1;
            for (var i = 0; i < successors.Count; i++)
            {
                if (successors[i].Turn == TrafficTurnKind.UTurn) continue;
                blocked = successors[i].LaneId;
                break;
            }

            Assert.That(blocked, Is.GreaterThanOrEqualTo(0), "fixture needs a non-U-turn continuation to block");
            for (var seed = -6; seed <= 6; seed++)
            {
                var choice = TrafficSuccessorPolicy.ChooseNext(graph, 0, seed, 1.5f, 6f, new[] { blocked });
                Assert.That(choice.LaneId, Is.Not.EqualTo(blocked),
                    $"seed {seed} joined the player-blocked lane although another was legal");
            }

            var allBlocked = new List<int>();
            for (var i = 0; i < successors.Count; i++) allBlocked.Add(successors[i].LaneId);
            var fallback = TrafficSuccessorPolicy.ChooseNext(graph, 0, 0, 1.5f, 6f, allBlocked);
            Assert.That(fallback.LaneId, Is.GreaterThanOrEqualTo(0),
                "when every successor is blocked one must still be chosen");
        }

        private static RoadPolyline StraightRoadAt(int id, Vector2 start, Vector2 end)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = RoadClass.Local,
                widthMeters = 6f,
                pointsXZ = new List<Vector2> { start, end }
            };
        }
    }
}
