using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The population spawn-placement contract: a body may end up near the requested XZ (the NavMesh
    ///     sample radius plus a margin) but never somewhere else. This is the check that catches a body
    ///     left at the pooled transform's world origin. Unity-free, so the offline gate runs it.
    /// </summary>
    [TestFixture]
    public sealed class PopulationSpawnPlacementTests
    {
        [Test]
        public void BodyAtTheWantedSpotPasses()
        {
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(100.5f, -200.25f, 100.5f, -200.25f), Is.True);
        }

        [Test]
        public void BodyEightMetersAwayPasses()
        {
            // 8 m is the radius ZombieSpawner.SpawnResolved asks PlaceUnitOnNavMesh for, so the margin
            // above it must still count as placed.
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(10f, 10f, 18f, 10f), Is.True);
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(10f, 10f, 10f, 2f), Is.True);
        }

        [Test]
        public void WorldOriginIsNotTheWantedSpot()
        {
            // The measured placement miss: a body left at (0, 0) that was requested out at a city record.
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(9750f, 8029f, 0f, 0f), Is.False,
                "a body still at the world origin is a placement miss, not a placed spawn");
        }

        [Test]
        public void LimitIsInclusive()
        {
            Assert.That(PopulationSpawnPlacement.MaxPlacementErrorMeters, Is.EqualTo(16f));
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(0f, 0f, 16f, 0f), Is.True,
                "exactly at the limit is placed");
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(0f, 0f, 16.001f, 0f), Is.False,
                "past the limit is not placed");
        }

        [Test]
        public void MeasuresHorizontalEuclideanDistance()
        {
            // The API takes only XZ, so Y cannot enter the check. Across both axes it is the Euclidean
            // distance, not the larger single-axis offset: (8,8) is 11.31 m and passes, (12,12) is 16.97 m
            // and fails even though each axis alone is within the limit.
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(0f, 0f, 8f, 8f), Is.True);
            Assert.That(PopulationSpawnPlacement.IsPlacedAt(0f, 0f, 12f, 12f), Is.False);
        }
    }
}
