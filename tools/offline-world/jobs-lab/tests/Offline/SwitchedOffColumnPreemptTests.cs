// S2 starvation-priority proof: a worker whose current job's column the player switched off (0)
// must be preemptible, or a priority-1 job posted later never gets a worker.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class SwitchedOffColumnPreemptTests
    {
        [Test]
        public void SwitchedOffJobIsPreemptedByPriorityOneThroughRunScheduler()
        {
            var buildHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", buildHandler);
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            var profile = JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var roster = JobsTestKit.Roster(worker);
            var construct = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));

            profile.SetByPlayer(JobColumns.ConstructIndex, 0);
            profile.SetByPlayer(JobColumns.HaulIndex, 1);
            board.NotifyProfileChanged(worker.WorkerId);
            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 1f, 0f));
            board.RunScheduler(roster, JobsTestKit.Context(), 2);

            Assert.AreEqual(haul, JobsTestKit.ClaimedJobId(board, worker));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, construct));
        }

        [Test]
        public void SwitchedOffJobIsPreemptedThroughTryClaimNext()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            var profile = JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));

            profile.SetByPlayer(JobColumns.ConstructIndex, 0);
            profile.SetByPlayer(JobColumns.HaulIndex, 1);
            board.NotifyProfileChanged(worker.WorkerId);
            var haul = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 1f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(haul, claim.Id);
        }
    }
}
