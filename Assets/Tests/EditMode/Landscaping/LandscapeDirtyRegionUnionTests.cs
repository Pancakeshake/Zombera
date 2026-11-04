// The merge contract behind the post-restore rebake: one request per tile, exact union, clamped to
// that tile's own XZ band, with the digs' own Y range preserved.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class LandscapeDirtyRegionUnionTests
    {
        [Test]
        public void TryMerge_EmptyInput_MakesNoRequest()
        {
            Assert.IsFalse(LandscapeDirtyRegionUnion.TryMerge(new List<WorldAabb>(), 0, 0, out _));
            Assert.IsFalse(LandscapeDirtyRegionUnion.TryMerge(null, 0, 0, out _));
        }

        [Test]
        public void TryMerge_ManyBoxes_ReturnsTheExactUnion()
        {
            var boxes = new List<WorldAabb>
            {
                new(10f, 100f, 20f, 30f, 110f, 40f),
                new(100f, 90f, 50f, 200f, 120f, 60f),
                new(400f, 105f, 300f, 420f, 108f, 310f),
            };

            Assert.IsTrue(LandscapeDirtyRegionUnion.TryMerge(boxes, 0, 0, out WorldAabb union));
            Assert.AreEqual(10f, union.MinX);
            Assert.AreEqual(90f, union.MinY);
            Assert.AreEqual(20f, union.MinZ);
            Assert.AreEqual(420f, union.MaxX);
            Assert.AreEqual(120f, union.MaxY);
            Assert.AreEqual(310f, union.MaxZ);
        }

        [Test]
        public void TryMerge_BoxesPastTheTileEdge_ClampToTheTileExtent()
        {
            var boxes = new List<WorldAabb>
            {
                new(-50f, 1f, -50f, 500f, 2f, 500f),
                new(900f, 1f, 900f, 1200f, 2f, 1200f),
            };

            Assert.IsTrue(LandscapeDirtyRegionUnion.TryMerge(boxes, 0, 0, out WorldAabb tileZero));
            Assert.AreEqual(0f, tileZero.MinX);
            Assert.AreEqual(0f, tileZero.MinZ);
            Assert.AreEqual(LandscapeConstants.TileSizeMeters, tileZero.MaxX);
            Assert.AreEqual(LandscapeConstants.TileSizeMeters, tileZero.MaxZ);

            // The same boxes asked for tile 1 come back inside tile 1, never in tile 0's band.
            Assert.IsTrue(LandscapeDirtyRegionUnion.TryMerge(boxes, 1, 1, out WorldAabb tileOne));
            Assert.AreEqual(LandscapeConstants.TileSizeMeters, tileOne.MinX);
            Assert.AreEqual(LandscapeConstants.TileSizeMeters, tileOne.MinZ);
            Assert.AreEqual(1200f, tileOne.MaxX);
            Assert.AreEqual(1200f, tileOne.MaxZ);
        }

        [Test]
        public void TryMerge_KeepsTheYRange()
        {
            var boxes = new List<WorldAabb>
            {
                new(10f, -3.5f, 20f, 30f, -1f, 40f),
                new(100f, 4f, 50f, 200f, 12.5f, 60f),
            };

            Assert.IsTrue(LandscapeDirtyRegionUnion.TryMerge(boxes, 0, 0, out WorldAabb union));
            Assert.AreEqual(-3.5f, union.MinY);
            Assert.AreEqual(12.5f, union.MaxY);
        }

        [Test]
        public void TryMerge_BoxesOutsideTheTile_MakeNoRequest()
        {
            var boxes = new List<WorldAabb> { new(10f, 0f, 10f, 20f, 1f, 20f) };
            Assert.IsFalse(LandscapeDirtyRegionUnion.TryMerge(boxes, 1, 1, out _));
        }
    }
}
