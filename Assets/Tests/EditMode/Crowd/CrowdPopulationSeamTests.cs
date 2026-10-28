using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The population seam of the pure crowd simulation: an explicit desired count, identified spawn
    ///     requests (with body ids and position hints) and exactly one despawn callback per person.
    /// </summary>
    [TestFixture]
    public sealed class CrowdPopulationSeamTests
    {
        private static SidewalkGraph BuildGraph()
        {
            var points = new List<Vector2>();
            for (var x = 0f; x <= 100f; x += 10f) points.Add(new Vector2(x, 0f));
            var road = CrowdTestData.Road(1, 10f, points.ToArray());
            return SidewalkGraphBuilder.Build(new[] { road }, CrowdTestData.SidewalkWidthMeters,
                CrowdTestData.CornerLinkRadiusMeters);
        }

        private static CrowdSimulationSettings Settings(int maxCivilians, int prefabCount = 1)
        {
            return new CrowdSimulationSettings
            {
                MaxCivilians = maxCivilians,
                SpawnMinDistanceMeters = 5f,
                SpawnMaxDistanceMeters = 20f,
                DespawnDistanceMeters = 120f,
                AboveTargetLeaveDistanceMeters = 70f,
                SpawnIntervalSeconds = 0.1f,
                PrefabCount = prefabCount,
                Walk = CrowdTestData.WalkSettings()
            };
        }

        private static void Step(CrowdSimulation simulation, int ticks, float progress = 0f,
            Vector2? focus = null)
        {
            var position = focus ?? new Vector2(50f, 0f);
            for (var tick = 0; tick < ticks; tick++) simulation.Step(1f / 30f, position, true, progress);
        }

        [Test]
        public void NullDesiredCountKeepsTheOutbreakBudget()
        {
            var simulation = new CrowdSimulation(BuildGraph(), Settings(4), 3, _ => 0f);

            simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);
            Assert.That(simulation.TargetCount, Is.EqualTo(4));

            simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0.5f);
            Assert.That(simulation.TargetCount, Is.EqualTo(2));

            simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 1f);
            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(simulation.DesiredCount, Is.Null);
        }

        [Test]
        public void DesiredCountIsClampedToTheCapAndReachedButNeverExceeded()
        {
            // The cap is raised HERE only; the shipped default stays 24.
            var simulation = new CrowdSimulation(BuildGraph(), Settings(40), 7, _ => 0f);
            simulation.DesiredCount = 40;

            var peak = 0;
            for (var tick = 0; tick < 15 * 30; tick++)
            {
                simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);
                peak = Mathf.Max(peak, simulation.ActiveCount);
            }

            Assert.That(simulation.TargetCount, Is.EqualTo(40));
            Assert.That(peak, Is.EqualTo(40));
            Assert.That(simulation.ActiveCount, Is.EqualTo(40));

            simulation.DesiredCount = 999;
            simulation.Step(1f / 30f, new Vector2(50f, 0f), true, 0f);
            Assert.That(simulation.TargetCount, Is.EqualTo(40), "a desired count is clamped to the cap");
        }

        [Test]
        public void EnqueuedPersonDespawnsOnceWhileAnonymousNeverDoes()
        {
            var settings = Settings(4);
            var simulation = new CrowdSimulation(BuildGraph(), settings, 11, _ => 0f);
            simulation.DesiredCount = 3;

            var events = new List<(int PersonId, bool Alive)>();
            simulation.PersonDespawned += (personId, position, alive) => events.Add((personId, alive));

            Step(simulation, 10); // anonymous fill to 3
            Assert.That(simulation.ActiveCount, Is.EqualTo(3));
            Assert.That(simulation.EnqueueSpawn(7, null, null), Is.True);

            // The queue is respected: with the budget already met the request waits for room.
            Step(simulation, 10);
            Assert.That(ActivePersonIds(simulation), Has.No.Member(7));

            simulation.DesiredCount = 4;
            Step(simulation, 20);
            Assert.That(ActivePersonIds(simulation), Has.Member(7));

            settings.DespawnDistanceMeters = 1f;
            settings.AboveTargetLeaveDistanceMeters = 1f;
            Step(simulation, 1, focus: new Vector2(500f, 500f)); // everyone is far outside the despawn radius

            Assert.That(simulation.ActiveCount, Is.EqualTo(0));
            Assert.That(events.Count, Is.EqualTo(1), "only the identified civilian raises a callback");
            Assert.That(events[0].PersonId, Is.EqualTo(7));
            Assert.That(events[0].Alive, Is.True, "a despawn-radius leave is alive");
        }

        [Test]
        public void MarkDeadRaisesOneAliveFalseCallback()
        {
            var simulation = new CrowdSimulation(BuildGraph(), Settings(1), 13, _ => 0f);
            simulation.DesiredCount = 1;
            simulation.EnqueueSpawn(21, null, null);

            var events = new List<(int PersonId, bool Alive)>();
            simulation.PersonDespawned += (personId, position, alive) => events.Add((personId, alive));

            Step(simulation, 30);
            Assert.That(ActivePersonIds(simulation), Has.Member(21));

            Assert.That(simulation.MarkDead(21), Is.True);
            Assert.That(simulation.MarkDead(21), Is.False);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].PersonId, Is.EqualTo(21));
            Assert.That(events[0].Alive, Is.False);

            Step(simulation, 5); // the anonymous replacement must stay silent
            Assert.That(events.Count, Is.EqualTo(1));
        }

        [Test]
        public void BodyIdSelectsTheCatalogEntryAndAPositionHintIsHonoured()
        {
            var settings = Settings(1, prefabCount: 2);
            settings.ResolveBodyId = bodyId => bodyId == "Civilian_B" ? 1 : -1;
            var simulation = new CrowdSimulation(BuildGraph(), settings, 17, _ => 0f);
            simulation.DesiredCount = 1;

            Assert.That(simulation.EnqueueSpawn(31, "Civilian_B", new Vector2(65f, 0f)), Is.True);
            Step(simulation, 5);

            var civilian = simulation.Civilians[0];
            Assert.That(civilian.PersonId, Is.EqualTo(31));
            Assert.That(civilian.PrefabIndex, Is.EqualTo(1), "the requested catalog body was used");
            Assert.That(civilian.BodyId, Is.EqualTo("Civilian_B"));
            var spawnedAt = new Vector2(civilian.Position.x, civilian.Position.z);
            Assert.That(Vector2.Distance(spawnedAt, new Vector2(65f, 0f)), Is.LessThanOrEqualTo(12.5f),
                "an in-ring position hint spawns on the nearest sidewalk sample");
        }

        [Test]
        public void RequestRingIsBoundedAndCountsTheRefusal()
        {
            var simulation = new CrowdSimulation(BuildGraph(), Settings(2), 19, _ => 0f);
            for (var i = 0; i < CrowdSimulation.SpawnRequestCapacity; i++)
                Assert.That(simulation.EnqueueSpawn(i, null, null), Is.True);

            Assert.That(simulation.EnqueueSpawn(999, null, null), Is.False);
            Assert.That(simulation.Rejections.QueueFull, Is.EqualTo(1));
        }

        private static List<int> ActivePersonIds(CrowdSimulation simulation)
        {
            var ids = new List<int>(simulation.Civilians.Count);
            for (var i = 0; i < simulation.Civilians.Count; i++) ids.Add(simulation.Civilians[i].PersonId);
            return ids;
        }
    }
}
