using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The population seam of the pure traffic simulation: an explicit desired car count that wins over
    ///     the outbreak budget but never exceeds the cap.
    /// </summary>
    [TestFixture]
    public sealed class TrafficPopulationSeamTests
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

        [Test]
        public void NullDesiredCountKeepsTheOutbreakBudget()
        {
            var simulation = new TrafficSimulation(BuildStraightGraph(), Roads(), Settings(4), 29);

            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.TargetCount, Is.EqualTo(4));

            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0.5f);
            Assert.That(simulation.TargetCount, Is.EqualTo(2));

            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 1f);
            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(simulation.DesiredCount, Is.Null);
        }

        [Test]
        public void DesiredCountIsReachedButNeverExceedsTheCap()
        {
            var simulation = new TrafficSimulation(BuildStraightGraph(), Roads(), Settings(8), 31);
            simulation.DesiredCount = 6;

            var peak = 0;
            for (var tick = 0; tick < 10 * 30; tick++)
            {
                simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 1f);
                peak = Mathf.Max(peak, simulation.ActiveCount);
            }

            Assert.That(simulation.TargetCount, Is.EqualTo(6), "a desired count ignores the outbreak ramp");
            Assert.That(simulation.ActiveCount, Is.EqualTo(6));
            Assert.That(peak, Is.LessThanOrEqualTo(6));

            simulation.DesiredCount = 999;
            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.TargetCount, Is.EqualTo(8), "a desired count is clamped to the cap");
        }

        [Test]
        public void DesiredCountIsClampedToTheFortyCarDefault()
        {
            var simulation = new TrafficSimulation(BuildStraightGraph(), Roads(), Settings(40), 37);
            simulation.DesiredCount = 999;

            simulation.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);
            Assert.That(simulation.TargetCount, Is.EqualTo(40), "40 is the default cap");
        }

#if UNITY_EDITOR
        [Test]
        public void TrafficSystemExposesItsSerializedCap()
        {
            var host = new GameObject("traffic-cap-probe");
            try
            {
                var system = host.AddComponent<TrafficSystem>();
                Assert.That(system.MaxActiveCars, Is.EqualTo(40),
                    "Population reads this instead of mirroring the 40 default as a constant");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
#endif
    }
}
