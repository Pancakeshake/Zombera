using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Population;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The seam between Population's traffic target policy and the pure traffic simulation: the policy's 40-car
    ///     default, the serialized TrafficSystem cap and TrafficSimulationSettings.MaxActiveCars must all agree, and a
    ///     policy target must reach the simulation unchanged.
    /// </summary>
    [TestFixture]
    public sealed class TrafficTargetPolicySeamTests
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

        private static TrafficLaneGraph BuildStraightGraph()
        {
            return TrafficLaneGraphBuilder.Build(Roads(), new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true
            });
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

        private static void AssertPolicyTargetReachesTheSim(TrafficSimulation simulation, int maxCars, int expected,
            int living, float hour, float progress)
        {
            var target = TrafficTargetPolicy.ResolveTrafficTarget(living, hour, progress, maxCars);
            Assert.That(target, Is.EqualTo(expected), $"policy target for {living} living at {hour:00}:00");

            simulation.DesiredCount = target;
            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(simulation.TargetCount, Is.EqualTo(target),
                "a non-null population target passes through the simulation unchanged");
        }

        [Test]
        public void PopulationDefaultCapMatchesTrafficCap()
        {
            Assert.That(TrafficTargetPolicy.DefaultMaxCars, Is.EqualTo(40),
                "Population's default cap is the agreed 40-car budget");
            Assert.That(new TrafficSimulationSettings().MaxActiveCars, Is.EqualTo(TrafficTargetPolicy.DefaultMaxCars),
                "TrafficSimulationSettings must not drift from Population's default");
        }

        [Test]
        public void PolicyTargetsPassThroughTheSimUnchanged()
        {
            const int cap = 40;
            var simulation = new TrafficSimulation(BuildStraightGraph(), Roads(), Settings(cap), 41);

            // The numbers in TrafficTargetPolicy's own doc table: city centre by day reaches the cap, the
            // edge floor is 10 by day and 3 overnight, and a collapsed outbreak is exactly 0.
            AssertPolicyTargetReachesTheSim(simulation, cap, 40, 311, 12f, 0f);
            AssertPolicyTargetReachesTheSim(simulation, cap, 10, 6, 12f, 0f);
            AssertPolicyTargetReachesTheSim(simulation, cap, 3, 6, 2f, 0f);
            AssertPolicyTargetReachesTheSim(simulation, cap, 0, 311, 12f, 1f);
        }

        [Test]
        public void NullPolicyTargetKeepsTheOutbreakBudget()
        {
            const int cap = 40;
            var simulation = new TrafficSimulation(BuildStraightGraph(), Roads(), Settings(cap), 43);

            var target = TrafficTargetPolicy.Resolve(311, 12f, 0.5f, cap, storeReady: false, insideCity: true);
            Assert.That(target, Is.Null, "an unready store leaves Traffic's own budget in place");

            simulation.DesiredCount = target;
            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0.5f);

            Assert.That(simulation.TargetCount, Is.EqualTo(TrafficSpawnPolicy.ResolveTargetCount(cap, 0.5f)));
            Assert.That(simulation.TargetCount, Is.EqualTo(20));
        }

#if UNITY_EDITOR
        [Test]
        public void TrafficSystemCapMatchesPopulationDefault()
        {
            var host = new GameObject("traffic-cap-seam-probe");
            try
            {
                var system = host.AddComponent<TrafficSystem>();
                Assert.That(system.MaxActiveCars, Is.EqualTo(TrafficTargetPolicy.DefaultMaxCars),
                    "the serialized TrafficSystem cap is the same 40 Population assumes");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
#endif
    }
}
