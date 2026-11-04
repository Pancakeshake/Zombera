// L2k: the whole game-code height path at the live terrain base Y = -200.
// The in-memory surface stores WORLD metres, exactly like TerrainTileSurface.ReadHeights
// (baseY + normalised * size.y), so these tests run the REAL LandscapeWorkHandler and see
// whether a non-zero base leaks in as a relative height anywhere.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class BaseYPathTests
    {
        private const float BaseY = -200f;
        private const float Centre = 504f;

        [Test]
        public void WorkPointsAndRebakeBounds_AtMinus200_AreWorldMetresAndContainTheGround()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, BaseY);
            var harness = Harness(world);
            harness.StartJob(PitOrder(), 0f, Workers());

            Assert.IsTrue(harness.Handler.TryGetWorkPoint(1, out float x, out float z, out float radius));
            Assert.AreEqual(4f, radius);
            Assert.AreEqual(Centre, x, 8f, "work points are world metres, not tile-local");
            Assert.AreEqual(Centre, z, 8f, "work points are world metres, not tile-local");

            // EmitNoise samples the ground through LandscapeSurfaceIO.TrySampleHeight: its Y is the world
            // ground the game code uses. terrain-relative would be 0 here and is the r3 bug.
            harness.Handler.Tick(1, 0f, 0.1f, 0f, 0f);
            Assert.AreEqual(1, harness.Noise.Pulses.Count);
            Assert.AreEqual(x, harness.Noise.Pulses[0].X, 0.0001f);
            Assert.AreEqual(BaseY, harness.Noise.Pulses[0].Y, 0.0001f,
                "sampled ground must include the terrain base Y");

            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);
            Assert.Greater(harness.Nav.Requests.Count, 0);
            for (int i = 0; i < harness.Nav.Requests.Count; i++)
            {
                WorldAabb bounds = harness.Nav.Requests[i];
                // A request built from terrain-relative heights would be about -3..1; a world request at this
                // base lives around -203..-199. The range check is what catches a dropped base.
                Assert.GreaterOrEqual(bounds.MinY, BaseY - 4f, "rebake minY " + i);
                Assert.LessOrEqual(bounds.MaxY, BaseY + 2f, "rebake maxY " + i);
                Assert.LessOrEqual(bounds.MinX, Centre, "rebake minX " + i);
                Assert.GreaterOrEqual(bounds.MaxX, Centre, "rebake maxX " + i);
                Assert.LessOrEqual(bounds.MinZ, Centre, "rebake minZ " + i);
                Assert.GreaterOrEqual(bounds.MaxZ, Centre, "rebake maxZ " + i);
            }

            // The first pass still contains the un-dug ground; the final rebake contains the 2 m pit floor.
            WorldAabb firstPass = harness.Nav.Requests[0];
            Assert.LessOrEqual(firstPass.MinY, BaseY);
            Assert.GreaterOrEqual(firstPass.MaxY, BaseY);
            WorldAabb finalRebake = harness.Nav.Requests[harness.Nav.Requests.Count - 1];
            Assert.LessOrEqual(finalRebake.MinY, BaseY - 2f);
            Assert.GreaterOrEqual(finalRebake.MaxY, BaseY - 2f);
        }

        [Test]
        public void DigDelta_IsTheSameAtBaseZeroAndBaseMinus200()
        {
            var world0 = new FakeTerrainWorld();
            world0.Add(0, 0, 0f);
            var run0 = Harness(world0);
            LandscapeJob job0 = run0.StartJob(PitOrder(), 0f, Workers());
            Assert.IsTrue(run0.Board.RunToCompletion(out string reason0), reason0);

            var world200 = new FakeTerrainWorld();
            world200.Add(0, 0, BaseY);
            var run200 = Harness(world200);
            LandscapeJob job200 = run200.StartJob(PitOrder(), 0f, Workers());
            Assert.IsTrue(run200.Board.RunToCompletion(out string reason200), reason200);

            Assert.AreEqual(job0.UnitCount, job200.UnitCount);
            TileDeltaStore store0 = run0.Registry.GetStore(0, 0);
            TileDeltaStore store200 = run200.Registry.GetStore(0, 0);
            Assert.IsNotNull(store0);
            Assert.IsNotNull(store200);
            Assert.AreEqual(store0.Encode(), store200.Encode(), "a dig's stored delta changed with the base");

            int x0 = WorldSampleGrid.SampleFromMetres(Centre - 12f);
            int z0 = WorldSampleGrid.SampleFromMetres(Centre - 12f);
            int span = WorldSampleGrid.SampleFromMetres(Centre + 12f) - x0 + 1;
            for (int z = 0; z < span; z++)
            {
                for (int x = 0; x < span; x++)
                {
                    int wx = x0 + x;
                    int wz = z0 + z;
                    float expected = world0.HeightAtSample(wx, wz) + BaseY;
                    Assert.AreEqual(expected, world200.HeightAtSample(wx, wz), 0.0005f,
                        "height at " + wx + "," + wz);
                }
            }
        }

        [Test]
        public void FlattenToAbsoluteWorldTarget_LandsAtThatWorldHeightAtBaseMinus200()
        {
            var world = new FakeTerrainWorld();
            world.Add(0, 0, BaseY);
            // Skill eased 1 caps the deterministic precision noise at 0.02 m; the target itself is exact.
            var harness = Harness(world, 1f);
            harness.Material.DirtStock = 1000000;
            var order = new LandscapeOrder(0, 0, LandscapeOp.Flatten,
                                           BrushShape.Rect(Centre, Centre, 12f, 12f, 0f, 0.5f),
                                           OpParams.Flatten(-199.5f));
            harness.StartJob(order, 0f, Workers());
            Assert.IsTrue(harness.Board.RunToCompletion(out string reason), reason);

            int sampleX = WorldSampleGrid.NearestSampleFromMetres(Centre);
            int sampleZ = WorldSampleGrid.NearestSampleFromMetres(Centre);
            float final = world.HeightAtSample(sampleX, sampleZ);

            // Absolute world target: -199.5, not 0.5 (relative) and not -399.5 (base subtracted twice).
            Assert.AreEqual(-199.5f, final, 0.025f,
                "flatten must land at the absolute world target, not at a base-shifted height");
            Assert.AreEqual(0.5f, final - BaseY, 0.025f);
        }

        [Test]
        public void SaveReloadReapply_AtMinus200_ReproducesTheDugWorld()
        {
            var sourceWorld = new FakeTerrainWorld();
            sourceWorld.Add(0, 0, BaseY);
            var source = Harness(sourceWorld);
            LandscapeJob sourceJob = source.StartJob(PitOrder(), 0f, Workers());
            Assert.IsTrue(source.Board.RunToCompletion(out string reason), reason);
            float[] expected = Snapshot(sourceWorld);

            var saveWorld = new FakeTerrainWorld();
            saveWorld.Add(0, 0, BaseY);
            var saveRun = Harness(saveWorld);
            saveRun.StartJob(PitOrder(), 0f, Workers());
            Assert.IsTrue(saveRun.Board.RunUntilDone(8, out string reason2), reason2);
            saveRun.Board.InterruptAll();
            saveRun.PumpUntilEmpty();

            var records = new List<LandscapeTileRecord>();
            saveRun.Registry.CopyRecords(records);
            Assert.AreEqual(1, records.Count);
            var save = new LandscapeSaveData();
            save.tiles.AddRange(records);
            save.jobs.Add(saveRun.Handler.Capture());
            save.xpLedger = saveRun.Ledger.Capture();
            LandscapeSaveData clone = save.Copy();
            float[] atSave = Snapshot(saveWorld);

            var reloadWorld = new FakeTerrainWorld();
            reloadWorld.Add(0, 0, BaseY);
            var reload = Harness(reloadWorld);
            for (int i = 0; i < clone.tiles.Count; i++)
            {
                reload.Registry.LoadRecord(clone.tiles[i]);
            }

            reload.ApplyTile(0, 0, "fp");
            Assert.AreEqual(LandscapeTileContentState.Applied, reload.Registry.GetState(0, 0));
            AssertMillimetreEqual(atSave, Snapshot(reloadWorld), "reapplied surface");

            int pitX = WorldSampleGrid.NearestSampleFromMetres(Centre);
            int pitZ = WorldSampleGrid.NearestSampleFromMetres(Centre);
            float pit = reloadWorld.HeightAtSample(pitX, pitZ);
            Assert.Less(pit, BaseY - 0.5f, "the reapply must write the world-space pit, not a relative one");

            LandscapeJob resumed = reload.RestoreJob(clone.jobs[0], Workers());
            Assert.AreEqual(saveRun.Handler.DoneCount, resumed.Plan.DoneCount);
            Assert.IsTrue(reload.Board.RunToCompletion(out string reason3), reason3);
            Assert.AreEqual(sourceJob.UnitCount, resumed.Plan.DoneCount);
            Assert.AreEqual(sourceJob.UnitCount - saveRun.Handler.DoneCount, reload.Handler.UnitCommitCount,
                "no unit may be committed twice after a reload");
            AssertMillimetreEqual(expected, Snapshot(reloadWorld), "resumed surface");
            Assert.AreEqual(BaseY - 2f, reloadWorld.HeightAtSample(pitX, pitZ), 0.001f,
                "the resumed pit floor must stay at world Y -202");
        }

        private static LandscapeTestHarness Harness(FakeTerrainWorld world, float eased = 0f)
        {
            var harness = new LandscapeTestHarness(world);
            for (long worker = 1; worker <= 4; worker++)
            {
                harness.Tools.Set(worker, new ToolInfo(true, 1, false, 0, 1));
                harness.Skill.Set(worker, eased);
            }

            return harness;
        }

        private static LandscapeOrder PitOrder()
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(Centre, Centre, 10f, 10f, 0f, 0.5f),
                                      OpParams.Lower(2f));
        }

        private static long[] Workers()
        {
            return new long[] { 1, 2, 3, 4 };
        }

        private static float[] Snapshot(FakeTerrainWorld world)
        {
            FakeTerrainSurface surface = world.Get(0, 0);
            Assert.IsNotNull(surface);
            var copy = new float[surface.Heights.Length];
            Array.Copy(surface.Heights, copy, copy.Length);
            return copy;
        }

        private static void AssertMillimetreEqual(float[] expected, float[] actual, string what)
        {
            Assert.AreEqual(expected.Length, actual.Length, what);
            float worst = 0f;
            for (int i = 0; i < expected.Length; i++)
            {
                float difference = Math.Abs(expected[i] - actual[i]);
                if (difference > worst)
                {
                    worst = difference;
                }
            }

            Assert.LessOrEqual(worst, 0.001f, what + ": worst difference " + worst + " m");
        }
    }
}
