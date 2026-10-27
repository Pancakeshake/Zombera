// OutbreakRegionTargetTests.cs
// EditMode matrix for the region zombie ramp target. No scene: the rule is pure (population x multiplier,
// rounded up), so these cases run in the offline harness as well as the Unity Test Runner.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakRegionTargetTests
    {
        [TestCase(20, 0.25f, 5)]
        [TestCase(20, 0.5f, 10)]
        [TestCase(20, 1f, 20)]
        [TestCase(7, 0.25f, 2)]
        [TestCase(3, 0.75f, 3)]
        [TestCase(35, 0.5f, 18)]
        [TestCase(1, 0.01f, 1)]
        public void ResolveRegionZombieTarget_RoundsPopulationUpByTheRamp(
            int population,
            float spawnRateMultiplier,
            int expectedTarget)
        {
            Assert.AreEqual(expectedTarget,
                OutbreakGate.ResolveRegionZombieTarget(population, spawnRateMultiplier));
        }

        [TestCase(0, 1f)]
        [TestCase(-4, 1f)]
        [TestCase(10, 0f)]
        [TestCase(10, -0.5f)]
        [TestCase(10, float.NaN)]
        public void ResolveRegionZombieTarget_ReturnsZeroWhenNothingCanSpawn(int population,
            float spawnRateMultiplier)
        {
            Assert.AreEqual(0, OutbreakGate.ResolveRegionZombieTarget(population, spawnRateMultiplier));
        }

        [Test]
        public void ResolveRegionZombieTarget_ClimbsWithTheDailyRamp_AndNeverExceedsThePopulation()
        {
            const int population = 20;

            // Default rules: start day 2, four-day ramp. Day 1 is still gated (0), day 2 opens at 0.25x.
            Assert.AreEqual(0, OutbreakGate.ResolveRegionZombieTarget(population,
                OutbreakGate.ResolveSpawnRateMultiplier(1, 2, 4f)));
            Assert.AreEqual(5, OutbreakGate.ResolveRegionZombieTarget(population,
                OutbreakGate.ResolveSpawnRateMultiplier(2, 2, 4f)));
            Assert.AreEqual(10, OutbreakGate.ResolveRegionZombieTarget(population,
                OutbreakGate.ResolveSpawnRateMultiplier(3, 2, 4f)));
            Assert.AreEqual(20, OutbreakGate.ResolveRegionZombieTarget(population,
                OutbreakGate.ResolveSpawnRateMultiplier(5, 2, 4f)));

            var previous = -1;

            for (var day = 1; day <= 10; day++)
            {
                var multiplier = OutbreakGate.ResolveSpawnRateMultiplier(day, 2, 4f);
                var target = OutbreakGate.ResolveRegionZombieTarget(population, multiplier);

                Assert.GreaterOrEqual(target, previous, "target fell on day " + day);
                Assert.LessOrEqual(target, population, "target exceeded population on day " + day);
                previous = target;
            }
        }
    }
}
