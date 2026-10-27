// OutbreakSpawnBudgetTests.cs
// EditMode matrix for the pure token-bucket rules behind the global spawn budget. No scene, no Time.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakSpawnBudgetTests
    {
        private float _savedTrickle;
        private float _savedFull;
        private int _savedCapacity;
        private int _savedBatch;

        [SetUp]
        public void SetUp()
        {
            _savedTrickle = OutbreakGate.TrickleSpawnRate;
            _savedFull = OutbreakGate.FullSpawnRate;
            _savedCapacity = OutbreakGate.SpawnBudgetCapacity;
            _savedBatch = OutbreakGate.MinimumSpawnBatch;

            OutbreakGate.ConfigureSpawnBudget(
                OutbreakGate.DefaultTrickleSpawnRate,
                OutbreakGate.DefaultFullSpawnRate,
                OutbreakGate.DefaultSpawnBudgetCapacity);
            OutbreakGate.MinimumSpawnBatch = OutbreakGate.DefaultMinimumSpawnBatch;
        }

        [TearDown]
        public void TearDown()
        {
            OutbreakGate.ConfigureSpawnBudget(_savedTrickle, _savedFull, _savedCapacity);
            OutbreakGate.MinimumSpawnBatch = _savedBatch;
        }

        [Test]
        public void Refill_AccumulatesAtTheRateForElapsedTime()
        {
            Assert.AreEqual(1f, OutbreakGate.ResolveAvailableTokens(0f, 20f, 0f, 0.05f, 3f), 0.0001f);
            Assert.AreEqual(2.5f, OutbreakGate.ResolveAvailableTokens(1.5f, 20f, 0f, 0.05f, 3f), 0.0001f);
        }

        [Test]
        public void Capacity_CapsIdleTime_SoNoBurstIsBanked()
        {
            Assert.AreEqual(3f, OutbreakGate.ResolveAvailableTokens(0f, 600f, 0f, 0.05f, 3f), 0.0001f);
            Assert.AreEqual(3f, OutbreakGate.ResolveAvailableTokens(3f, 900f, 800f, 1.5f, 3f), 0.0001f);
        }

        [Test]
        public void Refill_NeverGoesBackwards_WhenTimeStalls()
        {
            Assert.AreEqual(1.2f, OutbreakGate.ResolveAvailableTokens(1.2f, 10f, 12f, 1.5f, 3f), 0.0001f);
        }

        [Test]
        public void ClosedGate_RefillsAtZero()
        {
            Assert.AreEqual(0f, OutbreakGate.ResolveSpawnRefillRate(false, 1f, 0.05f, 1.5f), 0.0001f);
            Assert.AreEqual(0.05f, OutbreakGate.ResolveSpawnRefillRate(true, 0f, 0.05f, 1.5f), 0.0001f);
            Assert.AreEqual(0.75f, OutbreakGate.ResolveSpawnRefillRate(true, 0.5f, 0.05f, 1.5f), 0.0001f);
            Assert.AreEqual(1.5f, OutbreakGate.ResolveSpawnRefillRate(true, 1f, 0.05f, 1.5f), 0.0001f);
        }

        [Test]
        public void Grant_IsNeverMoreThanRequested_AndWholeZombiesOnly()
        {
            Assert.AreEqual(2, OutbreakGate.ResolveBudgetGrant(2.9f, 8));
            Assert.AreEqual(0, OutbreakGate.ResolveBudgetGrant(0.99f, 8));
            Assert.AreEqual(2, OutbreakGate.ResolveBudgetGrant(3.5f, 2));
            Assert.AreEqual(0, OutbreakGate.ResolveBudgetGrant(3f, 0));
            Assert.AreEqual(0, OutbreakGate.ResolveBudgetGrant(float.NaN, 4));
        }

        [Test]
        public void OpeningTrickle_GrantsOnlyAHandful()
        {
            var tokens = 0f;
            var now = 0f;
            var granted = 0;

            for (var second = 1; second <= 60; second++)
            {
                var next = OutbreakGate.ResolveAvailableTokens(tokens, second, now, 0.05f, 3f);
                var batch = OutbreakGate.ResolveBudgetGrant(next, 4);

                tokens = next - batch;
                now = second;
                granted += batch;
            }

            Assert.LessOrEqual(granted, 5);
            Assert.AreEqual(3, granted);
        }

        [Test]
        public void Settings_SanitiseToSaneDefaults()
        {
            OutbreakGate.TrickleSpawnRate = float.NaN;
            OutbreakGate.FullSpawnRate = -2f;
            OutbreakGate.SpawnBudgetCapacity = 0;
            OutbreakGate.MinimumSpawnBatch = 0;

            Assert.AreEqual(OutbreakGate.DefaultTrickleSpawnRate, OutbreakGate.TrickleSpawnRate, 0.0001f);
            Assert.AreEqual(OutbreakGate.DefaultFullSpawnRate, OutbreakGate.FullSpawnRate, 0.0001f);
            Assert.AreEqual(1, OutbreakGate.SpawnBudgetCapacity);
            Assert.AreEqual(1, OutbreakGate.MinimumSpawnBatch);
        }
    }
}
