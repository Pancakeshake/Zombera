using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Every path that places a car outside <see cref="TrafficArcLength.Advance" /> must forget the
    ///     previous-lane chain and the last reported tangent. A stale previous lane makes corner rounding
    ///     sample a road the car never drove; a stale reported tangent makes the yaw ceiling clamp across a
    ///     teleport. One test per path, with the real simulation.
    /// </summary>
    [TestFixture]
    public sealed class TrafficTurnTrailTests
    {
        private const float Dt = 1f / 30f;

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

        private static List<RoadPolyline> StraightRoad() =>
            new() { Road(0, new Vector2(-200f, 0f), new Vector2(200f, 0f)) };

        private static List<RoadPolyline> RightAngleRoads() => new()
        {
            Road(0, new Vector2(50f, 0f), new Vector2(50f, 200f)),
            Road(1, new Vector2(-150f, 200f), new Vector2(250f, 200f))
        };

        private static TrafficLaneGraphSettings LaneSettings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true,
                BuildOppositeDirectionLanes = true
            };
        }

        private static TrafficSimulationSettings SimulationSettings(int maxCars = 2)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = maxCars,
                SpawnIntervalSeconds = 0.1f,
                SpawnRingInnerMeters = 10f,
                SpawnRingOuterMeters = 160f,
                DespawnSoftRadiusMeters = 400f,
                DespawnHardRadiusMeters = 800f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                MaxDirectedCars = 2,
                DirectedSpawnMinDistanceMeters = 10f,
                DirectedSpawnMaxDistanceMeters = 160f,
                DirectedCandidateCount = 12,
                Motion = new TrafficMotionSettings()
            };
        }

        private static void AssertTrailClear(TrafficCarKinematics kinematics, string place)
        {
            Assert.That(kinematics.PreviousLaneId, Is.EqualTo(-1), place + ": previous lane 1");
            Assert.That(kinematics.PreviousLaneId2, Is.EqualTo(-1), place + ": previous lane 2");
            Assert.That(kinematics.PreviousLaneId3, Is.EqualTo(-1), place + ": previous lane 3");
            Assert.That(kinematics.HasLastReportedTangent, Is.False, place + ": reported tangent");
        }

        [Test]
        public void AmbientSpawnAndAdoption_StartWithNoTrail()
        {
            var roads = StraightRoad();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var simulation = new TrafficSimulation(graph, roads, SimulationSettings(), 41);
            WaitForCars(simulation, 1);
            AssertTrailClear(simulation.Cars[0].Kinematics, "ambient spawn");

            var adopted = TrafficAdoption.CreateSimulation(
                new TrafficGraphBuildResult(graph, new TrafficSpawnIndex(graph)), roads, SimulationSettings(), 41);
            WaitForCars(adopted, 1);
            AssertTrailClear(adopted.Cars[0].Kinematics, "adopted simulation");
        }

        [Test]
        public void DirectedSpawnParkAndRelease_StartAndEndWithNoTrail()
        {
            var roads = RightAngleRoads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var goal = graph.Lanes[0];
            for (var i = 1; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.EndNodeId < 0 || lane.EndNodeId >= graph.NodeCount) continue;
                if (graph.Nodes[lane.EndNodeId].Degree < 3) continue;
                if (lane.Length > goal.Length) goal = lane;
            }

            var simulation = new TrafficSimulation(graph, roads, SimulationSettings(4), 91) { DesiredCount = 0 };
            var focus = goal.SamplePosition(0f);
            simulation.Step(Dt, focus, false, Vector3.zero, 0f);
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, goal.SamplePosition(goal.Length * 0.5f), 1f);
            Assert.That(carId, Is.GreaterThan(0));
            var car = FindCar(simulation, carId);
            Assert.That(car, Is.Not.Null);
            AssertTrailClear(car.Kinematics, "directed spawn");

            for (var tick = 0; tick < 8000 && !car.IsParked; tick++)
                simulation.Step(Dt, focus, false, Vector3.zero, 0f);
            Assert.That(car.IsParked, Is.True, "the directed car must park");
            AssertTrailClear(car.Kinematics, "directed park");

            Assert.That(simulation.ReleaseDirectedCar(carId), Is.True);
            AssertTrailClear(car.Kinematics, "directed release");
        }

        [Test]
        public void TimedUTurn_ClearsTheTrailAtStartAndFinish()
        {
            var roads = StraightRoad();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var simulation = new TrafficSimulation(graph, roads, SimulationSettings(1), 37);
            WaitForCars(simulation, 1);
            var car = simulation.Cars[0];
            var lane = graph.Lanes[0];
            car.Kinematics = TrafficCarKinematics.OnLane(0, 100f, 0f);
            car.Kinematics.PreviousLaneId = lane.TwinLaneId;
            car.Kinematics.PreviousLaneId2 = lane.TwinLaneId;
            car.Position = lane.SamplePosition(100f);
            car.Tangent = lane.SampleTangent(100f);
            var player = lane.SamplePosition(102f);

            for (var tick = 0; tick < 300 && !car.IsTurningAround; tick++)
                simulation.Step(Dt, player, true, player, 0f);

            Assert.That(car.IsTurningAround, Is.True, "8 s of player block must start the U-turn");
            AssertTrailClear(car.Kinematics, "U-turn start");

            for (var tick = 0; tick < 200 && car.IsTurningAround; tick++)
                simulation.Step(Dt, player, true, player, 0f);

            Assert.That(car.IsTurningAround, Is.False, "the timed U-turn must finish");
            Assert.That(car.Kinematics.LaneId, Is.EqualTo(graph.Lanes[0].TwinLaneId));
            Assert.That(car.Kinematics.PreviousLaneId, Is.EqualTo(-1),
                "the twin lane is not connected to the blocked lane by a graph join");
        }

        [Test]
        public void DeadEndRecycle_SpawnsAReplacementWithNoTrail()
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                Road(1, new Vector2(0f, 0f), new Vector2(10f, 2f)),
                Road(2, new Vector2(60f, 5f), new Vector2(0f, 0f))
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var strandedLaneId = -1;
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.Successors.Count != 0) continue;
                if (lane.EndNodeId < 0 || graph.Nodes[lane.EndNodeId].Degree < 3) continue;
                strandedLaneId = laneId;
                break;
            }

            Assert.That(strandedLaneId, Is.GreaterThanOrEqualTo(0), "fixture needs a stranded lane");
            var settings = SimulationSettings(1);
            settings.SpawnRingInnerMeters = 0f;
            settings.SpawnRingOuterMeters = 400f;
            var simulation = new TrafficSimulation(graph, roads, settings, 23);
            WaitForCars(simulation, 1);
            var car = simulation.Cars[0];
            var stranded = graph.Lanes[strandedLaneId];
            car.Kinematics = TrafficCarKinematics.OnLane(strandedLaneId,
                Mathf.Max(0f, stranded.Length - 0.05f), 3f);
            car.Kinematics.PreviousLaneId = 0;
            car.Position = stranded.SamplePosition(car.Kinematics.DistanceAlong);
            car.Tangent = stranded.SampleTangent(car.Kinematics.DistanceAlong);

            for (var tick = 0; tick < 10; tick++)
                simulation.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.DeadEndRecycles, Is.GreaterThan(0), "the stranded car must be recycled");
            for (var i = 0; i < simulation.Cars.Count; i++)
                AssertTrailClear(simulation.Cars[i].Kinematics, "car after dead-end recycle");
        }

        [Test]
        public void Detach_DoesNotCarryATrailIntoTheNextCar()
        {
            var roads = StraightRoad();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var simulation = new TrafficSimulation(graph, roads, SimulationSettings(1), 17);
            WaitForCars(simulation, 1);
            var firstId = simulation.Cars[0].Id;

            Assert.That(simulation.TryRemoveCar(firstId), Is.True);
            Assert.That(FindCar(simulation, firstId), Is.Null, "a detached car must leave the simulation");

            WaitForCars(simulation, 1);
            var next = simulation.Cars[0];
            Assert.That(next.Id, Is.Not.EqualTo(firstId), "the replacement must be a new car id");
            AssertTrailClear(next.Kinematics, "car after detach");
        }

        [Test]
        public void YawCeiling_ClampsOnlyTheReportedTangent()
        {
            var kinematics = TrafficCarKinematics.OnLane(0, 100f, 10f);
            var first = TrafficPoseYawLimit.Limit(ref kinematics, Vector3.forward, 90f, Dt);
            var second = TrafficPoseYawLimit.Limit(ref kinematics, Vector3.right, 90f, Dt);

            Assert.That(Vector3.Angle(first, second), Is.LessThanOrEqualTo(3.01f),
                "90 deg/s at 1/30 s is a 3 degree cap per reported step");
            Assert.That(Vector3.Angle(second, Vector3.right), Is.GreaterThan(80f),
                "a single step may only take a 3 degree bite out of the 90 degree turn");

            var free = TrafficCarKinematics.OnLane(0, 100f, 10f);
            var unlimited = TrafficPoseYawLimit.Limit(ref free, Vector3.right, 0f, Dt);
            Assert.That(unlimited, Is.EqualTo(Vector3.right), "rate 0 must pass the tangent through unchanged");
            free.ResetTrail();
            Assert.That(free.HasLastReportedTangent, Is.False, "a placement outside Advance must forget the cap");
        }

        [Test]
        public void SuccessorLookAhead_GrowsOnlyWhenTheTurnLimitIsOn()
        {
            var off = new TrafficMotionSettings
            {
                SuccessorLookAheadMeters = 10f,
                MaxHeadingRateDegreesPerSecond = 0f
            };
            var on = new TrafficMotionSettings
            {
                SuccessorLookAheadMeters = 10f,
                MaxHeadingRateDegreesPerSecond = 40f
            };

            Assert.That(TrafficCarMotion.ResolveSuccessorLookAhead(off), Is.EqualTo(10f));
            Assert.That(TrafficCarMotion.ResolveSuccessorLookAhead(on), Is.EqualTo(
                TrafficTurnAhead.ResolveScanDistance(on)));
            Assert.That(TrafficCarMotion.ResolveSuccessorLookAhead(on), Is.GreaterThan(20f),
                "a 13 m/s highway car needs about 14 m plus the window to brake");
        }

        [Test]
        public void Step_AtANinetyDegreeJoin_ReportsNoMoreThanThePoseCeiling()
        {
            var roads = RightAngleRoads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var nextLaneId = -1;
            TrafficLane lane = null;
            for (var laneId = 0; laneId < graph.LaneCount && lane == null; laneId++)
            {
                var candidate = graph.Lanes[laneId];
                if (candidate.Length < 30f) continue;
                var successors = graph.GetSuccessors(laneId);
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = graph.Lanes[successors[i].LaneId];
                    var angle = Vector3.Angle(candidate.SampleTangent(candidate.Length), next.SampleTangent(0f));
                    if (angle < 60f || angle > 120f || next.Length < 20f) continue;
                    lane = candidate;
                    nextLaneId = next.Id;
                    break;
                }
            }

            Assert.That(lane, Is.Not.Null, "fixture needs a 90 degree join");
            var settings = new TrafficMotionSettings { MaxPoseYawRateDegreesPerSecond = 90f };
            var kinematics = TrafficCarKinematics.OnLane(lane.Id, lane.Length - 15f, 8f);
            kinematics.NextLaneId = nextLaneId;
            var previous = lane.SampleTangent(kinematics.DistanceAlong);
            var maxRate = 0f;
            for (var tick = 0; tick < 180; tick++)
            {
                var result = TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, settings,
                    TrafficMotionObstacles.Clear, tick);
                maxRate = Mathf.Max(maxRate, Vector3.Angle(previous, result.Tangent) / Dt);
                previous = result.Tangent;
            }

            Assert.That(kinematics.LaneId, Is.EqualTo(nextLaneId), "the car must still complete the join");
            Assert.That(maxRate, Is.LessThanOrEqualTo(90.5f),
                $"the reported tangent exceeded the 90 deg/s ceiling at {maxRate:F1} deg/s");
        }

        private static void WaitForCars(TrafficSimulation simulation, int count)
        {
            for (var tick = 0; tick < 600 && simulation.ActiveCount < count; tick++)
                simulation.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.ActiveCount, Is.GreaterThanOrEqualTo(count), "fixture must spawn a car");
        }

        private static TrafficSimCar FindCar(TrafficSimulation simulation, int carId)
        {
            for (var i = 0; i < simulation.Cars.Count; i++)
                if (simulation.Cars[i].Id == carId) return simulation.Cars[i];
            return null;
        }
    }
}
