#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The Unity binding half of the carjack hook: eligibility (bound/stopped/non-bike), the instance
    ///     hand-over and the id lookup. The pure removal/report contract is covered by TrafficDetachTests,
    ///     which the offline harness runs without a scene.
    ///     The whole file is UNITY_EDITOR-guarded because tools/offline/tests links every file in this
    ///     folder into a plain .NET project that never compiles the MonoBehaviour binding.
    /// </summary>
    [TestFixture]
    public sealed class TrafficSystemDetachTests
    {
        private const float TickSeconds = 1f / 30f;
        private const float SpeedLimit = 0.5f;

        private static readonly FieldInfo SimulationField = PrivateField("_simulation");
        private static readonly FieldInfo CarsField = PrivateField("_cars");
        private static readonly FieldInfo CarsByIdField = PrivateField("_carsById");
        private static readonly System.Type AgentType = typeof(TrafficSystem).Assembly.GetType(
            "Zombera.World.Traffic.TrafficCarAgent", throwOnError: true);

        private GameObject _host;
        private TrafficSystem _system;
        private TrafficSimulation _simulation;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject("traffic-detach-probe");
            _system = _host.AddComponent<TrafficSystem>();
            _system.Initialize();

            var roads = Roads();
            var graph = TrafficLaneGraphBuilder.Build(roads, LaneSettings());
            _simulation = new TrafficSimulation(graph, roads, Settings(4), 17);
            SimulationField.SetValue(_system, _simulation);
        }

        [TearDown]
        public void TearDown()
        {
            if (_host == null) return;
            Object.DestroyImmediate(_host);
            _host = null;
        }

        [Test]
        public void TryDetachCar_RefusesUnknownId()
        {
            Assert.That(_system.TryDetachCar(424242, out var instance), Is.False);
            Assert.That(instance, Is.Null);
        }

        [Test]
        public void TryDetachCar_RefusesBikeEvenWhenStopped()
        {
            var carId = SpawnBoundCar(0f);
            var bike = new GameObject("bike-probe");
            bike.transform.SetParent(_host.transform, false);
            SetAgentField(carId, "RiderAttachment", bike.AddComponent<TrafficRiderAttachment>());

            Assert.That(_system.TryDetachCar(carId, out var instance), Is.False);
            Assert.That(instance, Is.Null);
            Assert.That(_system.TryGetCarById(carId, out _), Is.True, "a refused detach must keep the binding");
        }

        [Test]
        public void TryDetachCar_RefusesACarMovingAboveTheLimit()
        {
            var carId = SpawnBoundCar(SpeedLimit + 0.01f);

            Assert.That(_system.TryDetachCar(carId, out var instance), Is.False);
            Assert.That(instance, Is.Null);
            Assert.That(_system.TryGetCarById(carId, out _), Is.True);
        }

        [Test]
        public void TryDetachCar_HandsOverTheStoppedInstanceAndForgetsTheCar()
        {
            var carId = SpawnBoundCar(0f);
            var detached = 0;
            var detachedId = 0;
            GameObject detachedInstance = null;
            _system.CarDetached += (id, handedOver) =>
            {
                detached++;
                detachedId = id;
                detachedInstance = handedOver;
            };

            Assert.That(_system.TryDetachCar(carId, out var instance), Is.True);
            Assert.That(instance, Is.Not.Null);
            Assert.That(instance.activeSelf, Is.True, "the handed-over car must not be a hidden/pooled instance");
            Assert.That(detached, Is.EqualTo(1));
            Assert.That(detachedId, Is.EqualTo(carId));
            Assert.That(detachedInstance, Is.SameAs(instance));
            Assert.That(_system.ActiveCarCount, Is.EqualTo(0));
            Assert.That(_system.TryGetCarById(carId, out _), Is.False);
            Assert.That(_simulation.TryRemoveCar(carId), Is.False, "the car is already out of the simulation");
            Assert.That(_system.TryDetachCar(carId, out var again), Is.False);
            Assert.That(again, Is.Null);
        }

        [Test]
        public void TryGetCarById_ReturnsTheSameSnapshotAsTheIndexLookupAndMissesUnknownIds()
        {
            var carId = SpawnBoundCar(0f);
            SetAgentField(carId, "SpeedMetersPerSecond", 3f);

            Assert.That(_system.TryGetCarById(carId, out var byId), Is.True);
            Assert.That(_system.TryGetActiveCar(0, out var byIndex), Is.True);
            Assert.That(byId.Id, Is.EqualTo(carId));
            Assert.That(byIndex.Id, Is.EqualTo(carId));
            Assert.That(byId.Transform, Is.SameAs(byIndex.Transform));
            Assert.That(byId.SpeedMetersPerSecond, Is.EqualTo(3f));
            Assert.That(byId.IsBike, Is.False);

            Assert.That(_system.TryGetCarById(987654, out var miss), Is.False);
            Assert.That(miss.Transform, Is.Null);
        }

        private static FieldInfo PrivateField(string name)
        {
            return typeof(TrafficSystem).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                   ?? throw new System.InvalidOperationException(
                       $"TrafficSystem.{name} moved; the binding test needs it");
        }

        private static List<RoadPolyline> Roads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 1,
                    roadClass = RoadClass.Local,
                    widthMeters = 8f,
                    pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
                }
            };
        }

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

        /// <summary>Spawns one simulated car and binds a pooled-style agent for it, at the given speed.</summary>
        private int SpawnBoundCar(float speedMetersPerSecond)
        {
            for (var tick = 0; tick < 400 && _simulation.ActiveCount == 0; tick++)
                _simulation.Step(TickSeconds, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(_simulation.ActiveCount, Is.GreaterThan(0), "fixture must spawn a car");

            var carId = _simulation.Cars[0].Id;
            var instance = new GameObject("car-" + carId);
            instance.transform.SetParent(_host.transform, false);
            var agent = System.Activator.CreateInstance(AgentType, nonPublic: true);
            SetAgentField(agent, "Id", carId);
            SetAgentField(agent, "Instance", instance);
            SetAgentField(agent, "SpeedMetersPerSecond", speedMetersPerSecond);
            ((IList)CarsField.GetValue(_system)).Add(agent);
            ((IDictionary)CarsByIdField.GetValue(_system))[carId] = agent;
            return carId;
        }

        private void SetAgentField(int carId, string name, object value)
        {
            var agent = ((IDictionary)CarsByIdField.GetValue(_system))[carId];
            SetAgentField(agent, name, value);
        }

        private static void SetAgentField(object agent, string name, object value)
        {
            var field = AgentType.GetField(name, BindingFlags.Instance | BindingFlags.Public)
                        ?? throw new System.InvalidOperationException(
                            $"TrafficCarAgent.{name} moved; the binding test needs it");
            field.SetValue(agent, value);
        }
    }
}
#endif
