using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The pure traffic simulation and its exact spawn search, exercised without a scene. These are the
    ///     same types the runtime <c>TrafficSystem</c> binding and the offline 2D simulator drive.
    /// </summary>
    [TestFixture]
    public sealed class TrafficSimulationTests
    {
        private static RoadPolyline StraightRoad()
        {
            return new RoadPolyline
            {
                id = 1,
                roadClass = RoadClass.Local,
                widthMeters = 10f,
                pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
            };
        }

        private static List<RoadPolyline> Roads() => new() { StraightRoad() };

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

        private static TrafficLaneGraph BuildStraightGraph() => TrafficLaneGraphBuilder.Build(Roads(), LaneSettings());

        private static TrafficSimulationSettings Settings(int maxCars = 2)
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

        [Test]
        public void SpawnIndexFindsPointInsideRingOnASparseLane()
        {
            var graph = BuildStraightGraph();
            Assert.That(graph.LaneCount, Is.GreaterThan(0));

            var index = new TrafficSpawnIndex(graph);
            var found = index.TryFindCandidate(Vector2.zero, 20f, 60f, new System.Random(7),
                out var laneId, out var distanceAlong, out var position, out _);

            Assert.That(found, Is.True, "the lane segment crosses the ring even though its vertices are far away");
            Assert.That(laneId, Is.GreaterThanOrEqualTo(0));
            var radius = TrafficSpawnPolicy.HorizontalDistance(position, Vector3.zero);
            Assert.That(radius, Is.InRange(20f, 60f));
            Assert.That(distanceAlong, Is.GreaterThanOrEqualTo(0f));
        }

        [Test]
        public void SpawnIndexReturnsFalseWhenTheRingContainsNoLane()
        {
            var graph = BuildStraightGraph();
            var index = new TrafficSpawnIndex(graph);

            var found = index.TryFindCandidate(new Vector2(0f, 500f), 20f, 60f, new System.Random(7),
                out _, out _, out _, out _);

            Assert.That(found, Is.False);
        }

        [Test]
        public void SimulationReachesItsBudgetAndKeepsCarsOnTheLane()
        {
            var graph = BuildStraightGraph();
            var simulation = new TrafficSimulation(graph, Roads(), Settings(2), 11);

            for (var tick = 0; tick < 15; tick++)
                simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.ActiveCount, Is.EqualTo(2));
            Assert.That(simulation.SpawnedTotal, Is.EqualTo(2));
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                var car = simulation.Cars[i];
                Assert.That(simulation.Graph.IsValidLane(car.Kinematics.LaneId), Is.True);
                Assert.That(DistanceToLane(graph, car), Is.LessThan(0.01f));
            }
        }

        [Test]
        public void PlayerInTheLaneCorridorStopsTheCar()
        {
            var graph = BuildStraightGraph();
            var simulation = new TrafficSimulation(graph, Roads(), Settings(1), 3);

            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.Cars.Count, Is.EqualTo(1));

            var car = simulation.Cars[0];
            var lane = graph.Lanes[car.Kinematics.LaneId];
            car.Kinematics = TrafficCarKinematics.OnLane(car.Kinematics.LaneId, 30f, 5f);
            car.Position = lane.SamplePosition(30f);
            car.Tangent = lane.SampleTangent(30f);
            var player = lane.SamplePosition(36f);

            simulation.Step(1f / 30f, Vector3.zero, true, player, 0f);
            for (var tick = 0; tick < 30; tick++)
                simulation.Step(1f / 30f, Vector3.zero, true, player, 0f);

            Assert.That(car.State, Is.EqualTo(TrafficMotionState.StoppedForPlayer));
            Assert.That(car.Kinematics.Speed, Is.LessThan(0.01f));
            Assert.That(TrafficSpawnPolicy.HorizontalDistance(car.Position, player), Is.GreaterThan(1.9f));
        }

        [Test]
        public void DeadEndWithoutAnyContinuationIsRecycledInsteadOfStalling()
        {
            // A true cul-de-sac now has a zero-gap U-turn, so the safety net needs a genuine graph defect:
            // three arms whose only candidates at the degree-3 node are forbidden near-reversals.
            var strandedRoads = new List<RoadPolyline>
            {
                StraightRoadAt(0, new Vector2(0f, 0f), new Vector2(10f, 0f)),
                StraightRoadAt(1, new Vector2(0f, 0f), new Vector2(10f, 2f)),
                StraightRoadAt(2, new Vector2(60f, 5f), new Vector2(0f, 0f))
            };
            var graph = TrafficLaneGraphBuilder.Build(strandedRoads, LaneSettings());
            var strandedLaneId = -1;
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.Successors.Count != 0) continue;
                if (lane.EndNodeId < 0 || graph.Nodes[lane.EndNodeId].Degree < 3) continue;
                strandedLaneId = laneId;
                break;
            }

            Assert.That(strandedLaneId, Is.GreaterThanOrEqualTo(0), "fixture must contain a stranded lane");
            var settings = Settings(1);
            settings.SpawnRingInnerMeters = 0f;
            settings.SpawnRingOuterMeters = 400f;
            settings.DespawnHardRadiusMeters = 5000f;
            var simulation = new TrafficSimulation(graph, strandedRoads, settings, 23);

            for (var tick = 0; tick < 300 && simulation.ActiveCount == 0; tick++)
                simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.ActiveCount, Is.GreaterThan(0), "no car spawned");

            var car = simulation.Cars[0];
            var stranded = graph.Lanes[strandedLaneId];
            car.Kinematics = TrafficCarKinematics.OnLane(strandedLaneId, Mathf.Max(0f, stranded.Length - 0.05f), 3f);
            car.Position = stranded.SamplePosition(car.Kinematics.DistanceAlong);
            car.Tangent = stranded.SampleTangent(car.Kinematics.DistanceAlong);
            car.State = TrafficMotionState.Running;

            for (var tick = 0; tick < 10; tick++)
                simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.DeadEndRecycles, Is.GreaterThan(0),
                $"spawns={simulation.SpawnedTotal} active={simulation.ActiveCount} " +
                $"lanes={simulation.Graph.LaneCount} car0={Describe(simulation, 0)}");
            for (var i = 0; i < simulation.Cars.Count; i++)
                Assert.That(simulation.Cars[i].State, Is.Not.EqualTo(TrafficMotionState.LaneEnd),
                    "a LaneEnd car is recycled in the same step it is detected");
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

        [Test]
        public void FullOutbreakBudgetIsZero()
        {
            var graph = BuildStraightGraph();
            var simulation = new TrafficSimulation(graph, Roads(), Settings(2), 5);

            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 1f);

            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(simulation.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void ZeroBudgetCountsNoTargetAtMostOncePerRecheck()
        {
            var graph = BuildStraightGraph();
            var simulation = new TrafficSimulation(graph, Roads(), Settings(2), 5);

            for (var tick = 0; tick < 5 * 30; tick++)
                simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 1f);

            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(simulation.ActiveCount, Is.EqualTo(0));
            Assert.That(simulation.Rejections.NoTarget, Is.GreaterThan(0));
            Assert.That(simulation.Rejections.NoTarget, Is.LessThanOrEqualTo(6),
                "5 s at target 0 must re-check about once a second, not once a tick");
        }

        private static string Describe(TrafficSimulation simulation, int index)
        {
            if (index >= simulation.Cars.Count) return "none";
            var car = simulation.Cars[index];
            var lane = simulation.Graph.Lanes[car.Kinematics.LaneId];
            return $"lane={car.Kinematics.LaneId} along={car.Kinematics.DistanceAlong:0.0}/{lane.Length:0.0} " +
                   $"speed={car.Kinematics.Speed:0.00} state={car.State} next={car.Kinematics.NextLaneId} " +
                   $"join={car.Kinematics.NextJoinRadiusMeters}";
        }

        private static float DistanceToLane(TrafficLaneGraph graph, TrafficSimCar car)
        {
            var points = graph.Lanes[car.Kinematics.LaneId].Points;
            var p = new Vector2(car.Position.x, car.Position.z);
            var nearest = float.MaxValue;
            for (var i = 0; i + 1 < points.Length; i++)
            {
                var a = new Vector2(points[i].x, points[i].z);
                var b = new Vector2(points[i + 1].x, points[i + 1].z);
                var ab = b - a;
                var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 0.000001f));
                var distance = Vector2.Distance(p, a + ab * t);
                if (distance < nearest) nearest = distance;
            }

            return nearest;
        }
    }
}
