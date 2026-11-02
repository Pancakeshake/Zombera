using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The "cars stop for people" rules without a scene: the route search around a join, prediction,
    ///     excluded people, smooth braking, the resume delay and the give-up U-turn's clearance. The new
    ///     search is off by default, so the off path must stay bit-identical to the old player box.
    /// </summary>
    [TestFixture]
    public sealed class TrafficPeopleAheadTests
    {
        private const float TickSeconds = 1f / 30f;

        private static List<RoadPolyline> StraightRoads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 1,
                    roadClass = RoadClass.Highway,
                    widthMeters = 6f,
                    pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
                }
            };
        }

        private static TrafficLaneGraph BuildStraight()
        {
            return TrafficLaneGraphBuilder.Build(StraightRoads(), LaneSettings());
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

        private static TrafficSimulationSettings Settings(int maxCars, bool peopleOn)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = maxCars,
                SpawnIntervalSeconds = 0.1f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 60f,
                DespawnSoftRadiusMeters = 100000f,
                DespawnHardRadiusMeters = 100000f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                Motion = new TrafficMotionSettings
                {
                    PeopleCorridorHalfWidthMeters = peopleOn ? 1.5f : 0f
                }
            };
        }

        private static TrafficSimulation SpawnCars(TrafficLaneGraph graph, int count, bool peopleOn)
        {
            var simulation = new TrafficSimulation(graph, StraightRoads(), Settings(count, peopleOn), 37);
            for (var tick = 0; tick < 600 && simulation.ActiveCount < count; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.ActiveCount, Is.EqualTo(count), "fixture must spawn the requested cars");
            return simulation;
        }

        private static void PlaceCar(TrafficSimulation simulation, TrafficLaneGraph graph, int index,
            int laneId, float distance, float speed)
        {
            var car = simulation.Cars[index];
            var lane = graph.Lanes[laneId];
            car.Kinematics = TrafficCarKinematics.OnLane(laneId, distance, speed);
            car.Position = lane.SamplePosition(distance);
            car.Tangent = lane.SampleTangent(distance);
            car.State = TrafficMotionState.Running;
        }

        private static int ForwardLane(TrafficLaneGraph graph)
        {
            for (var i = 0; i < graph.LaneCount; i++)
                if (graph.Lanes[i].Direction == TrafficLane.ForwardDirection
                    && graph.Lanes[i].Length > 100f) return i;
            Assert.Fail("fixture needs a long forward lane");
            return -1;
        }

        [Test]
        public void OffByDefault_PeopleListIsIgnoredAndResultsAreIdentical()
        {
            var graph = BuildStraight();
            var laneId = ForwardLane(graph);
            var lane = graph.Lanes[laneId];
            var withPeople = SpawnCars(graph, 2, peopleOn: false);
            var withoutPeople = SpawnCars(graph, 2, peopleOn: false);
            PlaceCar(withPeople, graph, 0, laneId, 100f, 8f);
            PlaceCar(withPeople, graph, 1, laneId, 92f, 8f);
            PlaceCar(withoutPeople, graph, 0, laneId, 100f, 8f);
            PlaceCar(withoutPeople, graph, 1, laneId, 92f, 8f);

            withPeople.SetPeople(new List<TrafficPerson>
            {
                new(lane.SamplePosition(104f), Vector3.zero)
            });
            var player = lane.SamplePosition(104f);

            for (var tick = 0; tick < 90; tick++)
            {
                withPeople.Step(TickSeconds, player, true, player, 0f);
                withoutPeople.Step(TickSeconds, player, true, player, 0f);
            }

            for (var i = 0; i < withPeople.Cars.Count; i++)
            {
                Assert.That(Vector3.Distance(withPeople.Cars[i].Position, withoutPeople.Cars[i].Position),
                    Is.LessThan(0.000001f), $"car {i} diverged although the people search is off");
                Assert.That(withPeople.Cars[i].Kinematics.Speed,
                    Is.EqualTo(withoutPeople.Cars[i].Kinematics.Speed).Within(0.000001f));
                Assert.That(withPeople.Cars[i].State, Is.Not.EqualTo(TrafficMotionState.StoppedForPerson));
            }
        }

        [Test]
        public void EnabledWithAnEmptyList_DoesNotStopAnybody()
        {
            var graph = BuildStraight();
            var laneId = ForwardLane(graph);
            var simulation = SpawnCars(graph, 1, peopleOn: true);
            PlaceCar(simulation, graph, 0, laneId, 100f, 8f);
            simulation.SetPeople(new List<TrafficPerson>());

            for (var tick = 0; tick < 30; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.Cars[0].State, Is.Not.EqualTo(TrafficMotionState.StoppedForPerson));
            Assert.That(simulation.Cars[0].Kinematics.Speed, Is.GreaterThan(7f));
        }

        [Test]
        public void RouteSearch_CountsAPersonAroundTheJoin()
        {
            var roads = new List<RoadPolyline>
            {
                new()
                {
                    id = 1, roadClass = RoadClass.Local, widthMeters = 6f,
                    pointsXZ = new List<Vector2> { new(0f, 0f), new(50f, 0f) }
                },
                new()
                {
                    id = 2, roadClass = RoadClass.Local, widthMeters = 6f,
                    pointsXZ = new List<Vector2> { new(50f, 0f), new(50f, 50f) }
                }
            };
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            Assert.That(TryFindCornerPair(graph, out var fromLaneId, out var toLaneId),
                Is.True, "fixture needs a lane with a joinable successor");

            var from = graph.Lanes[fromLaneId];
            var to = graph.Lanes[toLaneId];
            var car = TrafficCarKinematics.OnLane(fromLaneId, from.Length - 2f, 5f);
            car.NextLaneId = toLaneId;
            var carPosition = from.SamplePosition(car.DistanceAlong);
            var personPosition = to.SamplePosition(6f);
            var people = new List<TrafficPerson> { new(personPosition, Vector3.zero) };

            Assert.That(TrafficCarMotion.TryGetPlayerAhead(carPosition, from.SampleTangent(car.DistanceAlong),
                personPosition, 30f, 1.5f, out _), Is.False,
                "the old straight box must miss a person around a 90 degree corner");

            Assert.That(TrafficPeopleAhead.TryFindNearest(graph, car, people, 30f, 1.5f, 0f,
                out var gap, out _), Is.True);
            Assert.That(gap, Is.GreaterThanOrEqualTo(2f).And.LessThan(12f));
        }

        [Test]
        public void Prediction_CountsSomeoneAboutToStepIntoTheLane()
        {
            var graph = BuildStraight();
            var laneId = ForwardLane(graph);
            var lane = graph.Lanes[laneId];
            var car = TrafficCarKinematics.OnLane(laneId, 100f, 8f);
            var position = lane.SamplePosition(100f);
            var tangent = lane.SampleTangent(100f);
            var perpendicular = new Vector3(-tangent.z, 0f, tangent.x);
            var beside = position + tangent * 10f + perpendicular * 1.6f;
            var towardsLane = -perpendicular * 1.6f;
            var people = new List<TrafficPerson> { new(beside, towardsLane) };

            Assert.That(TrafficPeopleAhead.TryFindNearest(graph, car, people, 30f, 1.5f, 0f, out _,
                out _), Is.False, "the untouched position is outside the corridor");
            Assert.That(TrafficPeopleAhead.TryFindNearest(graph, car, people, 30f, 1.5f, 1f, out _,
                out _), Is.True, "one second ahead the person is in the corridor");
        }

        [Test]
        public void PeopleOutsideTheRoute_AreIgnored()
        {
            var graph = BuildStraight();
            var laneId = ForwardLane(graph);
            var lane = graph.Lanes[laneId];
            var car = TrafficCarKinematics.OnLane(laneId, 100f, 8f);
            var position = lane.SamplePosition(100f);
            var tangent = lane.SampleTangent(100f);
            var perpendicular = new Vector3(-tangent.z, 0f, tangent.x);
            var people = new List<TrafficPerson>
            {
                new(position - tangent * 5f, Vector3.zero),
                new(position + tangent * 10f + perpendicular * 3f, Vector3.zero)
            };

            Assert.That(TrafficPeopleAhead.TryFindNearest(graph, car, people, 30f, 1.5f, 0f, out _,
                out _), Is.False);
        }

        [Test]
        public void PersonStop_BrakesWithoutASpeedJumpAndStopsShortOfThePerson()
        {
            var graph = BuildStraight();
            var laneId = ForwardLane(graph);
            var lane = graph.Lanes[laneId];
            var simulation = SpawnCars(graph, 1, peopleOn: true);
            PlaceCar(simulation, graph, 0, laneId, 100f, 13f);
            var person = lane.SamplePosition(117f);
            simulation.SetPeople(new List<TrafficPerson> { new(person, Vector3.zero) });

            var car = simulation.Cars[0];
            var previousSpeed = car.Kinematics.Speed;
            var maxSpeedStep = 0f;
            var closest = float.MaxValue;
            for (var tick = 0; tick < 180; tick++)
            {
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
                maxSpeedStep = Mathf.Max(maxSpeedStep,
                    Mathf.Abs(car.Kinematics.Speed - previousSpeed));
                previousSpeed = car.Kinematics.Speed;
                closest = Mathf.Min(closest, HorizontalDistance(car.Position, person));
            }

            Assert.That(car.State, Is.EqualTo(TrafficMotionState.StoppedForPerson));
            Assert.That(maxSpeedStep, Is.LessThan(6f * TickSeconds + 0.02f),
                "braking must respect the configured deceleration, with no snap");
            Assert.That(closest, Is.GreaterThan(2f), "the stop point keeps the body margin");
        }

        [Test]
        public void ResumeDelay_StopsFlickerAfterThePersonClears()
        {
            var graph = BuildStraight();
            var laneId = ForwardLane(graph);
            var lane = graph.Lanes[laneId];
            var simulation = SpawnCars(graph, 1, peopleOn: true);
            PlaceCar(simulation, graph, 0, laneId, 100f, 8f);
            var person = lane.SamplePosition(104f);
            var people = new List<TrafficPerson> { new(person, Vector3.zero) };
            simulation.SetPeople(people);

            for (var tick = 0; tick < 90; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
            var car = simulation.Cars[0];
            Assert.That(car.Kinematics.Speed, Is.LessThan(0.2f), "fixture must be stopped by the person");

            people.Clear();
            for (var tick = 0; tick < 6; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(car.Kinematics.Speed, Is.LessThan(0.2f),
                "the 0.5 s resume delay must not release the car immediately");

            for (var tick = 0; tick < 30; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(car.Kinematics.Speed, Is.GreaterThan(1f), "after the delay the car must resume");
        }

        [Test]
        public void PersonBlock_StillHonksGivesUpAndTurnsClearOfThePerson()
        {
            var graph = BuildStraight();
            var laneId = ForwardLane(graph);
            var lane = graph.Lanes[laneId];
            var simulation = SpawnCars(graph, 1, peopleOn: true);
            PlaceCar(simulation, graph, 0, laneId, 100f, 0f);
            var person = lane.SamplePosition(104f);
            simulation.SetPeople(new List<TrafficPerson> { new(person, Vector3.zero) });
            var car = simulation.Cars[0];

            for (var tick = 0; tick < Mathf.RoundToInt(8.4f / TickSeconds); tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(car.HonkCount, Is.EqualTo(1), "a person block must honk like a player block");
            Assert.That(car.IsTurningAround || simulation.UTurnTotal > 0, Is.True,
                "a person who keeps standing must trigger the give-up U-turn");

            var closest = float.MaxValue;
            for (var tick = 0; tick < 160 && car.IsTurningAround; tick++)
            {
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
                if (car.Kinematics.Speed <= 0.1f) continue;
                closest = Mathf.Min(closest, HorizontalDistance(car.Position, person));
            }

            Assert.That(closest, Is.GreaterThanOrEqualTo(2f - 0.001f),
                "the manoeuvre must stay clear of the person, not of some other point");
        }

        private static bool TryFindCornerPair(TrafficLaneGraph graph, out int fromLaneId, out int toLaneId)
        {
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var successors = graph.GetSuccessors(laneId);
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = successors[i].LaneId;
                    if (graph.Lanes[laneId].Length < 10f || graph.Lanes[next].Length < 10f) continue;
                    fromLaneId = laneId;
                    toLaneId = next;
                    return true;
                }
            }

            fromLaneId = -1;
            toLaneId = -1;
            return false;
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
