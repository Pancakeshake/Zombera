using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The pure contract behind the read-only SFX accessors: the honk events the binding forwards to
    ///     <c>TrafficSystem.CarHonked</c> (car id + world position, same frame, once per block) and the
    ///     per-car state a <c>TrafficCarSnapshot</c> copies. No scene or prefab is needed.
    /// </summary>
    [TestFixture]
    public sealed class TrafficSfxAccessorTests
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
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);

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

        /// <summary>One tick at a time, stopping on the step that raised the first honk.</summary>
        private static TrafficHonkEvent StepUntilHonk(TrafficSimulation simulation, Vector3 player,
            float maxSeconds)
        {
            var ticks = Mathf.RoundToInt(maxSeconds / TickSeconds);
            for (var tick = 0; tick < ticks; tick++)
            {
                simulation.Step(TickSeconds, player, true, player, 0f);
                if (simulation.HonkedThisStep.Count > 0) return simulation.HonkedThisStep[0];
            }

            Assert.Fail($"no honk within {maxSeconds} s of a continuous player block");
            return default;
        }

        [Test]
        public void HonkEvent_CarriesTheCarIdAndPositionTheBindingForwards()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 1);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);
            var car = simulation.Cars[0];

            var honk = StepUntilHonk(simulation, player, 4f);

            Assert.That(honk.CarId, Is.EqualTo(car.Id), "the event must name the car the snapshot indexes");
            Assert.That(honk.Position, Is.EqualTo(car.Position), "the event carries the car's current world position");
            Assert.That(honk.BlockedSeconds, Is.GreaterThanOrEqualTo(2.5f));
            Assert.That(honk.ChainBlocked, Is.False, "the car that sees the player is not chain-blocked");
            Assert.That(simulation.HonkedThisStep.Count, Is.EqualTo(1));
        }

        [Test]
        public void HonkEvents_AreClearedByTheNextStepSoTheBindingForwardsThemOnce()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 1);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);

            var honk = StepUntilHonk(simulation, player, 4f);
            Assert.That(honk.CarId, Is.GreaterThan(0));

            simulation.Step(TickSeconds, player, true, player, 0f);

            Assert.That(simulation.HonkedThisStep, Is.Empty, "a host that reads the step's list cannot forward a honk twice");
            Assert.That(simulation.HonkTotal, Is.EqualTo(1), "one block honks exactly once");
        }

        [Test]
        public void HonkEvent_QueueFollowerIsMarkedChainBlocked()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 2);
            var player = PlaceQueue(simulation, graph, 0, 100f, 2);
            var leaderId = simulation.Cars[0].Id;
            var followerId = simulation.Cars[1].Id;
            var events = new List<TrafficHonkEvent>();

            for (var tick = 0; tick < Mathf.RoundToInt(6f / TickSeconds); tick++)
            {
                simulation.Step(TickSeconds, player, true, player, 0f);
                for (var i = 0; i < simulation.HonkedThisStep.Count; i++)
                    events.Add(simulation.HonkedThisStep[i]);
            }

            var leader = events.Find(e => e.CarId == leaderId);
            var follower = events.Find(e => e.CarId == followerId);
            Assert.That(leader.CarId, Is.EqualTo(leaderId), "the car that sees the player must honk");
            Assert.That(leader.ChainBlocked, Is.False);
            Assert.That(follower.CarId, Is.EqualTo(followerId), "the queue member behind it must honk too");
            Assert.That(follower.ChainBlocked, Is.True, "a queue member is blocked through its leader");
        }

        [Test]
        public void SnapshotState_MovingCarReportsPositiveSimulationSpeedAndNoBlock()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 1);
            var car = simulation.Cars[0];

            for (var tick = 0; tick < 90; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(car.Kinematics.Speed, Is.GreaterThan(1f), "speed is the snapshot's engine-loop input");
            Assert.That(car.PlayerBlockedLastTick, Is.False);
            Assert.That(car.IsTurningAround, Is.False);
        }

        [Test]
        public void SnapshotState_PlayerBlockedCarReportsZeroSpeedAndTheBlockFlag()
        {
            var graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings(true));
            var simulation = SpawnCars(graph, Roads(), 1);
            var player = PlaceQueue(simulation, graph, 0, 100f, 1);
            var car = simulation.Cars[0];

            for (var tick = 0; tick < Mathf.RoundToInt(3f / TickSeconds); tick++)
                simulation.Step(TickSeconds, player, true, player, 0f);

            Assert.That(car.Kinematics.Speed, Is.LessThan(0.5f), "a player-blocked car is stopped, so its loop idles");
            Assert.That(car.PlayerBlockedLastTick, Is.True, "the block flag is the snapshot's IsBlockedByPlayer");
            Assert.That(car.IsTurningAround, Is.False, "3 s is a honk, not the 8 s give-up U-turn");
        }
    }
}
