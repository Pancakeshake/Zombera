using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The pure crowd simulation: spawn-ring search, walking on the sidewalk graph and the outbreak
    ///     budget, driven without a scene by the same class the offline 2D simulator runs.
    /// </summary>
    [TestFixture]
    public sealed class CrowdSimulationTests
    {
        private static SidewalkGraph BuildGraph()
        {
            var points = new List<Vector2>();
            for (var x = 0f; x <= 100f; x += 10f) points.Add(new Vector2(x, 0f));
            var road = CrowdTestData.Road(1, 10f, points.ToArray());
            return SidewalkGraphBuilder.Build(new[] { road }, CrowdTestData.SidewalkWidthMeters,
                CrowdTestData.CornerLinkRadiusMeters);
        }

        private static CrowdSimulationSettings Settings(int maxCivilians = 3)
        {
            return new CrowdSimulationSettings
            {
                MaxCivilians = maxCivilians,
                SpawnMinDistanceMeters = 5f,
                SpawnMaxDistanceMeters = 20f,
                DespawnDistanceMeters = 120f,
                AboveTargetLeaveDistanceMeters = 70f,
                SpawnIntervalSeconds = 0.1f,
                PrefabCount = 1,
                Walk = CrowdTestData.WalkSettings()
            };
        }

        private static CrowdSimulation NewSimulation(SidewalkGraph graph, int maxCivilians = 3)
        {
            return new CrowdSimulation(graph, Settings(maxCivilians), 17, _ => 0f);
        }

        [Test]
        public void SimulationReachesItsBudgetAndWalksOnTheSidewalk()
        {
            var graph = BuildGraph();
            var simulation = NewSimulation(graph);

            for (var tick = 0; tick < 20; tick++)
                simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);

            Assert.That(simulation.ActiveCount, Is.EqualTo(3));
            Assert.That(simulation.SpawnedTotal, Is.EqualTo(3));
            for (var i = 0; i < simulation.Civilians.Count; i++)
            {
                var civilian = simulation.Civilians[i];
                Assert.That(graph.GetPath(civilian.PathIndex), Is.Not.Null);
                Assert.That(DistanceToPath(graph, civilian), Is.LessThan(1.5f));
            }
        }

        [Test]
        public void SameSeedProducesTheSameCrowd()
        {
            var first = NewSimulation(BuildGraph());
            var second = NewSimulation(BuildGraph());

            for (var tick = 0; tick < 20; tick++)
            {
                first.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);
                second.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);
            }

            Assert.That(first.ActiveCount, Is.EqualTo(second.ActiveCount));
            for (var i = 0; i < first.Civilians.Count; i++)
            {
                Assert.That(Vector3.Distance(first.Civilians[i].Position, second.Civilians[i].Position),
                    Is.LessThan(0.0001f));
            }
        }

        [Test]
        public void FullOutbreakBudgetIsZero()
        {
            var simulation = NewSimulation(BuildGraph());

            simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 1f);

            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(simulation.ActiveCount, Is.EqualTo(0));
        }

        [Test]
        public void ZeroTargetCountsNoTargetAtMostOncePerRecheck()
        {
            var simulation = NewSimulation(BuildGraph());

            for (var tick = 0; tick < 5 * 30; tick++)
                simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 1f);

            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(simulation.Rejections.NoTarget, Is.GreaterThan(0));
            Assert.That(simulation.Rejections.NoTarget, Is.LessThanOrEqualTo(6),
                "5 s at target 0 must re-check about once a second, not once a tick");
        }

        private static float DistanceToPath(SidewalkGraph graph, CrowdSimCivilian civilian)
        {
            var path = graph.GetPath(civilian.PathIndex);
            var p = new Vector2(civilian.Position.x, civilian.Position.z);
            var nearest = float.MaxValue;
            for (var i = 0; i + 1 < path.Points.Count; i++)
            {
                var a = path.Points[i];
                var b = path.Points[i + 1];
                var ab = b - a;
                var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 0.000001f));
                var distance = Vector2.Distance(p, a + ab * t);
                if (distance < nearest) nearest = distance;
            }

            return nearest;
        }
    }
}
