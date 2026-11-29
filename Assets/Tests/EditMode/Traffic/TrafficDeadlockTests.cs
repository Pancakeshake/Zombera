using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    /// Deadlock bounds for saturated junctions: a four-way crossing and a 2x2 block whose four X junctions
    /// form a gridlock ring. Fixed seeds, maximum density, no player. No car may stay stopped past a bound,
    /// and cars must still be crossing junctions in the last third of the run.
    /// </summary>
    [TestFixture]
    public sealed class TrafficDeadlockTests
    {
        private const float TickSeconds = 1f / 30f;
        private const float RunSeconds = 180f;
        private const float MaxStoppedSeconds = 45f;

        private static readonly int[] Seeds = { 3, 17, 101 };

        [Test]
        public void FourWayCrossing_AtSaturation_NeverDeadlocks([ValueSource(nameof(Seeds))] int seed)
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(-150f, 0f), new Vector2(150f, 0f)),
                Road(1, new Vector2(0f, -150f), new Vector2(0f, 150f)),
            };
            AssertBounded(roads, seed, maxCars: 48);
        }

        [Test]
        public void BlockRing_AtSaturation_NeverGridlocks([ValueSource(nameof(Seeds))] int seed)
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, new Vector2(-100f, -40f), new Vector2(100f, -40f)),
                Road(1, new Vector2(-100f, 40f), new Vector2(100f, 40f)),
                Road(2, new Vector2(-40f, -100f), new Vector2(-40f, 100f)),
                Road(3, new Vector2(40f, -100f), new Vector2(40f, 100f)),
            };
            AssertBounded(roads, seed, maxCars: 72);
        }

        private static void AssertBounded(List<RoadPolyline> roads, int seed, int maxCars)
        {
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            var simulation = new TrafficSimulation(graph, roads, Settings(maxCars), seed);
            var ticks = Mathf.RoundToInt(RunSeconds / TickSeconds);
            var lateStart = ticks * 2 / 3;
            var laneByCar = new Dictionary<int, int>();
            var lateLaneChanges = 0;
            var worstStopped = 0f;
            var worstCar = -1;
            for (var tick = 0; tick < ticks; tick++)
            {
                simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
                TrackWorst(simulation, ref worstStopped, ref worstCar);
                var changes = CountLaneChanges(simulation, laneByCar);
                if (tick >= lateStart) lateLaneChanges += changes;
            }

            TestContext.Progress.WriteLine(
                $"DEADLOCK seed={seed} cars={simulation.ActiveCount} worstStopped={worstStopped:0.0}s car={worstCar} lateLaneChanges={lateLaneChanges} expiredGrants={simulation.ReservationTimeouts} gridlockRecycles={simulation.GridlockRecycles} {Describe(simulation, worstCar)}");
            Assert.That(worstStopped, Is.LessThanOrEqualTo(MaxStoppedSeconds), $"car {worstCar} stayed stopped");
            Assert.That(lateLaneChanges, Is.GreaterThan(0), "no car changed lane in the last third: traffic is frozen");
        }

        // Counts cars whose lane differs from the previous tick; a car seen for the first time is not a change.
        private static int CountLaneChanges(TrafficSimulation simulation, Dictionary<int, int> laneByCar)
        {
            var changes = 0;
            var cars = simulation.Cars;
            for (var i = 0; i < cars.Count; i++)
            {
                var lane = cars[i].Kinematics.LaneId;
                if (laneByCar.TryGetValue(cars[i].Id, out var previous) && previous != lane) changes++;
                laneByCar[cars[i].Id] = lane;
            }

            return changes;
        }

        private static string Describe(TrafficSimulation simulation, int carId)
        {
            var cars = simulation.Cars;
            for (var i = 0; i < cars.Count; i++)
            {
                var car = cars[i];
                if (car.Id != carId) continue;
                return $"lane={car.Kinematics.LaneId} next={car.Kinematics.NextLaneId} along={car.Kinematics.DistanceAlong:0.0} state={car.State} pos=({car.Position.x:0.0},{car.Position.z:0.0}) reservedNode={car.ReservedNodeId} stoppedNow={car.StoppedSeconds:0.0}";
            }

            return "car gone";
        }

        private static void TrackWorst(TrafficSimulation simulation, ref float worstStopped, ref int worstCar)
        {
            var cars = simulation.Cars;
            for (var i = 0; i < cars.Count; i++)
            {
                if (cars[i].StoppedSeconds <= worstStopped) continue;
                worstStopped = cars[i].StoppedSeconds;
                worstCar = cars[i].Id;
            }
        }

        private static RoadPolyline Road(int id, Vector2 from, Vector2 to)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = RoadClass.Local,
                widthMeters = 6f,
                pointsXZ = new List<Vector2> { from, to },
            };
        }

        private static TrafficLaneGraphSettings LaneSettings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 6f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                MinimumLaneLengthMeters = 0.25f,
                LeftHandTraffic = true,
                BuildOppositeDirectionLanes = true,
                RoadClassFilter = TrafficRoadClassFilter.All,
            };
        }

        private static TrafficSimulationSettings Settings(int maxCars)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = maxCars,
                SpawnIntervalSeconds = 0.1f,
                SpawnRingInnerMeters = 0f,
                SpawnRingOuterMeters = 140f,
                DespawnSoftRadiusMeters = 400f,
                DespawnHardRadiusMeters = 500f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                Motion = new TrafficMotionSettings(),
            };
        }
    }
}
