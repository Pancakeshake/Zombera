// L2 handler: pass order, interrupt rollback, fill/berm material blocking, stone tool gate.
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class WorkHandlerTests
    {
        [Test]
        public void PassOrderHolds_AndEveryUnitIsCommittedOnce()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var harness = Flat(world);
            LandscapeJob job = harness.StartJob(PitOrder(), 0f, Workers());
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);

            Assert.AreEqual(job.UnitCount, harness.Board.CommittedLayers.Count);
            var seen = new System.Collections.Generic.HashSet<int>();
            int previousLayer = 0;
            int[] perLayer = new int[job.Plan.MaxLayers];
            for (int i = 0; i < harness.Board.CommittedLayers.Count; i++)
            {
                int layer = harness.Board.CommittedLayers[i];
                Assert.GreaterOrEqual(layer, previousLayer, "commit " + i);
                previousLayer = layer;
                perLayer[layer]++;
                Assert.IsTrue(seen.Add(harness.Board.CommittedUnits[i]), "duplicate unit");
            }

            for (int layer = 0; layer < perLayer.Length; layer++)
            {
                Assert.AreEqual(4, perLayer[layer], "layer " + layer);
            }

            int layerZero = 0;
            for (int i = 0; i < harness.Board.CommittedLayers.Count; i++)
            {
                if (harness.Board.CommittedLayers[i] == 0)
                {
                    layerZero++;
                }
            }

            Assert.AreEqual(4, layerZero);
        }

        [Test]
        public void InterruptMidUnit_LeavesTheCellUntouchedAndReleasesTheClaim()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var harness = Flat(world);
            harness.StartJob(PitOrder(), 0f, new long[] { 1 });
            Assert.IsTrue(harness.Handler.TryGetWorkPoint(1, out _, out _, out _));
            int claimed = harness.Handler.GetClaimedUnit(1);
            Assert.GreaterOrEqual(claimed, 0);
            long before = world.HeightHash();
            int writes = surface.WriteCount;

            LandscapeWorkStep step = harness.Handler.Tick(1, 1f, 0.1f, 0f, 0f);
            Assert.AreEqual(LandscapeWorkStep.Continue, step);
            harness.Handler.OnInterrupted(1);
            Assert.AreEqual(before, world.HeightHash());
            Assert.AreEqual(writes, surface.WriteCount);
            Assert.AreEqual(-1, harness.Handler.GetClaimedUnit(1));
            Assert.IsTrue(harness.Handler.TryGetWorkPoint(2, out _, out _, out _));
            Assert.AreEqual(claimed, harness.Handler.GetClaimedUnit(2),
                            "a different worker must be able to claim the released unit");
            step = harness.Handler.Tick(2, 0f, 0.1f, 0f, 0f);
            Assert.AreEqual(LandscapeWorkStep.Continue, step);
            Assert.AreEqual(before, world.HeightHash());
        }

        [Test]
        public void BermWithZeroDirt_BlocksWithNoCommit_ThenProceedsWhenStocked()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var harness = Flat(world);
            harness.Material.DirtStock = 0;
            LandscapeJob job = harness.StartJob(BermOrder(10f, 10f, 1f), 0f, Workers());
            Assert.IsFalse(harness.Board.RunToCompletion(out string reason));
            Assert.AreEqual("needs-dirt", reason);
            Assert.AreEqual(0, surface.WriteCount);
            Assert.AreEqual(0, harness.Handler.UnitCommitCount);
            Assert.Greater(harness.Material.TakeAttempts.Count, 0);

            harness.Material.DirtStock = 50000;
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason2), reason2);
            float fill = job.CommittedFillM3;
            Assert.Greater(fill, 0f);
            Assert.AreEqual(fill * LandscapeConstants.DirtUnitsPerCubicMeter,
                            harness.Material.TotalTaken(), 1.5f);
            Assert.AreEqual(harness.Material.TotalTaken(), job.DirtTakenUnits);
        }

        [Test]
        public void StoneWithoutBreakTool_Blocks_WithBreakToolRunsAtNinetyMinutesPerCubicMetre()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(0, 0, 10f);
            var harness = Flat(world);
            harness.Tools.Set(1, new ToolInfo(true, 1, false, 0, 1));
            LandscapeJob job = harness.StartJob(StoneOrder(), 0f, new long[] { 1 });

            LandscapeWorkStep step = harness.Handler.Tick(1, 1000f, 0.1f, 0f, 0f);
            Assert.AreEqual(LandscapeWorkStep.BlockedNeedsBreakTool, step);
            Assert.AreEqual(0, surface.WriteCount);
            Assert.AreEqual(0, harness.Handler.UnitCommitCount);

            harness.Tools.Set(1, new ToolInfo(true, 1, true, 1, 1));
            int unit = harness.Handler.GetClaimedUnit(1);
            Assert.GreaterOrEqual(unit, 0);
            VolumeResult volume = job.Plan.MeasureUnit(unit);
            float required = WorkRates.WorkAmountGameMinutes(volume.CutM3, volume.FillM3,
                                                             LandscapeOp.Lower, 1f);
            Assert.Greater(required, 0f);
            Assert.AreEqual(LandscapeWorkStep.Continue,
                            harness.Handler.Tick(1, required * 0.49f, 0.1f, 0f, 0f));
            Assert.AreEqual(LandscapeWorkStep.Continue,
                            harness.Handler.Tick(1, required * 0.49f, 0.1f, 0f, 0f));
            LandscapeWorkStep done = harness.Handler.Tick(1, required * 0.03f, 0.1f, 0f, 0f);
            Assert.AreNotEqual(LandscapeWorkStep.Continue, done);
            Assert.AreEqual(unit, harness.Handler.LastCommittedUnit);
        }

        private static LandscapeTestHarness Flat(FakeTerrainWorld world)
        {
            var harness = new LandscapeTestHarness(world);
            for (long worker = 1; worker <= 4; worker++)
            {
                harness.Tools.Set(worker, new ToolInfo(true, 1, false, 0, 1));
            }

            return harness;
        }

        private static LandscapeOrder PitOrder()
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(504f, 504f, 10f, 10f, 0f, 0.5f),
                                      OpParams.Lower(2f));
        }

        private static LandscapeOrder BermOrder(float width, float height, float amount)
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Raise,
                                      BrushShape.Rect(500f, 500f, width, height, 0f, 0.5f),
                                      OpParams.Raise(amount));
        }

        private static LandscapeOrder StoneOrder()
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(500f, 500f, 8f, 8f, 0f, 0.5f),
                                      OpParams.Lower(0.5f), true, SurfaceFamily.Rock);
        }

        private static long[] Workers()
        {
            return new long[] { 1, 2, 3, 4 };
        }
    }
}
