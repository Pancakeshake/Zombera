// S2 starvation proof: jobs a worker cannot reach must not fill the best priority band or the
// straight-line prefilter, or reachable work behind them never gets a worker.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class UnreachableCrowdOutTests
    {
        // Everything west of x = 10 sits behind a wall the worker cannot path around.
        private sealed class WallTravelCost : IJobTravelCost
        {
            public TravelEstimate Estimate(long workerId, JobVec2 from, JobVec2 to)
            {
                return to.X < 10f
                    ? TravelEstimate.Unreachable
                    : new TravelEstimate(from.Distance(to), from.Distance(to) / 1.4f, true);
            }
        }

        private static JobBoard NewBoard()
        {
            var board = new JobBoard { TravelCost = new WallTravelCost() };
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            return board;
        }

        [Test]
        public void UnreachableNearJobsDoNotFillThePrefilter()
        {
            var board = NewBoard();
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            for (var x = 1; x <= 5; x++)
            {
                board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, x, 0f));
            }

            var reachable = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 30f, 0f));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(reachable, claim.Id);
        }

        [Test]
        public void UnreachableBestBandDoesNotHideALowerReachableBand()
        {
            var board = NewBoard();
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 1);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 2f, 0f));

            var reachable = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 30f, 0f));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(reachable, claim.Id);
        }
    }
}
