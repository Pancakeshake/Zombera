// Reservations: MaxWorkers slots, ForceAssign over policy, and the force-assigned claim's protection.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class ReservationTests
    {
        [Test]
        public void MaxWorkersOneYieldsExactlyOneClaim()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var first = new FakeWorker(1L, "a");
            var second = new FakeWorker(2L, "b");
            JobsTestKit.PlayerPriority(board, first, JobColumns.HaulIndex, 2);
            JobsTestKit.PlayerPriority(board, second, JobColumns.HaulIndex, 2);
            var id = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));

            Assert.IsTrue(board.TryClaimNext(first, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
            Assert.IsFalse(board.TryClaimNext(second, JobsTestKit.Context(), out _));
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
        }

        [Test]
        public void MaxWorkersThreeYieldsExactlyThreeClaims()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var spec = JobsTestKit.Spec("haul", JobColumns.Haul);
            spec.MaxWorkers = 3;
            var id = board.Post(spec);

            for (var i = 1; i <= 3; i++)
            {
                var worker = new FakeWorker(i, "w" + i);
                JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
                Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _), "worker " + i);
            }

            var fourth = new FakeWorker(4L, "w4");
            JobsTestKit.PlayerPriority(board, fourth, JobColumns.HaulIndex, 2);
            Assert.IsFalse(board.TryClaimNext(fourth, JobsTestKit.Context(), out _));
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
        }

        [Test]
        public void ForceAssignIgnoresPriorityAndLeash()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            var id = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 1000f, 0f));
            var leashContext = JobsTestKit.Context();
            leashContext.HasBase = true;
            leashContext.BaseAnchor = JobVec2.Zero;
            leashContext.BaseRadius = 60f;

            // Off column plus a job 1000 m outside the leash: the picker must refuse...
            Assert.IsFalse(board.TryClaimNext(worker, leashContext, out _));

            // ...but an explicit order still takes it.
            board.ForceAssign(id, new List<long> { worker.WorkerId });

            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(id, claim.Id);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
        }

        [Test]
        public void ForceAssignIsBoundedByMaxWorkers()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var spec = JobsTestKit.Spec("haul", JobColumns.Haul);
            spec.MaxWorkers = 3;
            var id = board.Post(spec);
            var workerIds = new List<long> { 1L, 2L, 3L, 4L, 5L };

            board.ForceAssign(id, workerIds);

            for (var i = 1; i <= 3; i++)
            {
                Assert.IsTrue(board.TryGetClaim(i, out var claim), "worker " + i);
                Assert.AreEqual(id, claim.Id);
            }

            Assert.IsFalse(board.TryGetClaim(4L, out _));
            Assert.IsFalse(board.TryGetClaim(5L, out _));
        }

        [Test]
        public void ForceAssignedWorkerIsNotPreemptedByAPriorityOneJob()
        {
            var buildHandler = new FakeHandler();
            var haulHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", buildHandler);
            board.RegisterHandler("haul", haulHandler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 1);

            var constructId = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            board.ForceAssign(constructId, new List<long> { worker.WorkerId });
            var haulId = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 2f, 0f));

            board.RunScheduler(JobsTestKit.Roster(worker), JobsTestKit.Context(), 4);

            Assert.AreEqual(constructId, JobsTestKit.ClaimedJobId(board, worker));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, haulId));
            Assert.AreEqual(0, buildHandler.Interrupted);
            Assert.AreEqual(0, haulHandler.Interrupted);
        }
    }
}
