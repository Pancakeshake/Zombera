// Standing guard/patrol jobs: never complete, always keep progress at zero, and skip the block timer.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class StandingJobTests
    {
        [Test]
        public void StandingGuardJobNeverCompletesAndKeepsZeroProgress()
        {
            var handler = new FakeHandler { Result = WorkResult.Done };
            var board = new JobBoard();
            board.RegisterHandler("guard", handler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.GuardIndex, 2);
            var id = board.Post(Standing("guard", JobColumns.Guard));
            var roster = JobsTestKit.Roster(worker);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(60f, roster);
            Assert.AreEqual(0, handler.Completed);
            Assert.AreEqual(0f, JobsTestKit.ProgressOf(board, id), 0.0001f);
            Assert.AreEqual(1, board.ActiveJobCount);

            handler.Result = WorkResult.Continue;
            for (var tick = 0; tick < 10; tick++)
            {
                board.AdvanceWork(60f, roster);
            }

            Assert.AreEqual(0, handler.Completed);
            Assert.AreEqual(0f, JobsTestKit.ProgressOf(board, id), 0.0001f);
            Assert.AreEqual(1, board.ActiveJobCount);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
        }

        [Test]
        public void StandingPatrolJobNeverCompletes()
        {
            var handler = new FakeHandler { Result = WorkResult.Done };
            var board = new JobBoard();
            board.RegisterHandler("patrol", handler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.PatrolIndex, 2);
            var id = board.Post(Standing("patrol", JobColumns.Patrol, 6f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(180f, JobsTestKit.Roster(worker));

            Assert.AreEqual(0, handler.Completed);
            Assert.AreEqual(0f, JobsTestKit.ProgressOf(board, id), 0.0001f);
            Assert.IsTrue(board.TryGetJob(id, out _));
        }

        [Test]
        public void StandingJobsSkipTheNoProgressBlock()
        {
            var board = new JobBoard();
            board.RegisterHandler("guard", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.GuardIndex, 2);
            var id = board.Post(Standing("guard", JobColumns.Guard));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            board.AdvanceWork(240f, JobsTestKit.Roster(worker));

            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(id, claim.Id);
        }

        private static JobSpec Standing(string typeId, string columnId, float x = 0f, float z = 0f)
        {
            var spec = JobsTestKit.Spec(typeId, columnId, x, z);
            spec.OwnerKind = (byte)OwnerKind.Board;
            spec.Repeat = true;
            spec.WorkAmount = 0f;
            return spec;
        }
    }
}
