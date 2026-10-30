// Owner-handler seam: a re-registered handler owns the type's jobs immediately, and the fixed legacy
// retirement set is idempotent and allocation-free after construction.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class OwnerHandlerTests
    {
        [Test]
        public void ReRegisteringAHandlerForATypeKeepsItsJobsWorking()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "mara");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            var replacement = new FakeHandler { Results = new[] { WorkResult.Done } };
            board.RegisterHandler("build", replacement);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(5f, JobsTestKit.Roster(worker));

            Assert.AreEqual(JobState.Done, JobsTestKit.StateOf(board, id));
            Assert.AreEqual(1, replacement.Completed);
        }

        [Test]
        public void RetireSetIsFixedAndIdempotent()
        {
            var retirement = new LegacyTypeRetirement(new[] { "build", "loot", "craft" });

            Assert.AreEqual(3, retirement.Count);
            Assert.IsFalse(retirement.IsRetired("build"));
            Assert.IsTrue(retirement.SetRetired("build", true));
            Assert.IsTrue(retirement.IsRetired("build"));
            Assert.IsFalse(retirement.SetRetired("build", true));
            Assert.IsFalse(retirement.SetRetired("unknown", true));
            Assert.IsFalse(retirement.IsRetired("unknown"));
            Assert.IsTrue(retirement.SetRetired("build", false));
            Assert.IsFalse(retirement.IsRetired("build"));
        }
    }
}
