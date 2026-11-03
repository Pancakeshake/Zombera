// XP opt-out seam and the richer JobView: HandlerAwardsXp, ReportXp, owner/station projection and save round-trip.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class XpSeamTests
    {
        private const string CraftType = "craft";

        [Test]
        public void HandlerAwardsXpSuppressesBoardXpOverSeveralTicksWhileProgressAdvances()
        {
            var harness = CraftHarness(handlerAwardsXp: true);
            var before = JobsTestKit.ProgressOf(harness.Board, harness.Id);

            for (var tick = 0; tick < 4; tick++)
            {
                harness.Board.AdvanceWork(10f, JobsTestKit.Roster(harness.Worker));
            }

            Assert.AreEqual(0, harness.Awards.Count, "the handler owns XP, so no XpAwarded event");
            var progress = JobsTestKit.ProgressOf(harness.Board, harness.Id);
            Assert.Greater(progress, before, "progress must still advance");
            Assert.AreEqual(before + 40f / JobsTestKit.LongWork, progress, 0.0001f);
        }

        [Test]
        public void DefaultSpecStillAwardsBoardXp()
        {
            var harness = CraftHarness();

            harness.Board.AdvanceWork(60f, JobsTestKit.Roster(harness.Worker));

            Assert.AreEqual(1, harness.Awards.Count);
            Assert.AreEqual(1L, harness.Awards[0].WorkerId);
            Assert.AreEqual("crafting", harness.Awards[0].SkillKey);
            Assert.AreEqual(XpLedger.DefaultXpPerGameHour, harness.Awards[0].Xp, 0.0001f);
            Assert.Greater(JobsTestKit.ProgressOf(harness.Board, harness.Id), 0f);
        }

        [Test]
        public void ReportXpRaisesOnceWithTheGivenValuesAndIgnoresInvalidInput()
        {
            var board = new JobBoard();
            var awards = new List<(long WorkerId, string SkillKey, float Xp)>();
            board.XpAwarded += (workerId, skillKey, xp) => awards.Add((workerId, skillKey, xp));

            board.ReportXp(7L, "crafting", 12.5f);

            Assert.AreEqual(1, awards.Count);
            Assert.AreEqual(7L, awards[0].WorkerId);
            Assert.AreEqual("crafting", awards[0].SkillKey);
            Assert.AreEqual(12.5f, awards[0].Xp, 0.0001f);

            board.ReportXp(7L, "crafting", 0f);
            board.ReportXp(7L, "crafting", -2f);
            board.ReportXp(7L, null, 3f);
            board.ReportXp(7L, string.Empty, 3f);
            Assert.AreEqual(1, awards.Count, "0/negative xp and a null/empty skill are ignored");

            board.ReportXp(8L, "cooking", 4f);
            Assert.AreEqual(2, awards.Count, "each valid call raises the event exactly once");
            Assert.AreEqual(8L, awards[1].WorkerId);
            Assert.AreEqual("cooking", awards[1].SkillKey);
            Assert.AreEqual(4f, awards[1].Xp, 0.0001f);
        }

        [Test]
        public void JobViewCarriesOwnerAndStationFromTheSpec()
        {
            var board = new JobBoard();
            board.RegisterHandler(CraftType, new FakeHandler());
            var spec = JobsTestKit.Owned(CraftType, JobColumns.Craft, OwnerKind.Structure, 4242L);
            spec.StationId = "forge-1";
            var id = board.Post(spec);

            Assert.IsTrue(board.TryGetJob(id, out var view));
            Assert.AreEqual(OwnerKind.Structure, view.OwnerKind);
            Assert.AreEqual(4242L, view.OwnerId);
            Assert.AreEqual("forge-1", view.StationId);

            var plain = board.Post(JobsTestKit.Spec(CraftType, JobColumns.Craft, 2f, 0f));
            Assert.IsTrue(board.TryGetJob(plain, out var plainView));
            Assert.AreEqual(OwnerKind.None, plainView.OwnerKind);
            Assert.AreEqual(0L, plainView.OwnerId);
            Assert.IsNull(plainView.StationId);
        }

        [Test]
        public void SaveRoundTripKeepsHandlerAwardsXp()
        {
            var board = new JobBoard();
            board.RegisterHandler(CraftType, new FakeHandler());
            var spec = JobsTestKit.Spec(CraftType, JobColumns.Craft);
            spec.HandlerAwardsXp = true;
            var id = board.Post(spec);

            var data = board.Capture();
            Assert.IsTrue(SaveEntryFor(data, id).handlerAwardsXp);

            var restored = new JobBoard();
            restored.RegisterHandler(CraftType, new FakeHandler());
            restored.Restore(data);
            Assert.IsTrue(SaveEntryFor(restored.Capture(), id).handlerAwardsXp, "restore then capture is lossless");

            var worker = new FakeWorker(1L, "smith");
            JobsTestKit.PlayerPriority(restored, worker, JobColumns.CraftIndex, 2);
            var awards = new List<float>();
            restored.XpAwarded += (workerId, skillKey, xp) => awards.Add(xp);
            Assert.IsTrue(restored.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;

            restored.AdvanceWork(30f, JobsTestKit.Roster(worker));

            Assert.AreEqual(0, awards.Count, "the restored flag must still suppress labour XP");
            Assert.Greater(JobsTestKit.ProgressOf(restored, id), 0f);
        }

        private static Harness CraftHarness(bool handlerAwardsXp = false)
        {
            var board = new JobBoard();
            board.RegisterHandler(CraftType, new FakeHandler());
            var worker = new FakeWorker(1L, "smith").WithLevel("crafting", 1);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.CraftIndex, 2);
            var spec = JobsTestKit.Spec(CraftType, JobColumns.Craft);
            spec.HandlerAwardsXp = handlerAwardsXp;
            var id = board.Post(spec);
            var awards = new List<(long WorkerId, string SkillKey, float Xp)>();
            board.XpAwarded += (workerId, skillKey, xp) => awards.Add((workerId, skillKey, xp));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;
            return new Harness(board, worker, id, awards);
        }

        private static JobSaveEntry SaveEntryFor(JobBoardSaveData data, JobId id)
        {
            for (var i = 0; i < data.jobs.Count; i++)
            {
                if (data.jobs[i].id == id.Value)
                {
                    return data.jobs[i];
                }
            }

            Assert.Fail("no save entry for job " + id.Value);
            return null;
        }

        private sealed class Harness
        {
            public Harness(
                JobBoard board,
                FakeWorker worker,
                JobId id,
                List<(long WorkerId, string SkillKey, float Xp)> awards)
            {
                Board = board;
                Worker = worker;
                Id = id;
                Awards = awards;
            }

            public JobBoard Board { get; }

            public FakeWorker Worker { get; }

            public JobId Id { get; }

            public List<(long WorkerId, string SkillKey, float Xp)> Awards { get; }
        }
    }
}
