// World lattice: shared edge ownership, ocean ring, tile spans, metres conversion.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class WorldSampleGridTests
    {
        [Test]
        public void SharedEdgeWorldIndex_MapsToBothTiles()
        {
            WorldSampleGrid.WorldToTile(512, out int tile, out int local);
            Assert.AreEqual(1, tile);
            Assert.AreEqual(0, local);
            Assert.IsTrue(WorldSampleGrid.TryGetSecondaryOwner(512, out int prevTile, out int prevLocal));
            Assert.AreEqual(0, prevTile);
            Assert.AreEqual(512, prevLocal);
            Assert.AreEqual(2, WorldSampleGrid.GetOwnerCount(512));

            WorldSampleGrid.WorldToTile(513, out tile, out local);
            Assert.AreEqual(1, tile);
            Assert.AreEqual(1, local);
            Assert.IsFalse(WorldSampleGrid.TryGetSecondaryOwner(513, out _, out _));

            WorldSampleGrid.WorldToTile(0, out tile, out local);
            Assert.AreEqual(0, tile);
            Assert.AreEqual(0, local);
            Assert.IsFalse(WorldSampleGrid.TryGetSecondaryOwner(0, out _, out _));
        }

        [Test]
        public void OceanRing_IsOnlyTheOuterBand()
        {
            Assert.IsTrue(WorldSampleGrid.IsOceanRing(0, 5));
            Assert.IsTrue(WorldSampleGrid.IsOceanRing(11, 5));
            Assert.IsTrue(WorldSampleGrid.IsOceanRing(5, 0));
            Assert.IsTrue(WorldSampleGrid.IsOceanRing(5, 11));
            for (int z = 1; z <= 10; z++)
            {
                for (int x = 1; x <= 10; x++)
                {
                    Assert.IsFalse(WorldSampleGrid.IsOceanRing(x, z), "core tile " + x + "," + z);
                }
            }
        }

        [Test]
        public void TileSpan_CrossingX512_ReturnsTwoTilesWithMatchingEdgeColumns()
        {
            TileSpan span = WorldSampleGrid.GetTileSpan(510, 100, 5, 3);
            Assert.AreEqual(2, span.Count);

            TileLocalRect left = span[0];
            TileLocalRect right = span[1];
            Assert.AreEqual(0, left.TileX);
            Assert.AreEqual(1, right.TileX);
            Assert.AreEqual(510, left.LocalX);
            Assert.AreEqual(512, left.LocalEndX);
            Assert.AreEqual(0, right.LocalX);
            Assert.AreEqual(2, right.LocalEndX);
            Assert.AreEqual(3, left.Width);
            Assert.AreEqual(3, right.Width);
            Assert.AreEqual(3, left.Height);
            Assert.AreEqual(3, right.Height);

            int leftEdgeWorld = left.TileX * LandscapeConstants.CellsPerTileEdge + left.LocalEndX;
            int rightEdgeWorld = right.TileX * LandscapeConstants.CellsPerTileEdge + right.LocalX;
            Assert.AreEqual(512, leftEdgeWorld);
            Assert.AreEqual(512, rightEdgeWorld);

            int enumerated = 0;
            foreach (TileLocalRect rect in span)
            {
                Assert.AreEqual(3, rect.Height);
                enumerated++;
            }

            Assert.AreEqual(2, enumerated);
        }

        [Test]
        public void TileSpan_StartingOnSharedEdge_StillTouchesBothTiles()
        {
            TileSpan span = WorldSampleGrid.GetTileSpan(512, 0, 4, 2);
            Assert.AreEqual(2, span.Count);
            TileLocalRect left = span[0];
            Assert.AreEqual(0, left.TileX);
            Assert.AreEqual(512, left.LocalX);
            Assert.AreEqual(512, left.LocalEndX);
        }

        [Test]
        public void TileSpan_InsideOneTile_ReturnsOneTile()
        {
            TileSpan span = WorldSampleGrid.GetTileSpan(100, 200, 8, 4);
            Assert.AreEqual(1, span.Count);
            Assert.AreEqual(0, span[0].TileX);
            Assert.AreEqual(8, span[0].Width);
            Assert.AreEqual(4, span[0].Height);
        }

        [Test]
        public void MetresAndSamples_RoundTrip()
        {
            Assert.AreEqual(10, WorldSampleGrid.SampleFromMetres(10f * LandscapeConstants.SamplePitch));
            Assert.AreEqual(10, WorldSampleGrid.NearestSampleFromMetres(10.4f * LandscapeConstants.SamplePitch));
            Assert.AreEqual(11, WorldSampleGrid.NearestSampleFromMetres(10.6f * LandscapeConstants.SamplePitch));
            Assert.AreEqual(10f * LandscapeConstants.SamplePitch,
                            WorldSampleGrid.MetresFromSample(10), 1e-5f);
        }
    }
}
