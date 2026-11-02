using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The player on the people route: the state stays StoppedForPlayer, the scan distance covers the
    ///     stop offset, and a stopped car reports zero even when the gap flickers by a millimetre.
    /// </summary>
    [TestFixture]
    public sealed class TrafficPlayerRouteTests
    {
        private const float TickSeconds = 1f / 30f;

        private static RoadPolyline Road()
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
            return new List<RoadPolyline> { Road() };
        }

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

        private static TrafficMotionSettings Motion(float halfWidth, float speed)
        {
            return new TrafficMotionSettings
            {
                LocalSpeedMetersPerSecond = speed,
                PeopleCorridorHalfWidthMeters = halfWidth,
                PeopleAheadMarginMeters = 4f,
                PeopleStopMarginMeters = 2.5f
            };
        }

        private static TrafficSimulationSettings Settings(float halfWidth, float speed)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = 1,
                SpawnIntervalSeconds = 0.1f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 60f,
                DespawnSoftRadiusMeters = 100000f,
                DespawnHardRadiusMeters = 100000f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                Motion = Motion(halfWidth, speed)
            };
        }

        private static TrafficSimulation BuildAndPlace(float speed, out TrafficLaneGraph graph,
            out Vector3 player)
        {
            graph = TrafficLaneGraphBuilder.Build(Roads(), LaneSettings());
            var simulation = new TrafficSimulation(graph, Roads(), Settings(1.5f, speed), 37);
            for (var tick = 0; tick < 400 && simulation.ActiveCount == 0; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.ActiveCount, Is.EqualTo(1), "fixture must spawn the car");

            var lane = graph.Lanes[0];
            var car = simulation.Cars[0];
            car.Kinematics = TrafficCarKinematics.OnLane(0, 30f, speed);
            car.Kinematics.NextLaneId = -1;
            car.Position = lane.SamplePosition(30f);
            car.Tangent = lane.SampleTangent(30f);
            car.State = TrafficMotionState.Running;
            player = lane.SamplePosition(60f);
            return simulation;
        }

        private static float Gap(TrafficLaneGraph graph, TrafficSimCar car, Vector3 player)
        {
            return TrafficPeopleAhead.TryFindNearest(graph, car.Kinematics, player, 500f, 1.5f,
                out var gap) ? gap : float.PositiveInfinity;
        }

        private static float FirstBlockGap(float speed)
        {
            var simulation = BuildAndPlace(speed, out var graph, out var player);
            var previous = float.PositiveInfinity;
            for (var tick = 0; tick < 900; tick++)
            {
                var car = simulation.Cars[0];
                if (car.DirectlyPlayerBlocked) return previous;
                previous = Gap(graph, car, player);
                simulation.Step(TickSeconds, Vector3.zero, true, player, 0f);
            }

            Assert.Fail("the player was never seen from lane 0");
            return float.NaN;
        }

        [TestCase(8f, 10.33f)]
        [TestCase(11f, 15.08f)]
        [TestCase(13f, 19.08f)]
        public void FirstBlock_HappensAtBrakingDistancePlusStopOffset(float speed, float expected)
        {
            var gap = FirstBlockGap(speed);
            Assert.That(gap, Is.EqualTo(expected).Within(0.4f),
                $"{speed} m/s first block must be braking distance + 4.75 m stop offset + allowance");
        }

        [Test]
        public void PlayerBlock_ReportsStoppedForPlayerAndHoldsZero()
        {
            var simulation = BuildAndPlace(8f, out var graph, out var player);
            var car = simulation.Cars[0];
            var lane = graph.Lanes[0];
            var stopped = false;
            for (var tick = 0; tick < 300 && !stopped; tick++)
            {
                simulation.Step(TickSeconds, Vector3.zero, true, player, 0f);
                if (!stopped && car.Kinematics.Speed <= 0.05f)
                {
                    stopped = true;
                    Assert.That(car.State, Is.EqualTo(TrafficMotionState.StoppedForPlayer),
                        "the player gap must not report StoppedForPerson");
                }
            }

            Assert.That(stopped, Is.True, "the car must reach a stop");
            Assert.That(car.IsTurningAround, Is.False, "5 s is short of the 8 s give-up");

            // Two seconds of a static player, then two with a 1 mm along-lane flicker.
            for (var tick = 0; tick < 120; tick++)
            {
                if (tick >= 60 && tick % 3 == 0)
                {
                    var along = lane.SampleTangent(car.Kinematics.DistanceAlong) * 0.001f;
                    player = lane.SamplePosition(60f) + along * Mathf.Sin(tick * 0.7f);
                }

                simulation.Step(TickSeconds, Vector3.zero, true, player, 0f);
                Assert.That(car.Kinematics.Speed, Is.LessThanOrEqualTo(0.05f),
                    $"speed {car.Kinematics.Speed:F3} at tick {tick} after the stop");
            }
        }

        [Test]
        public void PlayerBlock_VariableDeltaTimeStillStopsAndHolds()
        {
            var simulation = BuildAndPlace(8f, out var graph, out var player);
            var car = simulation.Cars[0];
            var rng = new System.Random(7);
            var stoppedAt = -1f;
            var time = 0f;
            for (var tick = 0; tick < 900; tick++)
            {
                var dt = 0.01f + (float)rng.NextDouble() * 0.09f;
                simulation.Step(dt, Vector3.zero, true, player, 0f);
                time += dt;
                if (car.Kinematics.Speed <= 0.05f)
                {
                    stoppedAt = time;
                    break;
                }
            }

            Assert.That(stoppedAt, Is.GreaterThan(0f), "a jittered dt must still stop the car");
            for (var tick = 0; tick < 60; tick++)
            {
                var dt = 0.01f + (float)rng.NextDouble() * 0.09f;
                simulation.Step(dt, Vector3.zero, true, player, 0f);
                Assert.That(car.Kinematics.Speed, Is.LessThanOrEqualTo(0.05f),
                    "speed must stay at zero with a variable dt");
            }
        }

        [Test]
        public void PeopleStop_PlayerGapSetsStoppedForPlayer()
        {
            var roads = Roads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var settings = Motion(1.5f, 8f);
            var kinematics = TrafficCarKinematics.OnLane(0, 20f, 8f);
            var result = TrafficCarMotion.Step(graph, roads, ref kinematics, TickSeconds, settings,
                new TrafficMotionObstacles(float.PositiveInfinity, 12f, false), 0);
            Assert.That(result.State, Is.EqualTo(TrafficMotionState.StoppedForPlayer));
        }

        [Test]
        public void PeopleStop_DeadZoneReportsZeroWhileNotMoving()
        {
            var roads = Roads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var settings = Motion(1.5f, 8f);
            // Stop point 0.01 m: the braking curve would report about 0.35 m/s for it.
            var gap = 2.5f + 2.25f + 0.01f;
            var kinematics = TrafficCarKinematics.OnLane(0, 20f, 0.1f);
            var position = graph.Lanes[0].SamplePosition(20f);
            for (var tick = 0; tick < 10; tick++)
            {
                TrafficCarMotion.Step(graph, roads, ref kinematics, TickSeconds, settings,
                    new TrafficMotionObstacles(float.PositiveInfinity, gap, false), tick);
            }

            Assert.That(kinematics.Speed, Is.EqualTo(0f).Within(0.0001f));
            var after = graph.Lanes[0].SamplePosition(kinematics.DistanceAlong);
            Assert.That(Vector3.Distance(after, position), Is.LessThan(0.001f),
                "the car must not move at the stop point");
        }
    }
}
