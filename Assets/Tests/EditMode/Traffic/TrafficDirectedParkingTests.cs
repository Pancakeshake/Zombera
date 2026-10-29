using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Directed cars park at the destination projection clamped clear of the lane-end junction, not at
    ///     the lane end, and brake smoothly into that stop.
    /// </summary>
    [TestFixture]
    public sealed class TrafficDirectedParkingTests
    {
        private static TrafficLaneGraphSettings LaneSettings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 8f,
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
                widthMeters = 8f,
                pointsXZ = new List<Vector2>(points)
            };
        }

        private static TrafficSimulationSettings DirectedSettings()
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = 4,
                SpawnIntervalSeconds = 0.2f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 120f,
                DespawnSoftRadiusMeters = 400f,
                DespawnHardRadiusMeters = 800f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                MaxDirectedCars = 2,
                DirectedSpawnMinDistanceMeters = 20f,
                DirectedSpawnMaxDistanceMeters = 260f,
                DirectedCandidateCount = 16,
                CurbOffsetMeters = 2.5f,
                LeftHandTraffic = true,
                Motion = new TrafficMotionSettings()
            };
        }

        /// <summary>A 200 m straight split at x = 100 by a 100 m cross street: a four-way junction.</summary>
        private static List<RoadPolyline> JunctionRoads()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(200f, 0f)),
                Road(1, new Vector2(100f, -50f), new Vector2(100f, 50f))
            };
        }

        private static TrafficLaneGraph BuildTJunction()
        {
            return TrafficLaneGraphBuilder.Build(JunctionRoads(), LaneSettings());
        }

        /// <summary>The longest lane that ends at a welded junction (degree 3 or more).</summary>
        private static TrafficLane FindGoalLaneEndingAtJunction(TrafficLaneGraph graph)
        {
            TrafficLane best = null;
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.EndNodeId < 0 || lane.EndNodeId >= graph.NodeCount) continue;
                if (graph.Nodes[lane.EndNodeId].Degree < 3) continue;
                if (best != null && lane.Length <= best.Length) continue;
                best = lane;
            }

            Assert.That(best, Is.Not.Null, "the graph has no lane ending at a junction");
            return best;
        }

        [Test]
        public void DirectedCarParksAtTheProjectedLanePointNotTheJunction()
        {
            var graph = BuildTJunction();
            var goal = FindGoalLaneEndingAtJunction(graph);
            var destination = goal.SamplePosition(goal.Length * 0.5f);
            var settings = DirectedSettings();
            settings.DirectedSpawnMaxDistanceMeters = 45f;
            var simulation = new TrafficSimulation(graph, JunctionRoads(), settings, 31)
            {
                DesiredCount = 0
            };

            var focus = goal.SamplePosition(0f);
            simulation.Step(1f / 30f, focus, false, Vector3.zero, 0f);
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, destination, 1f);
            Assert.That(carId, Is.GreaterThan(0), "the junction graph should offer a routed spawn lane");

            var car = RunDirectedToArrival(simulation, focus, carId, out _);
            var lane = graph.Lanes[car.Kinematics.LaneId];
            Assert.That(lane.Id, Is.EqualTo(goal.Id), "the car should park on the goal lane, not a detour");

            Assert.That(graph.TryGetNearestLane(destination, out var projectionLane, out var projection),
                Is.True);
            Assert.That(projectionLane, Is.EqualTo(goal.Id));
            Assert.That(car.Kinematics.DistanceAlong, Is.EqualTo(projection).Within(3f),
                "a mid-lane destination must park at its projection, not at the lane end");
            Assert.That(car.Kinematics.DistanceAlong, Is.GreaterThanOrEqualTo(
                settings.JunctionClearanceMeters - 0.01f));
            Assert.That(lane.Length - car.Kinematics.DistanceAlong, Is.GreaterThanOrEqualTo(
                settings.JunctionClearanceMeters - 0.01f));
        }

        [Test]
        public void DirectedCarParksAtTheJunctionClearanceNearTheLaneEnd()
        {
            var graph = BuildTJunction();
            var goal = FindGoalLaneEndingAtJunction(graph);
            var destination = goal.SamplePosition(goal.Length - 2f);
            var settings = DirectedSettings();
            settings.DirectedSpawnMaxDistanceMeters = 60f;
            var simulation = new TrafficSimulation(graph, JunctionRoads(), settings, 37)
            {
                DesiredCount = 0
            };

            var focus = goal.SamplePosition(0f);
            simulation.Step(1f / 30f, focus, false, Vector3.zero, 0f);
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, destination, 1f);
            Assert.That(carId, Is.GreaterThan(0));

            var car = RunDirectedToArrival(simulation, focus, carId, out _);
            var lane = graph.Lanes[car.Kinematics.LaneId];
            Assert.That(lane.Id, Is.EqualTo(goal.Id));
            Assert.That(graph.TryGetNearestLane(destination, out _, out var projection), Is.True);

            var expected = lane.Length - settings.JunctionClearanceMeters;
            Assert.That(car.Kinematics.DistanceAlong, Is.EqualTo(expected).Within(0.5f),
                "a destination 2 m from the junction must park at the clearance, not in the junction");
            Assert.That(car.Kinematics.DistanceAlong, Is.LessThan(projection),
                "the clearance must pull the stop back from the near-end projection");
            Assert.That(lane.Length - car.Kinematics.DistanceAlong, Is.GreaterThanOrEqualTo(
                settings.JunctionClearanceMeters - 0.01f));
            Assert.That(car.IsParked, Is.True);
            Assert.That(car.Kinematics.Speed, Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void DirectedMotionBrakesSmoothlyIntoTheParkDistance()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(0f, 300f))
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var lane = graph.Lanes[0];
            for (var i = 1; i < graph.LaneCount; i++)
            {
                if (graph.Lanes[i].Length > lane.Length) lane = graph.Lanes[i];
            }

            var settings = DirectedSettings();
            var stopDistance = lane.Length - 100f;
            var dt = 1f / 30f;
            var kinematics = TrafficCarKinematics.OnLane(lane.Id, 0f,
                settings.Motion.LocalSpeedMetersPerSecond);
            var previousSpeed = kinematics.Speed;
            var maxDeceleration = 0f;

            for (var tick = 0; tick < 3000; tick++)
            {
                var result = TrafficCarMotion.Step(graph, roads, ref kinematics, dt, settings.Motion,
                    TrafficMotionObstacles.Clear, tick, -1, true, stopDistance);
                var deceleration = (previousSpeed - result.Speed) / dt;
                if (kinematics.DistanceAlong >= stopDistance - 30f && deceleration > maxDeceleration)
                    maxDeceleration = deceleration;
                previousSpeed = result.Speed;
                if (kinematics.Speed <= 0.0001f && kinematics.DistanceAlong >= stopDistance - 0.05f) break;
            }

            Assert.That(kinematics.DistanceAlong, Is.EqualTo(stopDistance).Within(0.05f),
                "the car must stop at the park distance, not overshoot it");
            Assert.That(kinematics.Speed, Is.LessThan(0.001f), "the car must be stopped at the park tick");
            Assert.That(maxDeceleration, Is.LessThanOrEqualTo(
                    settings.Motion.BrakingMetersPerSecondSquared + 0.05f),
                $"max deceleration {maxDeceleration:F3} m/s^2 exceeds the model braking limit");
            Assert.That(maxDeceleration, Is.GreaterThan(0.5f),
                "the car must brake into the park point instead of snapping to zero");
        }

        private static TrafficSimCar RunDirectedToArrival(TrafficSimulation simulation, Vector3 focus,
            int carId, out TrafficArrivalEvent arrival)
        {
            arrival = default;
            var arrived = false;
            for (var tick = 0; tick < 9000 && !arrived; tick++)
            {
                simulation.Step(1f / 30f, focus, false, Vector3.zero, 0f);
                if (simulation.ArrivedThisStep.Count == 0) continue;
                arrival = simulation.ArrivedThisStep[0];
                arrived = true;
            }

            Assert.That(arrived, Is.True, "directed car did not arrive within 300 simulated seconds");
            Assert.That(arrival.CarId, Is.EqualTo(carId));
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                if (simulation.Cars[i].Id == carId) return simulation.Cars[i];
            }

            Assert.Fail($"directed car {carId} is not in the simulation");
            return null;
        }
    }
}
