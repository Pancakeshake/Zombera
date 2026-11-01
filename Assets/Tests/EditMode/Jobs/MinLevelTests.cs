// JobSpec.MinLevel hides a job from members below it; MinLevel 0 is ungated and ForceAssign is manual.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class MinLevelTests
    {
        [Test]
        public void MemberBelowTheJobsMinLevelGetsNoCandidate()
        {
            var board = HaulBoard(workerLevel: 4, minLevel: 5, out var worker, out _);

            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
        }

        [Test]
        public void MemberAtTheJobsMinLevelIsEligible()
        {
            var board = HaulBoard(workerLevel: 5, minLevel: 5, out var worker, out var id);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
        }

        [Test]
        public void MemberAboveTheJobsMinLevelIsEligible()
        {
            var board = HaulBoard(workerLevel: 6, minLevel: 5, out var worker, out var id);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
        }

        [Test]
        public void MinLevelZeroDoesNotGateTheMember()
        {
            var board = HaulBoard(workerLevel: 0, minLevel: 0, out var worker, out var id);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
        }

        [Test]
        public void ForceAssignBypassesTheMinLevelGateAsAManualOrder()
        {
            var board = HaulBoard(workerLevel: 1, minLevel: 9, out var worker, out var id);

            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            board.ForceAssign(id, new List<long> { worker.WorkerId });

            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(id, claim.Id);
        }

        private static JobBoard HaulBoard(
            int workerLevel,
            int minLevel,
            out FakeWorker worker,
            out JobId id)
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            worker = new FakeWorker(1L, "level-worker").WithLevel("strength", workerLevel);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            var spec = JobsTestKit.Spec("haul", JobColumns.Haul, 2f, 0f);
            spec.MinLevel = minLevel;
            id = board.Post(spec);
            return board;
        }
    }
}
