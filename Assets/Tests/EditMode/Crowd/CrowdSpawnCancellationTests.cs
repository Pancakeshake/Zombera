using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;

namespace Zombera.Tests.Crowd
{
    /// <summary>
    ///     The cancellation half of the population seam: every accepted request ends in exactly one of a
    ///     spawn (and later despawn), or <see cref="CrowdSimulation.SpawnRequestCancelled" />.
    /// </summary>
    [TestFixture]
    public sealed class CrowdSpawnCancellationTests
    {
        private static SidewalkGraph BuildGraph()
        {
            var points = new List<Vector2>();
            for (var x = 0f; x <= 100f; x += 10f) points.Add(new Vector2(x, 0f));
            var road = CrowdTestData.Road(1, 10f, points.ToArray());
            return SidewalkGraphBuilder.Build(new[] { road }, CrowdTestData.SidewalkWidthMeters,
                CrowdTestData.CornerLinkRadiusMeters);
        }

        private static CrowdSimulationSettings Settings(int maxCivilians)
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

        private static CrowdSimulation NewSimulation(CrowdSimulationSettings settings, int seed = 23)
        {
            return new CrowdSimulation(BuildGraph(), settings, seed, _ => 0f);
        }

        private static void Step(CrowdSimulation simulation, int ticks, float progress = 0f,
            Vector2? focus = null)
        {
            var position = focus ?? new Vector2(50f, 0f);
            for (var tick = 0; tick < ticks; tick++) simulation.Step(1f / 30f, position, true, progress);
        }

        private static void FillToTarget(CrowdSimulation simulation, int target)
        {
            simulation.DesiredCount = target;
            Step(simulation, 10);
            Assert.That(simulation.ActiveCount, Is.EqualTo(target), "precondition: the budget is met");
        }

        [Test]
        public void CancelSpawnRaisesOneCancellationAndRemovesTheRequest()
        {
            var simulation = NewSimulation(Settings(1));
            var cancelled = new List<int>();
            simulation.SpawnRequestCancelled += cancelled.Add;

            Assert.That(simulation.EnqueueSpawn(41, null, null), Is.True);
            Assert.That(simulation.CancelSpawn(41), Is.True);
            Assert.That(simulation.CancelSpawn(41), Is.False);
            Assert.That(simulation.PendingSpawnCount, Is.EqualTo(0));
            Assert.That(cancelled, Is.EqualTo(new[] { 41 }));
        }

        [Test]
        public void ResetCancelsEveryPendingRequestAndStaysSilentForAnonymous()
        {
            var simulation = NewSimulation(Settings(2));
            var cancelled = new List<int>();
            simulation.SpawnRequestCancelled += cancelled.Add;

            Assert.That(simulation.EnqueueSpawn(51, null, null), Is.True);
            Assert.That(simulation.EnqueueSpawn(-1, null, null), Is.True);
            Assert.That(simulation.EnqueueSpawn(52, null, null), Is.True);

            simulation.Reset();

            Assert.That(cancelled, Is.EquivalentTo(new[] { 51, 52 }));
            Assert.That(simulation.PendingSpawnCount, Is.EqualTo(0));
        }

        [Test]
        public void AZeroTargetCancelsEveryPendingRequest()
        {
            var simulation = NewSimulation(Settings(2));
            simulation.DesiredCount = 0;
            var cancelled = new List<int>();
            simulation.SpawnRequestCancelled += cancelled.Add;

            Assert.That(simulation.EnqueueSpawn(61, null, null), Is.True);
            Assert.That(simulation.EnqueueSpawn(62, null, null), Is.True);

            Step(simulation, 1);

            Assert.That(simulation.TargetCount, Is.EqualTo(0));
            Assert.That(cancelled, Is.EquivalentTo(new[] { 61, 62 }));
            Assert.That(simulation.PendingSpawnCount, Is.EqualTo(0));
        }

        [Test]
        public void ARequestThatWaitsPastTheTimeoutIsCancelledExactlyOnce()
        {
            var settings = Settings(1);
            settings.SpawnRequestTimeoutSeconds = 0.5f;
            var simulation = NewSimulation(settings);
            FillToTarget(simulation, 1);

            var cancelled = new List<int>();
            simulation.SpawnRequestCancelled += cancelled.Add;
            Assert.That(simulation.EnqueueSpawn(71, null, null), Is.True, "the request is accepted");

            Step(simulation, 5); // 0.166 s: not yet timed out
            Assert.That(cancelled, Is.Empty);

            Step(simulation, 20); // 0.83 s total: past the 0.5 s timeout
            Assert.That(cancelled, Is.EqualTo(new[] { 71 }));
            Assert.That(simulation.PendingSpawnCount, Is.EqualTo(0));
            Assert.That(simulation.ActiveCount, Is.EqualTo(1), "the met budget is untouched");
        }

        [Test]
        public void UnknownBodyReturnsFalseAndCountsTheRejection()
        {
            var settings = Settings(1);
            settings.ResolveBodyId = bodyId => bodyId == "Civilian_A" ? 0 : -1;
            var simulation = NewSimulation(settings);

            Assert.That(simulation.EnqueueSpawn(81, "Missing_Body", null), Is.False);
            Assert.That(simulation.Rejections.UnknownBody, Is.EqualTo(1));
            Assert.That(simulation.PendingSpawnCount, Is.EqualTo(0));

            Assert.That(simulation.EnqueueSpawn(82, "Civilian_A", null), Is.True);
            Assert.That(simulation.PendingSpawnCount, Is.EqualTo(1));
        }

        [Test]
        public void AnonymousRequestsNeverRaiseCancellationForAnyCause()
        {
            var settings = Settings(1);
            settings.SpawnRequestTimeoutSeconds = 0.1f;
            var simulation = NewSimulation(settings);
            var cancelled = new List<int>();
            simulation.SpawnRequestCancelled += cancelled.Add;

            Assert.That(simulation.CancelSpawn(-1), Is.False);
            Assert.That(simulation.EnqueueSpawn(-1, null, null), Is.True);
            simulation.Reset();
            Assert.That(simulation.EnqueueSpawn(-1, null, null), Is.True);
            simulation.DesiredCount = 0;
            Step(simulation, 1);
            Assert.That(simulation.EnqueueSpawn(-1, null, null), Is.True);
            Step(simulation, 5);

            Assert.That(cancelled, Is.Empty);
            Assert.That(simulation.PendingSpawnCount, Is.EqualTo(0));
        }

        [Test]
        public void MaxCiviliansClampsToTheRuntimeRangeAndBoundsTheTarget()
        {
            var simulation = NewSimulation(Settings(24));

            simulation.MaxCivilians = 999;
            Assert.That(simulation.MaxCivilians, Is.EqualTo(64));
            simulation.MaxCivilians = -5;
            Assert.That(simulation.MaxCivilians, Is.EqualTo(0));
            simulation.MaxCivilians = 10;
            Assert.That(simulation.MaxCivilians, Is.EqualTo(10));

            simulation.DesiredCount = 999;
            Step(simulation, 1);
            Assert.That(simulation.TargetCount, Is.EqualTo(10));
        }
    }
}
