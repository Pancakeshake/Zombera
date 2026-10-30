using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The pure half of the carjack hook: a car leaves the simulation without a despawn report (the
    ///     host keeps its instance, so it must never be recycled), the id never reports again, ambient
    ///     traffic refills the slot, and a detached directed car fails once and never arrives.
    /// </summary>
    [TestFixture]
    public sealed class TrafficDetachTests
    {
        private const float TickSeconds = 1f / 30f;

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

        private static List<RoadPolyline> StraightRoads()
        {
            return new List<RoadPolyline> { Road(1, new Vector2(-200f, 0f), new Vector2(200f, 0f)) };
        }

        private static List<RoadPolyline> JunctionRoads()
        {
            return new List<RoadPolyline>
            {
                Road(0, new Vector2(0f, 0f), new Vector2(200f, 0f)),
                Road(1, new Vector2(100f, -50f), new Vector2(100f, 50f))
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
                DirectedSpawnMaxDistanceMeters = 45f,
                DirectedCandidateCount = 16,
                CurbOffsetMeters = 2.5f,
                LeftHandTraffic = true,
                Motion = new TrafficMotionSettings()
            };
        }

        private static TrafficSimulation SpawnAmbient(TrafficLaneGraph graph, List<RoadPolyline> roads,
            int count)
        {
            var simulation = new TrafficSimulation(graph, roads, Settings(count), 37);
            for (var tick = 0; tick < 400 && simulation.ActiveCount < count; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.ActiveCount, Is.EqualTo(count), "fixture must spawn the requested cars");
            return simulation;
        }

        private static bool ContainsCar(TrafficSimulation simulation, int carId)
        {
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                if (simulation.Cars[i].Id == carId) return true;
            }

            return false;
        }

        /// <summary>The longest lane that ends at a welded junction (degree 3 or more), as the parking tests use.</summary>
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

            Assert.That(best, Is.Not.Null, "the junction graph has no lane ending at a junction");
            return best;
        }

        private static bool DespawnReported(TrafficSimulation simulation, int carId)
        {
            for (var i = 0; i < simulation.DespawnedThisStep.Count; i++)
            {
                if (simulation.DespawnedThisStep[i].CarId == carId) return true;
            }

            return false;
        }

        [Test]
        public void TryRemoveCar_RefusesAnUnknownId()
        {
            var graph = TrafficLaneGraphBuilder.Build(StraightRoads(), LaneSettings());
            var simulation = SpawnAmbient(graph, StraightRoads(), 1);
            var before = simulation.ActiveCount;

            Assert.That(simulation.TryRemoveCar(999999), Is.False);
            Assert.That(simulation.ActiveCount, Is.EqualTo(before), "a miss must not disturb active cars");
        }

        [Test]
        public void TryRemoveCar_RemovesTheCarWithoutADespawnReportAndIsIdempotent()
        {
            var graph = TrafficLaneGraphBuilder.Build(StraightRoads(), LaneSettings());
            var simulation = SpawnAmbient(graph, StraightRoads(), 2);
            var carId = simulation.Cars[0].Id;
            var before = simulation.ActiveCount;

            Assert.That(simulation.TryRemoveCar(carId), Is.True);
            Assert.That(simulation.ActiveCount, Is.EqualTo(before - 1));
            Assert.That(ContainsCar(simulation, carId), Is.False, "the detached id must leave the car list");
            Assert.That(DespawnReported(simulation, carId), Is.False,
                "a detached car must not be reported to the binding's recycle list");
            Assert.That(simulation.TryRemoveCar(carId), Is.False, "a second detach of the same id must miss");
        }

        [Test]
        public void DetachedIdNeverAppearsInALaterDespawnReport()
        {
            var graph = TrafficLaneGraphBuilder.Build(StraightRoads(), LaneSettings());
            var simulation = SpawnAmbient(graph, StraightRoads(), 2);
            var carId = simulation.Cars[0].Id;

            Assert.That(simulation.TryRemoveCar(carId), Is.True);
            for (var tick = 0; tick < 120; tick++)
            {
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
                Assert.That(ContainsCar(simulation, carId), Is.False, $"id reappeared at tick {tick}");
                Assert.That(DespawnReported(simulation, carId), Is.False,
                    $"detached id was despawn-reported at tick {tick}");
            }
        }

        [Test]
        public void AmbientCountRefillsToTargetAfterADetach()
        {
            var graph = TrafficLaneGraphBuilder.Build(StraightRoads(), LaneSettings());
            var simulation = SpawnAmbient(graph, StraightRoads(), 2);
            var removedId = simulation.Cars[0].Id;
            var target = simulation.TargetCount;

            Assert.That(simulation.TryRemoveCar(removedId), Is.True);
            Assert.That(simulation.ActiveCount, Is.LessThan(target));

            for (var tick = 0; tick < 300 && simulation.ActiveCount < target; tick++)
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.ActiveCount, Is.EqualTo(target),
                "ambient traffic must refill the slot through the normal spawn target");
            Assert.That(ContainsCar(simulation, removedId), Is.False);
        }

        [Test]
        public void DirectedCarDetachedEnRoute_FailsOnceAndNeverArrives()
        {
            var roads = JunctionRoads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var simulation = new TrafficSimulation(graph, roads, DirectedSettings(), 31)
            {
                DesiredCount = 0
            };
            var goal = FindGoalLaneEndingAtJunction(graph);
            var focus = goal.SamplePosition(0f);
            var destination = goal.SamplePosition(goal.Length * 0.5f);
            simulation.Step(TickSeconds, focus, false, Vector3.zero, 0f);
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, destination, 1f);
            Assert.That(carId, Is.GreaterThan(0), "the junction fixture must offer a routed directed spawn");

            for (var tick = 0; tick < 30; tick++)
                simulation.Step(TickSeconds, focus, false, Vector3.zero, 0f);
            var enRoute = FindCar(simulation, carId);
            Assert.That(enRoute, Is.Not.Null);
            Assert.That(enRoute.IsParked, Is.False, "this case must detach before the car reaches its kerb");
            Assert.That(simulation.TryRemoveCar(carId), Is.True);

            AssertDetachedDirectedReportsOnce(simulation, focus, carId, 600);
        }

        [Test]
        public void DirectedCarDetachedWhileParkedAtTheKerb_FailsOnceAndNeverArrivesAgain()
        {
            var roads = JunctionRoads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var simulation = new TrafficSimulation(graph, roads, DirectedSettings(), 43)
            {
                DesiredCount = 0
            };
            var goal = FindGoalLaneEndingAtJunction(graph);
            var focus = goal.SamplePosition(0f);
            var destination = goal.SamplePosition(goal.Length * 0.5f);
            simulation.Step(TickSeconds, focus, false, Vector3.zero, 0f);
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, destination, 1f);
            Assert.That(carId, Is.GreaterThan(0));

            var parked = false;
            for (var tick = 0; tick < 12000 && !parked; tick++)
            {
                simulation.Step(TickSeconds, focus, false, Vector3.zero, 0f);
                parked = FindCar(simulation, carId)?.IsParked == true;
            }

            Assert.That(parked, Is.True, "the directed car must park before the parked-detach case is exercised");
            Assert.That(simulation.TryRemoveCar(carId), Is.True);

            AssertDetachedDirectedReportsOnce(simulation, focus, carId, 600);
        }

        private static TrafficSimCar FindCar(TrafficSimulation simulation, int carId)
        {
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                if (simulation.Cars[i].Id == carId) return simulation.Cars[i];
            }

            return null;
        }

        /// <summary>
        ///     The next step publishes the one queued failure; the following steps must never name the id
        ///     in a failure, arrival or honk.
        /// </summary>
        private static void AssertDetachedDirectedReportsOnce(TrafficSimulation simulation, Vector3 focus,
            int carId, int laterTicks)
        {
            Assert.That(DespawnReported(simulation, carId), Is.False,
                "a detached directed car must not enter the binding's recycle list");

            var failures = new List<int>();
            var arrivals = new List<int>();
            StepAndCollect(simulation, focus, 1, failures, arrivals);
            Assert.That(failures, Has.Exactly(1).EqualTo(carId),
                "a detached directed car must fire DirectedCarFailed exactly once");
            Assert.That(simulation.DirectedFailuresTotal, Is.EqualTo(1));
            Assert.That(arrivals, Has.None.EqualTo(carId));

            failures.Clear();
            arrivals.Clear();
            StepAndCollect(simulation, focus, laterTicks, failures, arrivals);

            Assert.That(failures, Has.None.EqualTo(carId), "a detached id must not fail a second time");
            Assert.That(arrivals, Has.None.EqualTo(carId), "a detached id must never report CarArrived");
            Assert.That(simulation.DirectedFailuresTotal, Is.EqualTo(1));
            Assert.That(ContainsCar(simulation, carId), Is.False);
        }

        private static void StepAndCollect(TrafficSimulation simulation, Vector3 focus, int ticks,
            List<int> failures, List<int> arrivals)
        {
            for (var tick = 0; tick < ticks; tick++)
            {
                simulation.Step(TickSeconds, focus, false, Vector3.zero, 0f);
                for (var i = 0; i < simulation.FailedThisStep.Count; i++)
                    failures.Add(simulation.FailedThisStep[i]);
                for (var i = 0; i < simulation.ArrivedThisStep.Count; i++)
                    arrivals.Add(simulation.ArrivedThisStep[i].CarId);
            }
        }
    }
}
