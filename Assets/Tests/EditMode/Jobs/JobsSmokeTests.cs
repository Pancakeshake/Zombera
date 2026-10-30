// End-to-end smoke test: post, claim, advance to done against the shared fake seams.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class JobsSmokeTests
    {
        [Test]
        public void PostClaimAdvanceWorkReachesDone()
        {
            var board = new JobBoard();
            var handler = new FakeHandler { Results = new[] { WorkResult.Continue, WorkResult.Done } };
            var worker = new FakeWorker(7L, "unit-7");
            board.RegisterHandler("build", handler);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var spec = JobsTestKit.Spec("build", JobColumns.Construct, 2f, 0f);
            spec.WorkAmount = 1f;
            var id = board.Post(spec);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));

            worker.IsAtWorkPoint = true;
            var roster = JobsTestKit.Roster(worker);
            for (var tick = 0; tick < 8 && board.ActiveJobCount > 0; tick++)
            {
                board.AdvanceWork(10f, roster);
            }

            Assert.AreEqual(0, board.ActiveJobCount);
            Assert.AreEqual(1, handler.Completed);
            Assert.IsFalse(board.TryGetJob(id, out _));
        }
    }
}
