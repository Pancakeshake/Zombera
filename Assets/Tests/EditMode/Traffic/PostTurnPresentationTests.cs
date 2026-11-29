using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The post-U-turn smoothing is a presentation accessor only: gameplay Position/Tangent, state and
    ///     events stay raw, and Unity/the offline harness read the blended pose. The turn-phase flag covers
    ///     the blend so a stopped car cannot be picked or detached mid-chord.
    /// </summary>
    [TestFixture]
    public sealed class PostTurnPresentationTests
    {
        private const float Dt = 1f / 30f;

        private static List<RoadPolyline> Roads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 1,
                    roadClass = RoadClass.Local,
                    widthMeters = 6f,
                    pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
                }
            };
        }

        private static TrafficSimulation Simulation(float window, out TrafficLane lane)
        {
            var roads = Roads();
            var graph = TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true,
                BuildOppositeDirectionLanes = true
            });
            lane = graph.Lanes[0];
            var settings = new TrafficSimulationSettings
            {
                MaxActiveCars = 1,
                SpawnIntervalSeconds = 10f,
                Motion = new TrafficMotionSettings { CornerRoundingHalfWindowMeters = window }
            };
            return new TrafficSimulation(graph, roads, settings, 37) { DesiredCount = 0 };
        }

        private static TrafficSimCar AddCar(TrafficSimulation simulation, TrafficLane lane)
        {
            var car = new TrafficSimCar
            {
                Id = 1,
                Kinematics = TrafficCarKinematics.OnLane(lane.Id, 40f, 0f),
                Position = lane.SamplePosition(40f),
                Tangent = lane.SampleTangent(40f)
            };
            CarsOf(simulation).Add(car);
            return car;
        }

        [Test]
        public void Accessor_BlendsOnlyItsOutput_AndNeverWritesGameplayPose()
        {
            var simulation = Simulation(5f, out var lane);
            var car = AddCar(simulation, lane);
            var finishPosition = car.Position;
            var targetPosition = finishPosition + new Vector3(2f, 0f, 0f);
            var rawTangent = Vector3.right;
            car.Position = targetPosition;
            car.Tangent = rawTangent;
            car.PostTurnPoseFromPosition = finishPosition;
            car.PostTurnPoseFromTangent = Vector3.forward;
            car.PostTurnPoseStartSeconds = simulation.ElapsedSeconds;

            simulation.GetPresentationPose(car, out var startPosition, out var startTangent);
            Assert.That(Vector3.Distance(startPosition, finishPosition), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(startTangent, Vector3.forward), Is.LessThan(1e-4f));
            Assert.That(car.Position, Is.EqualTo(targetPosition), "the accessor must not write Position");
            Assert.That(car.Tangent, Is.EqualTo(rawTangent), "the accessor must not write Tangent");
            Assert.That(simulation.IsPostTurnPresentationBlending(car), Is.True);

            // Focus on the car: the lane sits 160 m from the origin, past DespawnSoftRadiusMeters, and with
            // DesiredCount 0 the first step despawned it. Step also re-derives the raw pose from the lane
            // kinematics (the car pulls away), so the blend target is the raw pose the step wrote.
            simulation.Step(0.25f, finishPosition, false, Vector3.zero, 0f);
            var rawMid = car.Position;
            simulation.GetPresentationPose(car, out var midPosition, out var midTangent);
            var expectedMid = Vector3.Lerp(finishPosition, rawMid, 0.5f);
            Assert.That(Vector3.Distance(midPosition, expectedMid), Is.LessThan(1e-4f));
            Assert.That(midTangent.x, Is.GreaterThan(0.7f));
            Assert.That(midTangent.z, Is.GreaterThan(0.7f));
            Assert.That(car.Position, Is.EqualTo(rawMid), "the accessor must not write Position");

            simulation.Step(0.25f, finishPosition, false, Vector3.zero, 0f);
            simulation.GetPresentationPose(car, out var endPosition, out var endTangent);
            Assert.That(Vector3.Distance(endPosition, car.Position), Is.LessThan(1e-4f));
            Assert.That(endTangent, Is.EqualTo(car.Tangent));
            Assert.That(simulation.IsPostTurnPresentationBlending(car), Is.False);
        }

        [Test]
        public void Tick_StartsOnTheFirstStoppedSuccessor_AndWaitsOtherwise()
        {
            var simulation = Simulation(5f, out var lane);
            var car = AddCar(simulation, lane);
            Arm(simulation, car);
            Assert.That(car.PostTurnPoseStartSeconds, Is.EqualTo(-2f));

            car.Kinematics.NextLaneId = -1;
            car.Kinematics.Speed = 0f;
            Tick(simulation, car);
            Assert.That(car.PostTurnPoseStartSeconds, Is.EqualTo(-2f), "no successor must not spend the blend");

            car.Kinematics.NextLaneId = lane.Id;
            car.Kinematics.Speed = 1f;
            Tick(simulation, car);
            Assert.That(car.PostTurnPoseStartSeconds, Is.EqualTo(-1f), "a moving acquisition is untouched");

            Arm(simulation, car);
            car.Kinematics.NextLaneId = lane.Id;
            car.Kinematics.Speed = 0f;
            Tick(simulation, car);
            Assert.That(car.PostTurnPoseStartSeconds, Is.EqualTo(simulation.ElapsedSeconds));
            Assert.That(simulation.IsPostTurnPresentationBlending(car), Is.True);
        }

        [Test]
        public void RoundingOff_IsANoOp()
        {
            var simulation = Simulation(0f, out var lane);
            var car = AddCar(simulation, lane);
            car.PostTurnPoseStartSeconds = -1f;
            Arm(simulation, car);
            Tick(simulation, car);
            simulation.GetPresentationPose(car, out var position, out var tangent);
            Assert.That(car.PostTurnPoseStartSeconds, Is.EqualTo(-1f));
            Assert.That(position, Is.EqualTo(car.Position));
            Assert.That(tangent, Is.EqualTo(car.Tangent));
        }

        [Test]
        public void Lifecycle_ClearsOnResetRemoveReuseAndDirectedRelease()
        {
            var simulation = Simulation(5f, out var lane);
            var car = AddCar(simulation, lane);
            Arm(simulation, car);
            simulation.Reset();
            Assert.That(car.PostTurnPoseStartSeconds, Is.EqualTo(-1f), "graph reset must clear the carrier");

            var reused = Spawn(simulation, lane, 50f);
            Assert.That(reused.PostTurnPoseStartSeconds, Is.EqualTo(-1f), "pooled reuse must start inactive");
            reused.PostTurnPoseStartSeconds = 0f;
            Assert.That(simulation.TryRemoveCar(reused.Id), Is.True);
            Assert.That(reused.PostTurnPoseStartSeconds, Is.EqualTo(-1f), "despawn/detach must clear");

            var directed = new TrafficSimCar
            {
                Id = 99,
                IsDirected = true,
                IsParked = true,
                PostTurnPoseStartSeconds = -2f,
                Kinematics = TrafficCarKinematics.OnLane(lane.Id, 60f, 0f),
                Position = lane.SamplePosition(60f),
                Tangent = lane.SampleTangent(60f)
            };
            CarsOf(simulation).Add(directed);
            Assert.That(simulation.ReleaseDirectedCar(directed.Id), Is.True);
            Assert.That(directed.PostTurnPoseStartSeconds, Is.EqualTo(-1f),
                "directed release must not carry a stale continuation");
        }

        private static List<TrafficSimCar> CarsOf(TrafficSimulation simulation)
        {
            return (List<TrafficSimCar>)typeof(TrafficSimulation)
                .GetField("_cars", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(simulation)!;
        }

        private static TrafficSimCar Spawn(TrafficSimulation simulation, TrafficLane lane, float distance)
        {
            typeof(TrafficSimulation)
                .GetMethod("SpawnCar", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(simulation, new object[]
                {
                    lane.Id, distance, lane.SamplePosition(distance), lane.SampleTangent(distance)
                });
            var cars = CarsOf(simulation);
            return cars[cars.Count - 1];
        }

        private static void Arm(TrafficSimulation simulation, TrafficSimCar car)
        {
            typeof(TrafficSimulation)
                .GetMethod("ArmPostTurnPresentationPose", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(simulation, new object[] { car });
        }

        private static void Tick(TrafficSimulation simulation, TrafficSimCar car)
        {
            typeof(TrafficSimulation)
                .GetMethod("TickPostTurnPresentationPose", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(simulation, new object[] { car });
        }
    }
}
