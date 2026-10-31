// StraySpawnRules: determinism, density, load-order independence and tile bounds.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class StraySpawnRulesTests
    {
        private const int GridSide = 100;
        private const float TileSize = 1000f;
        private const float ExpectedPerGrid = (GridSide * GridSide) / 40f;

        [Test]
        public void SameSeedAndTile_AlwaysGiveTheSameAnswer()
        {
            var first = new StrayCandidate[StraySpawnRules.MaxPerTile];
            var second = new StrayCandidate[StraySpawnRules.MaxPerTile];

            for (var z = -4; z <= 4; z++)
            {
                for (var x = -4; x <= 4; x++)
                {
                    var count = StraySpawnRules.CountForTile(42, x, z);
                    var written = StraySpawnRules.GetCandidates(42, x, z, 0f, 0f, TileSize, first);
                    var again = StraySpawnRules.GetCandidates(42, x, z, 0f, 0f, TileSize, second);

                    Assert.That(written, Is.EqualTo(count));
                    Assert.That(again, Is.EqualTo(count));
                    for (var i = 0; i < count; i++)
                    {
                        Assert.That(first[i].X, Is.EqualTo(second[i].X));
                        Assert.That(first[i].Z, Is.EqualTo(second[i].Z));
                    }
                }
            }
        }

        [Test]
        public void SameSeedAndTile_GiveIdenticalPositions()
        {
            var first = new StrayCandidate[StraySpawnRules.MaxPerTile];
            var second = new StrayCandidate[StraySpawnRules.MaxPerTile];
            var foundGroup = false;

            for (var z = 0; z < GridSide && !foundGroup; z++)
            {
                for (var x = 0; x < GridSide && !foundGroup; x++)
                {
                    var count = StraySpawnRules.GetCandidates(7, x, z, 120f, -80f, TileSize, first);
                    var again = StraySpawnRules.GetCandidates(7, x, z, 120f, -80f, TileSize, second);
                    if (count == 0) continue;

                    Assert.That(again, Is.EqualTo(count));
                    for (var i = 0; i < count; i++)
                    {
                        Assert.That(first[i].Index, Is.EqualTo(i));
                        Assert.That(first[i].X, Is.EqualTo(second[i].X));
                        Assert.That(first[i].Z, Is.EqualTo(second[i].Z));
                    }

                    foundGroup = count == 2;
                }
            }

            Assert.That(foundGroup, Is.True, "the scan should reach at least one pair");
        }

        [Test]
        public void DensityOverTenThousandTiles_StaysNearOnePerForty()
        {
            foreach (var seed in new[] { 1, 2, 3, 7, 42 })
            {
                var total = 0;
                for (var z = 0; z < GridSide; z++)
                {
                    for (var x = 0; x < GridSide; x++) total += StraySpawnRules.CountForTile(seed, x, z);
                }

                Assert.That(total, Is.InRange((int)(ExpectedPerGrid * 0.8f), (int)(ExpectedPerGrid * 1.2f)),
                    "seed " + seed + " total " + total);
            }
        }

        [Test]
        public void TileLoadOrder_DoesNotChangeAnyAnswer()
        {
            var sequential = new List<int>(GridSide * GridSide);
            var shuffled = new List<int>(GridSide * GridSide);

            for (var z = 0; z < GridSide; z++)
            {
                for (var x = 0; x < GridSide; x++) sequential.Add(StraySpawnRules.CountForTile(3, x, z));
            }

            // A fixed interleaving: columns bottom-up then top-down, which is still every tile exactly once.
            for (var x = 0; x < GridSide; x++)
            {
                for (var z = 0; z < GridSide; z++) shuffled.Add(StraySpawnRules.CountForTile(3, x, z));
            }

            for (var x = 0; x < GridSide; x++)
            {
                for (var z = 0; z < GridSide; z++)
                {
                    var sequentialIndex = (z * GridSide) + x;
                    var shuffledIndex = (x * GridSide) + z;
                    Assert.That(shuffled[shuffledIndex], Is.EqualTo(sequential[sequentialIndex]));
                }
            }
        }

        [Test]
        public void Candidates_StayInsideTheTileWithAMargin()
        {
            var buffer = new StrayCandidate[StraySpawnRules.MaxPerTile];
            const float originX = -250f;
            const float originZ = 500f;
            var found = false;

            for (var z = 0; z < 20; z++)
            {
                for (var x = 0; x < 20; x++)
                {
                    var count = StraySpawnRules.GetCandidates(1, x, z, originX, originZ, TileSize, buffer);
                    if (count == 0) continue;

                    found = true;
                    for (var i = 0; i < count; i++)
                    {
                        Assert.That(buffer[i].X, Is.InRange(
                            originX + StraySpawnRules.EdgeMarginMeters,
                            originX + TileSize - StraySpawnRules.EdgeMarginMeters));
                        Assert.That(buffer[i].Z, Is.InRange(
                            originZ + StraySpawnRules.EdgeMarginMeters,
                            originZ + TileSize - StraySpawnRules.EdgeMarginMeters));
                        Assert.That(buffer[i].Index, Is.EqualTo(i));
                    }
                }
            }

            Assert.That(found, Is.True, "the scan should reach at least one candidate");
        }

        [Test]
        public void Counts_AreNeverOutsideZeroToTwo()
        {
            for (var seed = -2; seed <= 2; seed++)
            {
                for (var z = 0; z < 200; z++)
                {
                    for (var x = 0; x < 200; x++)
                    {
                        Assert.That(StraySpawnRules.CountForTile(seed, x, z),
                            Is.InRange(0, StraySpawnRules.MaxPerTile));
                    }
                }
            }
        }

        [Test]
        public void BuildId_IsStableAndNamespaced()
        {
            Assert.That(StraySpawnRules.BuildId(12, -3, 1), Is.EqualTo("horse-stray-12--3-1"));
            Assert.That(StraySpawnRules.BuildId(12, -3, 1), Is.EqualTo(StraySpawnRules.BuildId(12, -3, 1)));
        }

        [Test]
        public void EmptyBuffer_WritesNothing()
        {
            Assert.That(StraySpawnRules.GetCandidates(42, 0, 0, 0f, 0f, TileSize, null), Is.EqualTo(0));
            Assert.That(StraySpawnRules.GetCandidates(42, 0, 0, 0f, 0f, TileSize, new StrayCandidate[0]),
                Is.EqualTo(0));
        }
    }
}
