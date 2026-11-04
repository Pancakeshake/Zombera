// L2 seam + reapply: shared edge columns identical, baseline+delta applied once,
// re-activation never double-applies, fingerprint mismatch is flagged but final.
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class L2TerrainTests
    {
        [Test]
        public void BrushCentredOnATileEdge_WritesBothTilesAndIdenticalEdgeColumns()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface left = world.Add(0, 0, 10f);
            FakeTerrainSurface right = world.Add(1, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            harness.Tools.Set(1, Shovel());
            harness.Tools.Set(2, Shovel());
            var order = new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                           BrushShape.Rect(1000f, 500f, 8f, 8f, 0f, 0.5f),
                                           OpParams.Lower(1f));
            harness.StartJob(order, 0f, new long[] { 1, 2 });
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);

            Assert.Greater(left.WriteCount, 0);
            Assert.Greater(right.WriteCount, 0);
            for (int z = 0; z < LandscapeConstants.SamplesPerTile; z++)
            {
                Assert.AreEqual(left.Get(512, z), right.Get(0, z), "edge row " + z);
            }
        }

        [Test]
        public void RecordThenApply_WritesBaselinePlusDeltaOnce()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var registry = new LandscapeTileRegistry(world, 7);
            registry.OnTileApplied(0, 0, "fp", surface);
            var delta = new float[] { -1.5f, -1.5f, -1.5f, -1.5f };
            registry.RecordCommit(0, 0, 10, 10, 2, 2, delta);
            registry.OnBeforeTileReset(0, 0);
            Assert.IsFalse(registry.IsTileContentFinal(0, 0));

            registry.OnTileApplied(0, 0, "fp", surface);
            Assert.AreEqual(8.5f, surface.Get(10, 10), 0.0005f);
            Assert.AreEqual(8.5f, surface.Get(11, 11), 0.0005f);
            Assert.IsTrue(registry.IsTileContentFinal(0, 0));

            int writes = surface.WriteCount;
            registry.OnTileApplied(0, 0, "fp", surface);
            Assert.AreEqual(writes, surface.WriteCount, "re-activation must not double-apply");
            Assert.AreEqual(8.5f, surface.Get(10, 10), 0.0005f);
        }

        [Test]
        public void BeforeResetThenApplyOnAFreshBaseline_ReappliesOnce()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var registry = new LandscapeTileRegistry(world, 7);
            registry.OnTileApplied(0, 0, "fp", surface);
            registry.RecordCommit(0, 0, 10, 10, 2, 2, new float[] { -1.5f, -1.5f, -1.5f, -1.5f });
            registry.OnBeforeTileReset(0, 0);

            var fresh = new FakeTerrainSurface(0, 0);
            fresh.Fill(10f);
            registry.OnTileApplied(0, 0, "fp", fresh);
            Assert.AreEqual(8.5f, fresh.Get(10, 10), 0.0005f);
            int writes = fresh.WriteCount;
            registry.OnTileApplied(0, 0, "fp", fresh);
            Assert.AreEqual(writes, fresh.WriteCount);
        }

        [Test]
        public void FingerprintMismatch_IsNotAppliedFinalAndFlagged()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var registry = new LandscapeTileRegistry(world, 7);
            registry.OnTileApplied(0, 0, "fp-A", surface);
            registry.RecordCommit(0, 0, 10, 10, 2, 2, new float[] { -1.5f, -1.5f, -1.5f, -1.5f });
            registry.OnBeforeTileReset(0, 0);
            registry.OnTileApplied(0, 0, "fp-B", surface);

            Assert.IsTrue(registry.IsFingerprintMismatch(0, 0));
            Assert.IsTrue(registry.IsTileContentFinal(0, 0));
            Assert.AreEqual(10f, surface.Get(10, 10));
            Assert.AreEqual(0, surface.WriteCount);
        }

        [Test]
        public void CopyDirtyRegions_ReturnsChunkAabbWithYRange()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var registry = new LandscapeTileRegistry(world, 7);
            registry.OnTileApplied(0, 0, "fp", surface);
            registry.RecordCommit(0, 0, 10, 10, 2, 2, new float[] { -1.5f, -1.5f, -1.5f, -1.5f });
            registry.OnBeforeTileReset(0, 0);
            registry.OnTileApplied(0, 0, "fp", surface);
            var regions = new System.Collections.Generic.List<WorldAabb>();
            registry.CopyDirtyRegions(0, 0, regions);
            Assert.AreEqual(1, regions.Count);
            Assert.LessOrEqual(regions[0].MinY, 8.5f - 1f + 0.0001f);
            Assert.GreaterOrEqual(regions[0].MaxY, 10f + 1f - 0.0001f);
            Assert.Greater(regions[0].Width, 0f);
            Assert.Greater(regions[0].Depth, 0f);
        }

        private static ToolInfo Shovel()
        {
            return new ToolInfo(true, 1, false, 0, 1);
        }
    }
}
