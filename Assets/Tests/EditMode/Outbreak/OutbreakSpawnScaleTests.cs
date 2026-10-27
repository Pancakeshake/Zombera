// OutbreakSpawnScaleTests.cs
// EditMode matrix for the forced/catch-up spawn count ramp. No scene: the scaling rule is pure.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakSpawnScaleTests
    {
        [TestCase(1, 0.25f, 1)]
        [TestCase(2, 0.25f, 1)]
        [TestCase(4, 0.25f, 1)]
        [TestCase(5, 0.25f, 2)]
        [TestCase(3, 0.5f, 2)]
        [TestCase(4, 0.5f, 2)]
        [TestCase(8, 0.5f, 4)]
        [TestCase(7, 1f, 7)]
        [TestCase(1, 0.01f, 1)]
        [TestCase(2, 1.5f, 3)]
        public void ScaleSpawnCount_RoundsUpAndKeepsAtLeastOne(
            int requestedCount,
            float spawnRateMultiplier,
            int expectedCount)
        {
            Assert.AreEqual(expectedCount, OutbreakGate.ScaleSpawnCount(requestedCount, spawnRateMultiplier));
        }

        [TestCase(0, 1f)]
        [TestCase(-3, 1f)]
        [TestCase(4, 0f)]
        [TestCase(4, -0.5f)]
        public void ScaleSpawnCount_ReturnsZeroWhenNothingCanSpawn(int requestedCount,
            float spawnRateMultiplier)
        {
            Assert.AreEqual(0, OutbreakGate.ScaleSpawnCount(requestedCount, spawnRateMultiplier));
        }

        [Test]
        public void ScaleSpawnCount_DayTwoForcedWaveIsATrickleNotABurst()
        {
            Assert.AreEqual(2, OutbreakGate.ScaleSpawnCount(8, 0.25f));
            Assert.AreEqual(4, OutbreakGate.ScaleSpawnCount(8, 0.5f));
        }
    }
}
