// L2 effects: noise cadence + radius, vandalism one-per-commit, nav rebake cadence
// and padding, and tree removal once per touched tile per job.
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class WorkHandlerEffectsTests
    {
        [Test]
        public void FourWorkersTenSeconds_GetFourToFivePulsesEachWithToolRadii()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            harness.Tools.Set(1, ToolInfo.Hands);
            harness.Tools.Set(2, new ToolInfo(true, 0, false, 0, 1));
            harness.Tools.Set(3, new ToolInfo(true, 1, false, 0, 1));
            harness.Tools.Set(4, new ToolInfo(true, 2, false, 0, 1));
            long[] workers = { 1, 2, 3, 4 };
            harness.StartJob(BigOrder(20f), 0f, workers);
            for (int i = 0; i < workers.Length; i++)
            {
                Assert.IsTrue(harness.Handler.TryGetWorkPoint(workers[i], out _, out _, out _));
            }

            for (int tick = 0; tick < 100; tick++)
            {
                for (int i = 0; i < workers.Length; i++)
                {
                    harness.Handler.Tick(workers[i], 0.001f, 0.1f, 0f, 0f);
                }
            }

            for (int i = 0; i < workers.Length; i++)
            {
                int count = harness.Noise.CountFor(workers[i]);
                Assert.GreaterOrEqual(count, 4, "worker " + workers[i]);
                Assert.LessOrEqual(count, 5, "worker " + workers[i]);
            }

            Assert.AreEqual(6f, FirstRadius(harness.Noise, 1));
            Assert.AreEqual(12f, FirstRadius(harness.Noise, 2));
            Assert.AreEqual(12f, FirstRadius(harness.Noise, 3));
            Assert.AreEqual(12f, FirstRadius(harness.Noise, 4));
            Assert.AreEqual(25f, LandscapeWorkHandler.NoiseRadius(
                new ToolInfo(true, 1, true, 1, 1), true));
        }

        [Test]
        public void CommitsInsideAForeignLot_ReportExactlyOncePerCommit()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            harness.Foreign.SetLot(0f, 1000f, 0f, 1000f, 42L);
            harness.StartJob(BigOrder(16f), 0f, new long[] { 1, 2 });
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);

            Assert.Greater(harness.Handler.UnitCommitCount, 1);
            Assert.AreEqual(harness.Handler.UnitCommitCount, harness.Witness.Reports.Count);
            for (int i = 0; i < harness.Witness.Reports.Count; i++)
            {
                Assert.AreEqual(42L, harness.Witness.Reports[i].OwnerKey);
            }
        }

        [Test]
        public void CommitsOutsideAForeignLot_ReportNothing()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            harness.Foreign.SetLot(5000f, 6000f, 5000f, 6000f, 42L);
            harness.StartJob(BigOrder(16f), 0f, new long[] { 1, 2 });
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);
            Assert.AreEqual(0, harness.Witness.Reports.Count);
        }

        [Test]
        public void EdgeBrush_RequestsOneRebakePerTouchedTilePerPassPlusOneFinal()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, 10f);
            world.Add(1, 0, 10f);
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            LandscapeJob job = harness.StartJob(EdgeOrder(2f), 0f, new long[] { 1, 2 });
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);

            Assert.AreEqual(2 * job.Plan.MaxLayers + 2, harness.Nav.Requests.Count);
            for (int i = 0; i < harness.Nav.Requests.Count; i++)
            {
                WorldAabb request = harness.Nav.Requests[i];
                Assert.GreaterOrEqual(request.Width, 5.9f, "request " + i);
                Assert.GreaterOrEqual(request.Depth, 5.9f, "request " + i);
                Assert.GreaterOrEqual(request.MaxY - request.MinY, 2.0f, "request " + i);
            }

            Assert.LessOrEqual(harness.Nav.Requests[harness.Nav.Requests.Count - 1].MinY, 7.01f);
            Assert.LessOrEqual(harness.Nav.Requests[harness.Nav.Requests.Count - 2].MinY, 7.01f);
            Assert.GreaterOrEqual(harness.Nav.Requests[harness.Nav.Requests.Count - 1].MaxY, 10.99f);
            Assert.GreaterOrEqual(harness.Nav.Requests[harness.Nav.Requests.Count - 2].MaxY, 10.99f);
        }

        [Test]
        public void TreesAreRemovedExactlyOncePerTouchedTilePerJob()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface left = world.Add(0, 0, 10f);
            FakeTerrainSurface right = world.Add(1, 0, 10f);
            left.TreesInside = 5;
            right.TreesInside = 7;
            var harness = new LandscapeTestHarness(world);
            SetupShovels(harness);
            harness.StartJob(EdgeOrder(1f), 0f, new long[] { 1, 2 });
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);

            Assert.AreEqual(1, left.TreeRemovalCalls);
            Assert.AreEqual(1, right.TreeRemovalCalls);
            Assert.AreEqual(12, harness.Handler.TreeRemovals);
            Assert.AreEqual(12, left.TreesRemoved + right.TreesRemoved);
        }

        private static void SetupShovels(LandscapeTestHarness harness)
        {
            for (long worker = 1; worker <= 4; worker++)
            {
                harness.Tools.Set(worker, new ToolInfo(true, 1, false, 0, 1));
            }
        }

        private static float FirstRadius(RecordingNoisePort noise, long workerId)
        {
            for (int i = 0; i < noise.Pulses.Count; i++)
            {
                if (noise.Pulses[i].WorkerId == workerId)
                {
                    return noise.Pulses[i].Radius;
                }
            }

            return -1f;
        }

        private static LandscapeOrder BigOrder(float side)
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(500f, 500f, side, side, 0f, 0.5f),
                                      OpParams.Lower(1f));
        }

        private static LandscapeOrder EdgeOrder(float depth)
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(1000f, 500f, 8f, 8f, 0f, 0.5f),
                                      OpParams.Lower(depth));
        }
    }
}
