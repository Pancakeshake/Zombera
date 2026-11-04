// The streaming NavMesh hands us a tile rect; the registry keys by our integer tile.
// These pin the floor(x / 1000) rule and the centre-not-corner choice that makes a
// padded rect resolve to the tile it belongs to.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class LandscapeTileMappingTests
    {
        [Test]
        public void FromRect_UsesCentre_NotCorner()
        {
            LandscapeTileMapping.FromRect(0f, 0f, 1000f, 1000f, out int tileX, out int tileZ);
            Assert.AreEqual(0, tileX);
            Assert.AreEqual(0, tileZ);

            LandscapeTileMapping.FromRect(1000f, 2000f, 1000f, 1000f, out tileX, out tileZ);
            Assert.AreEqual(1, tileX);
            Assert.AreEqual(2, tileZ);
        }

        [Test]
        public void FromRect_SymmetricPadding_KeepsTheTile()
        {
            // Centre = 500 / 2500: a corner-based rule would read the padded edge instead.
            LandscapeTileMapping.FromRect(-2f, 1998f, 1004f, 1004f, out int tileX, out int tileZ);
            Assert.AreEqual(0, tileX);
            Assert.AreEqual(2, tileZ);
        }

        [Test]
        public void TileFromMetres_FloorsNegativeCoordinates()
        {
            Assert.AreEqual(-1, LandscapeTileMapping.TileFromMetres(-0.001f));
            Assert.AreEqual(-1, LandscapeTileMapping.TileFromMetres(-500f));
            Assert.AreEqual(-1, LandscapeTileMapping.TileFromMetres(-1000f));
            Assert.AreEqual(-2, LandscapeTileMapping.TileFromMetres(-1000.5f));
            Assert.AreEqual(-2, LandscapeTileMapping.TileFromMetres(-2000f));
        }

        [Test]
        public void TileFromMetres_SharedEdge_BelongsToTheUpperTile()
        {
            Assert.AreEqual(0, LandscapeTileMapping.TileFromMetres(999.999f));
            Assert.AreEqual(1, LandscapeTileMapping.TileFromMetres(1000f));
            Assert.AreEqual(1, LandscapeTileMapping.TileFromMetres(1999.999f));
            Assert.AreEqual(2, LandscapeTileMapping.TileFromMetres(2000f));
        }

        [Test]
        public void TileFromMetres_NonFinite_ReturnsZero()
        {
            Assert.AreEqual(0, LandscapeTileMapping.TileFromMetres(float.NaN));
            Assert.AreEqual(0, LandscapeTileMapping.TileFromMetres(float.PositiveInfinity));
            Assert.AreEqual(0, LandscapeTileMapping.TileFromMetres(float.NegativeInfinity));
        }
    }
}
