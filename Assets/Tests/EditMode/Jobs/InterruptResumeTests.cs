// Interrupt / resume: release keeps progress, Retarget re-asks the work point, block and clock-jump timers.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class InterruptResumeTests
    {
        [Test]
        public void ReleaseKeepsProgressAndReclaimContinuesFromIt()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var spec = JobsTestKit.Spec("build", JobColumns.Construct);
            spec.WorkAmount = 60f;
            var id = board.Post(spec);
            var roster = JobsTestKit.Roster(worker);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(30f, roster);
            Assert.AreEqual(0.5f, JobsTestKit.ProgressOf(board, id), 0.0001f);
            Assert.AreEqual(JobState.InProgress, JobsTestKit.StateOf(board, id));

            Assert.IsTrue(board.Release(worker.WorkerId, InterruptReason.Ordered));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, id));
            Assert.AreEqual(0.5f, JobsTestKit.ProgressOf(board, id), 0.0001f);
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
            Assert.AreEqual(0.5f, JobsTestKit.ProgressOf(board, id), 0.0001f);

            board.AdvanceWork(30f, roster);
            Assert.AreEqual(1f, JobsTestKit.ProgressOf(board, id), 0.0001f);
        }

        [Test]
        public void RetargetReasksWorkPointAndRaisesClaimChanged()
        {
            var handler = new FakeHandler { Results = new[] { WorkResult.Retarget, WorkResult.Continue } };
            var board = new JobBoard();
            board.RegisterHandler("build", handler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            var roster = JobsTestKit.Roster(worker);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            Assert.AreEqual(1, handler.WorkPointCalls);

            var changes = new List<long>();
            board.ClaimChanged += (workerId, jobId) => changes.Add(jobId.Value);

            worker.IsAtWorkPoint = true;
            handler.HasWorkPoint = true;
            handler.WorkPoint = new JobVec2(7f, 9f);
            board.AdvanceWork(10f, roster);

            Assert.AreEqual(2, handler.WorkPointCalls);
            Assert.AreEqual(1, changes.Count);
            Assert.AreEqual(id.Value, changes[0]);
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(7f, claim.WorkPoint.X, 0.0001f);
            Assert.AreEqual(9f, claim.WorkPoint.Z, 0.0001f);
        }

        [Test]
        public void TwoGameHoursWithoutProgressBlocksAndReleases()
        {
            var handler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", handler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            var roster = JobsTestKit.Roster(worker);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            board.AdvanceWork(60f, roster);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));

            board.AdvanceWork(60f, roster);

            Assert.AreEqual(JobState.Blocked, JobsTestKit.StateOf(board, id));
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));
            Assert.AreEqual(1, handler.Interrupted);
            Assert.AreEqual(InterruptReason.Blocked, handler.LastReason);
        }

        [Test]
        public void ClockJumpResetsTheNoProgressTimer()
        {
            var handler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", handler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            var roster = JobsTestKit.Roster(worker);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            board.AdvanceWork(60f, roster);
            board.OnClockJumped(2f, roster);
            board.AdvanceWork(60f, roster);

            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out _));
            Assert.AreEqual(0, handler.Interrupted);
        }
    }
}
