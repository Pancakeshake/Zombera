using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The run-over seam of the pure crowd: any active civilian can leave without a prior hold, using the
    ///     detach path (slot freed, never despawn-reported), and an identified one reports its death exactly
    ///     once while an anonymous one reports nothing.
    /// </summary>
    [TestFixture]
    public sealed class CivilianRunOverTests
    {
        private const float Dt = 1f / 30f;
        private static readonly Vector2 _focus = new(50f, 0f);

        private static SidewalkGraph BuildGraph()
        {
            var points = new List<Vector2>();
            for (var x = 0f; x <= 100f; x += 10f) points.Add(new Vector2(x, 0f));
            var road = CrowdTestData.Road(1, 10f, points.ToArray());
            return SidewalkGraphBuilder.Build(new[] { road }, CrowdTestData.SidewalkWidthMeters,
                CrowdTestData.CornerLinkRadiusMeters);
        }

        private static CrowdSimulationSettings Settings(int maxCivilians = 4, int maxHeld = 4)
        {
            return new CrowdSimulationSettings
            {
                MaxCivilians = maxCivilians,
                SpawnMinDistanceMeters = 5f,
                SpawnMaxDistanceMeters = 20f,
                DespawnDistanceMeters = 120f,
                AboveTargetLeaveDistanceMeters = 70f,
                SpawnIntervalSeconds = 0.05f,
                PrefabCount = 1,
                MaxHeld = maxHeld,
                HoldSafetyTimeoutSeconds = 120f,
                Walk = CrowdTestData.WalkSettings()
            };
        }

        private static CrowdSimulation NewSimulation(CrowdSimulationSettings settings, int seed)
        {
            return new CrowdSimulation(BuildGraph(), settings, seed, _ => 0f);
        }

        private static void Step(CrowdSimulation simulation, int ticks)
        {
            for (var tick = 0; tick < ticks; tick++) simulation.Step(Dt, _focus, true, 0f);
        }

        private static void Fill(CrowdSimulation simulation, int target)
        {
            for (var tick = 0; tick < 1200 && simulation.ActiveCount < target; tick++)
                simulation.Step(Dt, _focus, true, 0f);
            Assert.That(simulation.ActiveCount, Is.EqualTo(target), "the crowd did not fill");
        }

        private static bool Contains(CrowdSimulation simulation, int civilianId)
        {
            for (var i = 0; i < simulation.Civilians.Count; i++)
                if (simulation.Civilians[i].Id == civilianId) return true;
            return false;
        }

        private static bool DespawnReported(CrowdSimulation simulation, int civilianId)
        {
            for (var i = 0; i < simulation.DespawnedThisStep.Count; i++)
                if (simulation.DespawnedThisStep[i].CivilianId == civilianId) return true;
            return false;
        }

        [Test]
        public void TryRemoveCivilianRefusesAnUnknownId()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 2), 3);
            Fill(simulation, 1);
            var before = simulation.ActiveCount;

            Assert.That(simulation.TryRemoveCivilian(424242, out var personId), Is.False);
            Assert.That(personId, Is.EqualTo(-1));
            Assert.That(simulation.ActiveCount, Is.EqualTo(before), "a miss must not disturb the crowd");
        }

        [Test]
        public void RemovesHeldAndUnheldCiviliansWithoutAPriorHold()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 3, maxHeld: 2), 5);
            Fill(simulation, 3);
            var held = simulation.Civilians[0];
            var unheld = simulation.Civilians[1];

            Assert.That(simulation.TryHold(held.Id, Vector3.zero), Is.True);
            Assert.That(simulation.TryRemoveCivilian(held.Id, out var heldPersonId), Is.True);
            Assert.That(heldPersonId, Is.EqualTo(-1));
            Assert.That(simulation.HeldCount, Is.EqualTo(0), "the removed hold is gone");
            Assert.That(simulation.TryGetCivilian(held.Id, out _), Is.False);

            Assert.That(simulation.TryRemoveCivilian(unheld.Id, out _), Is.True);
            Assert.That(simulation.ActiveCount, Is.EqualTo(1));
            Assert.That(simulation.TryGetCivilian(unheld.Id, out _), Is.False);
            Assert.That(simulation.TryRemoveCivilian(held.Id, out _), Is.False,
                "a removed id cannot be removed twice");
        }

        [Test]
        public void RemovedIdIsNeverDespawnReportedOrResimulatedAndTheSlotRefills()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 2), 7);
            simulation.DesiredCount = 2;
            Fill(simulation, 2);
            var removed = simulation.Civilians[0];
            var removedId = removed.Id;
            var spawnedBefore = simulation.SpawnedTotal;

            Assert.That(simulation.TryRemoveCivilian(removedId, out _), Is.True);
            Assert.That(Contains(simulation, removedId), Is.False);
            Assert.That(DespawnReported(simulation, removedId), Is.False,
                "a removed civilian must not enter the binding's recycle list");

            for (var tick = 0; tick < 120; tick++)
            {
                Step(simulation, 1);
                Assert.That(Contains(simulation, removedId), Is.False, $"id reappeared at tick {tick}");
                Assert.That(DespawnReported(simulation, removedId), Is.False,
                    $"removed id was despawn-reported at tick {tick}");
            }

            Assert.That(simulation.TargetCount, Is.EqualTo(2));
            Assert.That(simulation.ActiveCount, Is.EqualTo(2), "the freed slot refilled to the target");
            Assert.That(simulation.SpawnedTotal, Is.GreaterThan(spawnedBefore));
        }

        [Test]
        public void IdentifiedCivilianReportsItsDeathExactlyOnce()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 1), 11);
            simulation.DesiredCount = 1;
            Assert.That(simulation.EnqueueSpawn(77, null, null), Is.True);
            Fill(simulation, 1);
            var civilian = simulation.Civilians[0];
            var removedId = civilian.Id;
            Assert.That(civilian.PersonId, Is.EqualTo(77));

            var events = new List<(int PersonId, bool Alive)>();
            simulation.PersonDespawned += (personId, position, alive) => events.Add((personId, alive));

            Assert.That(simulation.TryRemoveCivilian(removedId, out var reportedPersonId), Is.True);
            Assert.That(reportedPersonId, Is.EqualTo(77));
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events[0].PersonId, Is.EqualTo(77));
            Assert.That(events[0].Alive, Is.False, "a run-over is a death report, like MarkDead");

            Step(simulation, 120);
            Assert.That(events, Has.Count.EqualTo(1), "the death must not repeat on later steps");
            Assert.That(Contains(simulation, removedId), Is.False);
            Assert.That(DespawnReported(simulation, removedId), Is.False,
                "the identified civilian still must not be despawn-reported");
        }

        [Test]
        public void AnonymousCivilianReportsNoDeath()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 1), 13);
            Fill(simulation, 1);
            var civilian = simulation.Civilians[0];
            Assert.That(civilian.PersonId, Is.EqualTo(-1), "the fixture must produce an anonymous civilian");

            var events = new List<int>();
            simulation.PersonDespawned += (personId, position, alive) => events.Add(personId);

            Assert.That(simulation.TryRemoveCivilian(civilian.Id, out var personId), Is.True);
            Assert.That(personId, Is.EqualTo(-1));
            Assert.That(events, Is.Empty);

            Step(simulation, 120);
            Assert.That(events, Is.Empty, "anonymous civilians never report");
        }

        [Test]
        public void RemovingAHeldCivilianClearsTheHoldCountAndFreesTheHoldSlot()
        {
            var simulation = NewSimulation(Settings(maxCivilians: 2, maxHeld: 1), 17);
            Fill(simulation, 2);
            var first = simulation.Civilians[0];
            var second = simulation.Civilians[1];

            Assert.That(simulation.TryHold(first.Id, Vector3.zero), Is.True);
            Assert.That(simulation.HeldCount, Is.EqualTo(1));
            Assert.That(simulation.TryHold(second.Id, Vector3.zero), Is.False, "MaxHeld is 1");

            Assert.That(simulation.TryRemoveCivilian(first.Id, out _), Is.True);
            Assert.That(simulation.HeldCount, Is.EqualTo(0), "a graph rebuild is no longer blocked");
            Assert.That(simulation.TryHold(second.Id, Vector3.zero), Is.True, "the hold slot was freed");

            simulation.Reset();
            Assert.That(simulation.ActiveCount, Is.EqualTo(1), "Reset still protects the new hold");
            Assert.That(simulation.HeldCount, Is.EqualTo(1));
        }
    }
}
