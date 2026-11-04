// L2 save round-trip: interrupt a 10x10x2 pit at ~half with 4 workers, save,
// reload onto a fresh baseline, finish, and match the uninterrupted surface + XP.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class SaveRoundTripTests
    {
        [Test]
        public void InterruptedPit_ResumesToTheSameHeightsAndXpWithoutDoubleCommits()
        {
            var worldA = new FakeTerrainWorld();
            worldA.Add(0, 0, 20f);
            var runA = BuildRun(worldA);
            LandscapeJob jobA = runA.StartJob(PitOrder(), 0f, Workers());
            Assert.IsTrue(runA.Board.RunToCompletion(out string reasonA), reasonA);
            long hashA = worldA.HeightHash();
            float xpA = jobA.TotalXp;
            int unitCount = jobA.UnitCount;
            Assert.AreEqual(16, unitCount);

            var worldB = new FakeTerrainWorld();
            worldB.Add(0, 0, 20f);
            var runB = BuildRun(worldB);
            runB.StartJob(PitOrder(), 0f, Workers());
            Assert.IsTrue(runB.Board.RunUntilDone(8, out string reasonB), reasonB);
            runB.Board.InterruptAll();
            runB.PumpUntilEmpty();
            int doneAtSave = runB.Handler.DoneCount;
            Assert.GreaterOrEqual(doneAtSave, 8);
            float nowAtSave = runB.Board.NowGameHour;
            LandscapeJobState state = runB.Handler.Capture();
            var records = new List<LandscapeTileRecord>();
            runB.Registry.CopyRecords(records);
            Assert.AreEqual(1, records.Count);

            var save = new LandscapeSaveData();
            save.tiles.AddRange(records);
            save.jobs.Add(state);
            save.xpLedger = runB.Ledger.Capture();
            LandscapeSaveData clone = save.Copy();

            var worldC = new FakeTerrainWorld();
            worldC.Add(0, 0, 20f);
            var runC = BuildRun(worldC);
            runC.Ledger.Restore(clone.xpLedger);
            for (int i = 0; i < clone.tiles.Count; i++)
            {
                runC.Registry.LoadRecord(clone.tiles[i]);
            }

            runC.ApplyTile(0, 0, "fp");
            LandscapeJob jobC = runC.RestoreJob(clone.jobs[0], Workers());
            Assert.AreEqual(doneAtSave, jobC.Plan.DoneCount);
            runC.Board.NowGameHour = nowAtSave;
            Assert.IsTrue(runC.Board.RunToCompletion(out string reasonC), reasonC);

            Assert.AreEqual(unitCount, jobC.Plan.DoneCount);
            Assert.AreEqual(unitCount - doneAtSave, runC.Handler.UnitCommitCount,
                            "no unit may be committed twice");
            Assert.AreEqual(hashA, worldC.HeightHash(), "resumed and uninterrupted surfaces differ");
            float savedXp = 0f;
            if (clone.jobs[0].xpTotals != null)
            {
                for (int i = 0; i < clone.jobs[0].xpTotals.Length; i++)
                {
                    savedXp += clone.jobs[0].xpTotals[i];
                }
            }

            Assert.AreEqual(xpA, jobC.TotalXp, 0.001f,
                            "XP total changed across save/load (saved=" + savedXp +
                            " newGrants=" + runC.Xp.Total() + " final=" + jobC.TotalXp + ")");
        }

        private static LandscapeTestHarness BuildRun(FakeTerrainWorld world)
        {
            var harness = new LandscapeTestHarness(world);
            for (long worker = 1; worker <= 4; worker++)
            {
                harness.Tools.Set(worker, new ToolInfo(true, 1, false, 0, 1));
            }

            harness.ApplyTile(0, 0, "fp");
            return harness;
        }

        private static LandscapeOrder PitOrder()
        {
            return new LandscapeOrder(0, 0, LandscapeOp.Lower,
                                      BrushShape.Rect(504f, 504f, 10f, 10f, 0f, 0.5f),
                                      OpParams.Lower(2f));
        }

        private static long[] Workers()
        {
            return new long[] { 1, 2, 3, 4 };
        }
    }
}
