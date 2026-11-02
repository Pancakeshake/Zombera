using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Corner-rounding pose and turn braking: off is the old raw sample, a 90 degree join is slowed and
    ///     rate-bounded, a straight lane is unchanged at any window, and held/spawn/join states do not pop.
    /// </summary>
    [TestFixture]
    public sealed class TrafficTurnSmoothingTests
    {
        private const float Dt = 1f / 30f;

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

        private static TrafficMotionSettings MotionSettings(float window = 0f, float rate = 0f)
        {
            return new TrafficMotionSettings
            {
                CornerRoundingHalfWindowMeters = window,
                MaxHeadingRateDegreesPerSecond = rate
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

        private static List<RoadPolyline> StraightRoad(float length = 300f)
        {
            return new List<RoadPolyline> { Road(0, new Vector2(0f, 0f), new Vector2(0f, length)) };
        }

        /// <summary>Two 90 degree turns: a north road ending on an east-west through road.</summary>
        private static List<RoadPolyline> RightAngleRoads()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(50f, 0f), new Vector2(50f, 200f)),
                Road(1, new Vector2(-150f, 200f), new Vector2(250f, 200f))
            };
        }

        private static TrafficLaneGraph Build(List<RoadPolyline> roads) =>
            TrafficLaneGraphBuilder.Build(roads, LaneSettings());

        private static TrafficLane FindNinetyDegreePair(TrafficLaneGraph graph, out int nextLaneId)
        {
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.Length < 30f) continue;
                var successors = graph.GetSuccessors(laneId);
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = graph.Lanes[successors[i].LaneId];
                    var angle = Vector3.Angle(lane.SampleTangent(lane.Length), next.SampleTangent(0f));
                    if (angle < 60f || angle > 120f) continue;
                    if (next.Length < 20f) continue;
                    nextLaneId = next.Id;
                    return lane;
                }
            }

            Assert.Fail("fixture has no usable 90 degree lane join");
            nextLaneId = -1;
            return null;
        }

        private static void Step(TrafficLaneGraph graph, List<RoadPolyline> roads,
            ref TrafficCarKinematics kinematics, TrafficMotionSettings settings, int ticks)
        {
            for (var tick = 0; tick < ticks; tick++)
                TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, settings,
                    TrafficMotionObstacles.Clear, tick);
        }

        [Test]
        public void RoundingOff_ReportsTheRawLaneSampleExactly()
        {
            var roads = StraightRoad();
            var graph = Build(roads);
            var lane = graph.Lanes[0];
            var kinematics = TrafficCarKinematics.OnLane(lane.Id, 40f, 0f);

            Assert.That(TrafficArcLength.TrySample(graph, kinematics, out var rawPosition, out var rawTangent),
                Is.True);
            Assert.That(TrafficRoundedPose.TrySample(graph, kinematics, 0f, out var position, out var tangent),
                Is.True);

            Assert.That(position, Is.EqualTo(rawPosition));
            Assert.That(tangent, Is.EqualTo(rawTangent));
        }

        [Test]
        public void SameSeed_WithRoundingOff_IsBitIdentical()
        {
            var roads = StraightRoad();
            var graph = Build(roads);
            var left = new TrafficSimulation(graph, roads, SimulationSettings(MotionSettings()), 77);
            var right = new TrafficSimulation(graph, roads, SimulationSettings(MotionSettings(0f, 0f)), 77);

            for (var tick = 0; tick < 120; tick++)
            {
                left.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);
                right.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);
            }

            Assert.That(left.Cars.Count, Is.EqualTo(right.Cars.Count));
            Assert.That(left.Cars.Count, Is.GreaterThan(0));
            for (var i = 0; i < left.Cars.Count; i++)
            {
                Assert.That(left.Cars[i].Position, Is.EqualTo(right.Cars[i].Position));
                Assert.That(left.Cars[i].Tangent, Is.EqualTo(right.Cars[i].Tangent));
                Assert.That(left.Cars[i].Kinematics.DistanceAlong,
                    Is.EqualTo(right.Cars[i].Kinematics.DistanceAlong));
            }
        }

        [Test]
        public void StraightRoad_IsUnchangedAtEveryWindow()
        {
            var roads = StraightRoad();
            var graph = Build(roads);
            var lane = graph.Lanes[0];
            var kinematics = TrafficCarKinematics.OnLane(lane.Id, 40f, 0f);
            Assert.That(TrafficArcLength.TrySample(graph, kinematics, out var rawPosition, out var rawTangent));

            float[] windows = { 0f, 2.5f, 3.5f, 5f, 8f };
            for (var i = 0; i < windows.Length; i++)
            {
                Assert.That(TrafficRoundedPose.TrySample(graph, kinematics, windows[i],
                    out var position, out var tangent), Is.True);
                Assert.That(Vector3.Distance(position, rawPosition), Is.LessThan(0.001f),
                    $"window {windows[i]} moved the position on a straight lane");
                Assert.That(Vector3.Angle(tangent, rawTangent), Is.LessThan(0.01f),
                    $"window {windows[i]} changed the tangent on a straight lane");
            }
        }

        [Test]
        public void NinetyDegreeJoin_ArrivesSlowedAndInsideTheRateBound()
        {
            var roads = RightAngleRoads();
            var graph = Build(roads);
            var lane = FindNinetyDegreePair(graph, out var nextLaneId);
            var settings = MotionSettings(5f, 40f);
            var run = RunJoin(graph, roads, lane, nextLaneId, settings);

            Assert.That(run.Joined, Is.True, "the car must complete the 90 degree join");
            Assert.That(run.MinSpeed, Is.LessThan(7f), "the car must arrive slowed for the turn");
            Assert.That(run.MaxWindowRate, Is.LessThanOrEqualTo(150f),
                $"0.25 s heading rate {run.MaxWindowRate:F1} deg/s is far above the 60 deg/s target");
            Assert.That(run.MaxStepRate, Is.LessThan(250f),
                $"single-step heading rate {run.MaxStepRate:F1} deg/s is a visible snap");
        }

        private static JoinRun RunJoin(TrafficLaneGraph graph, List<RoadPolyline> roads, TrafficLane lane,
            int nextLaneId, TrafficMotionSettings settings)
        {
            var kinematics = TrafficCarKinematics.OnLane(lane.Id, lane.Length - 25f,
                settings.LocalSpeedMetersPerSecond);
            kinematics.NextLaneId = nextLaneId;
            var run = new JoinRun { MinSpeed = float.MaxValue };
            var previous = lane.SampleTangent(kinematics.DistanceAlong);
            var window = new List<float>(10);

            for (var tick = 0; tick < 180; tick++)
            {
                var beforeSpeed = kinematics.Speed;
                var result = TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, settings,
                    TrafficMotionObstacles.Clear, tick);
                run.Joined |= kinematics.LaneId != lane.Id;
                if (run.Joined) run.MinSpeed = Mathf.Min(run.MinSpeed, result.Speed);

                var angle = Vector3.Angle(previous, result.Tangent);
                previous = result.Tangent;
                run.MaxStepRate = Mathf.Max(run.MaxStepRate, angle / Dt);
                run.MaxWindowRate = Mathf.Max(run.MaxWindowRate, WindowRate(window, angle));
                if (run.Joined && beforeSpeed < 0.01f) break;
            }

            return run;
        }

        private static float WindowRate(List<float> window, float angle)
        {
            window.Add(angle);
            if (window.Count > 8) window.RemoveAt(0);
            var sum = 0f;
            for (var i = 0; i < window.Count; i++) sum += window[i];
            return sum / (window.Count * Dt);
        }

        private struct JoinRun
        {
            public bool Joined;
            public float MinSpeed;
            public float MaxWindowRate;
            public float MaxStepRate;
        }

        [Test]
        public void WaitingAtStopLine_RoundingDoesNotMoveTheCar()
        {
            var roads = RightAngleRoads();
            var graph = Build(roads);
            var lane = FindNinetyDegreePair(graph, out var nextLaneId);
            var settings = MotionSettings(5f, 40f);
            var kinematics = TrafficCarKinematics.OnLane(lane.Id, lane.Length - 0.1f, 0f);
            kinematics.NextLaneId = nextLaneId;

            var blocked = new TrafficMotionObstacles(float.PositiveInfinity, float.PositiveInfinity, true);
            var first = TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, settings, blocked, 0);
            var previousPosition = first.Position;
            var previousTangent = first.Tangent;
            var maxJump = 0f;
            var maxTangentJump = 0f;

            for (var tick = 0; tick < 120; tick++)
            {
                var result = TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, settings, blocked, tick);
                maxJump = Mathf.Max(maxJump, Vector3.Distance(previousPosition, result.Position));
                maxTangentJump = Mathf.Max(maxTangentJump, Vector3.Angle(previousTangent, result.Tangent));
                previousPosition = result.Position;
                previousTangent = result.Tangent;
            }

            Assert.That(kinematics.Speed, Is.LessThan(0.01f));
            Assert.That(maxJump, Is.LessThan(0.01f), "a car held at the stop line must not move");
            Assert.That(maxTangentJump, Is.LessThan(0.5f), "a held car must not rotate");
        }

        [Test]
        public void SpawnWithoutAPreviousLane_ClampsInsteadOfReturningNaN()
        {
            var roads = StraightRoad();
            var graph = Build(roads);
            var lane = graph.Lanes[0];
            var settings = MotionSettings(5f, 40f);
            var kinematics = TrafficCarKinematics.OnLane(lane.Id, 0.5f, 0f);

            var result = TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, settings,
                TrafficMotionObstacles.Clear, 0);

            Assert.That(float.IsNaN(result.Position.x), Is.False);
            Assert.That(float.IsNaN(result.Tangent.x), Is.False);
            Assert.That(TrafficSpawnPolicy.HorizontalDistance(result.Position, lane.SamplePosition(0.5f)),
                Is.LessThan(1.5f), "the spawn pose must stay at the spawn point, not jump ahead");
        }

        [Test]
        public void DeadEndUTurn_IsSlowedByTheTurnSetting()
        {
            var roads = StraightRoad(120f);
            var graph = Build(roads);
            var settings = MotionSettings(5f, 40f);
            var kinematics = TrafficCarKinematics.OnLane(0, graph.Lanes[0].Length - 12f,
                settings.LocalSpeedMetersPerSecond);
            var previous = graph.Lanes[0].SampleTangent(kinematics.DistanceAlong);
            var maxWindowRate = 0f;
            var window = new List<float>(10);

            for (var tick = 0; tick < 240; tick++)
            {
                var result = TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, settings,
                    TrafficMotionObstacles.Clear, tick);
                var angle = Vector3.Angle(previous, result.Tangent);
                previous = result.Tangent;
                window.Add(angle);
                if (window.Count > 8) window.RemoveAt(0);
                var sum = 0f;
                for (var i = 0; i < window.Count; i++) sum += window[i];
                maxWindowRate = Mathf.Max(maxWindowRate, sum / (window.Count * Dt));
            }

            Assert.That(kinematics.LaneId, Is.Not.EqualTo(0), "the car must complete the graph U-turn");
            Assert.That(maxWindowRate, Is.LessThan(200f), "the U-turn must not be an instant 180 snap");
        }

        [Test]
        public void DirectedCar_WithRoundingOn_StillArrivesAndParks()
        {
            var roads = RightAngleRoads();
            var graph = Build(roads);
            var goal = graph.Lanes[0];
            for (var i = 1; i < graph.LaneCount; i++)
            {
                var candidate = graph.Lanes[i];
                if (candidate.EndNodeId < 0 || candidate.EndNodeId >= graph.NodeCount) continue;
                if (graph.Nodes[candidate.EndNodeId].Degree < 3) continue;
                if (candidate.Length <= goal.Length) continue;
                goal = candidate;
            }

            var settings = new TrafficSimulationSettings
            {
                MaxActiveCars = 4,
                SpawnIntervalSeconds = 0.2f,
                SpawnRingInnerMeters = 10f,
                SpawnRingOuterMeters = 120f,
                DespawnSoftRadiusMeters = 400f,
                DespawnHardRadiusMeters = 800f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                MaxDirectedCars = 2,
                DirectedSpawnMinDistanceMeters = 10f,
                DirectedSpawnMaxDistanceMeters = 160f,
                DirectedCandidateCount = 12,
                Motion = MotionSettings(5f, 40f)
            };
            var simulation = new TrafficSimulation(graph, roads, settings, 91) { DesiredCount = 0 };
            var destination = goal.SamplePosition(goal.Length * 0.5f);
            var focus = goal.SamplePosition(0f);
            simulation.Step(Dt, focus, false, Vector3.zero, 0f);
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, destination, 1f);

            Assert.That(carId, Is.GreaterThan(0));
            var arrived = false;
            for (var tick = 0; tick < 6000 && !arrived; tick++)
            {
                simulation.Step(Dt, focus, false, Vector3.zero, 0f);
                arrived = simulation.ArrivedThisStep.Count > 0;
            }

            Assert.That(arrived, Is.True, "the directed car must still arrive with rounding on");
            TrafficSimCar car = null;
            for (var i = 0; i < simulation.Cars.Count; i++)
                if (simulation.Cars[i].Id == carId) car = simulation.Cars[i];

            Assert.That(car, Is.Not.Null);
            Assert.That(car.IsParked, Is.True);
            Assert.That(car.Kinematics.LaneId, Is.EqualTo(goal.Id));
            Assert.That(car.Kinematics.DistanceAlong, Is.EqualTo(goal.Length * 0.5f).Within(3f));
        }

        private static TrafficSimulationSettings SimulationSettings(TrafficMotionSettings motion)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = 2,
                SpawnIntervalSeconds = 0.1f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 60f,
                DespawnSoftRadiusMeters = 120f,
                DespawnHardRadiusMeters = 200f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                Motion = motion
            };
        }
    }
}
