// Combat hold: the self-expiring lease, the board pause it buys, and the brain's resume rules.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class CombatHoldTests
    {
        [Test]
        public void LeaseIsNotHeldByDefault()
        {
            var lease = new CombatHoldLease();

            Assert.IsFalse(lease.IsHeldAt(0f));
            Assert.IsFalse(lease.IsHeldAt(100f));
        }

        [Test]
        public void RenewedLeaseIsHeldUntilJustBeforeLeaseSeconds()
        {
            var lease = new CombatHoldLease();
            lease.Renew(10f);

            Assert.IsTrue(lease.IsHeldAt(10f));
            Assert.IsTrue(lease.IsHeldAt(10f + CombatHoldLease.LeaseSeconds - 0.001f));
            Assert.IsFalse(lease.IsHeldAt(10f + CombatHoldLease.LeaseSeconds));
        }

        [Test]
        public void RenewingAgainExtendsTheLease()
        {
            var lease = new CombatHoldLease();
            lease.Renew(10f);
            lease.Renew(11f);

            Assert.IsTrue(lease.IsHeldAt(12.5f));
            Assert.IsFalse(lease.IsHeldAt(13f));
        }

        [Test]
        public void ClearEndsTheLeaseAtOnce()
        {
            var lease = new CombatHoldLease();
            lease.Renew(10f);
            lease.Clear();

            Assert.IsFalse(lease.IsHeldAt(10f));
        }

        [Test]
        public void RenewalEveryHalfSecondAcrossThirtySecondsNeverLapses()
        {
            var lease = new CombatHoldLease();
            const float step = 0.5f;
            const float duration = 30f;

            for (var now = 0f; now <= duration; now += step)
            {
                lease.Renew(now);
                Assert.IsTrue(lease.IsHeldAt(now + step));
            }
        }

        [Test]
        public void LeaseLapsesAfterTheLastRenewal()
        {
            var lease = new CombatHoldLease();
            lease.Renew(5f);

            Assert.IsTrue(lease.IsHeldAt(6f));
            Assert.IsFalse(lease.IsHeldAt(5f + CombatHoldLease.LeaseSeconds));
        }

        [Test]
        public void HeldWorkerAtWorkPointMakesNoProgress()
        {
            var worker = new FakeWorker(1L, "a");
            var board = BoardWithClaim(worker, out var id, out var roster, 60f);
            worker.IsAtWorkPoint = true;
            worker.IsHeldForCombat = true;

            board.AdvanceWork(30f, roster);

            Assert.AreEqual(0f, JobsTestKit.ProgressOf(board, id), 0.0001f);
        }

        [Test]
        public void HeldWorkerKeepsClaimAndNoProgressTimerThroughThreeHours()
        {
            var worker = new FakeWorker(1L, "a");
            var board = BoardWithClaim(worker, out var id, out var roster);
            worker.IsAtWorkPoint = true;
            worker.IsHeldForCombat = true;

            for (var hour = 0; hour < 3; hour++)
            {
                board.AdvanceWork(60f, roster);
                Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));
                Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out _));
            }

            // The held hours never grew the timer: a stuck worker then needs its full two hours.
            worker.IsHeldForCombat = false;
            worker.IsAtWorkPoint = false;
            board.AdvanceWork(60f, roster);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));

            board.AdvanceWork(60f, roster);
            Assert.AreEqual(JobState.Blocked, JobsTestKit.StateOf(board, id));
        }

        [Test]
        public void StuckUnheldWorkerStillBlocksAtTwoHours()
        {
            var worker = new FakeWorker(1L, "a");
            var board = BoardWithClaim(worker, out var id, out var roster);
            worker.IsAtWorkPoint = false;

            board.AdvanceWork(60f, roster);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));

            board.AdvanceWork(60f, roster);
            Assert.AreEqual(JobState.Blocked, JobsTestKit.StateOf(board, id));
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));
        }

        [Test]
        public void HeldWorkerProgressResumesFromTheSameValue()
        {
            var worker = new FakeWorker(1L, "a");
            var board = BoardWithClaim(worker, out var id, out var roster, 60f);
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(30f, roster);
            Assert.AreEqual(0.5f, JobsTestKit.ProgressOf(board, id), 0.0001f);

            worker.IsHeldForCombat = true;
            board.AdvanceWork(30f, roster);
            Assert.AreEqual(0.5f, JobsTestKit.ProgressOf(board, id), 0.0001f);
            Assert.AreEqual(JobState.InProgress, JobsTestKit.StateOf(board, id));

            worker.IsHeldForCombat = false;
            board.AdvanceWork(20f, roster);
            Assert.AreEqual(0.5f + (20f / 60f), JobsTestKit.ProgressOf(board, id), 0.0001f);
        }

        [Test]
        public void HeldWorkerIsNotReleasedByFatigue()
        {
            var worker = new FakeWorker(1L, "a");
            var board = BoardWithClaim(worker, out var id, out var roster);
            worker.IsAtWorkPoint = true;
            worker.IsHeldForCombat = true;

            board.AdvanceWork(17f * 60f, roster);

            Assert.IsTrue(JobsTestKit.Profile(board, worker).FatigueStopped);
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out _));
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, id));

            worker.IsHeldForCombat = false;
            board.AdvanceWork(1f, roster);
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));
        }

        [Test]
        public void HeldBusyWorkerIsNotPreemptedByPriorityOne()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 1);
            var roster = JobsTestKit.Roster(worker);
            var construct = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));

            worker.IsHeldForCombat = true;
            worker.EligibleNow = false;
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 2f, 0f));
            board.RunScheduler(roster, JobsTestKit.Context(), 2);

            Assert.AreEqual(construct, JobsTestKit.ClaimedJobId(board, worker));
        }

        [Test]
        public void HeldFreeWorkerTakesNoClaimAndClaimsOnceReleased()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            worker.IsHeldForCombat = true;
            worker.EligibleNow = false;

            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));

            worker.IsHeldForCombat = false;
            worker.EligibleNow = true;
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
        }

        [Test]
        public void ClaimlessBrainReturnsNone()
        {
            Assert.AreEqual(WorkerBrainAction.None,
                WorkerBrainRules.Monitor(false, false, false, false, false));
            Assert.AreEqual(WorkerBrainAction.None,
                WorkerBrainRules.Monitor(false, false, true, true, true));
        }

        [Test]
        public void ReleasedClaimReturnsClearClaim()
        {
            Assert.AreEqual(WorkerBrainAction.ClearClaim,
                WorkerBrainRules.Monitor(false, true, false, false, false));
            Assert.AreEqual(WorkerBrainAction.ClearClaim,
                WorkerBrainRules.Monitor(false, true, true, true, true));
        }

        [Test]
        public void ResumeBeatsActiveNavigation()
        {
            Assert.AreEqual(WorkerBrainAction.MoveToClaim,
                WorkerBrainRules.Monitor(true, true, false, true, true));
        }

        [Test]
        public void InsideTheClaimBeatsResume()
        {
            Assert.AreEqual(WorkerBrainAction.Stop,
                WorkerBrainRules.Monitor(true, true, true, true, true));
            Assert.AreEqual(WorkerBrainAction.Stop,
                WorkerBrainRules.Monitor(true, false, true, false, false));
        }

        [Test]
        public void PlainActiveNavigationReturnsNone()
        {
            Assert.AreEqual(WorkerBrainAction.None,
                WorkerBrainRules.Monitor(true, true, false, true, false));
        }

        [Test]
        public void ClaimWithoutNavigationMovesToClaim()
        {
            Assert.AreEqual(WorkerBrainAction.MoveToClaim,
                WorkerBrainRules.Monitor(true, true, false, false, false));
            Assert.AreEqual(WorkerBrainAction.MoveToClaim,
                WorkerBrainRules.Monitor(true, false, false, false, true));
        }

        // Claims a Construct job for the worker; progress tests pass a small work amount.
        private static JobBoard BoardWithClaim(
            FakeWorker worker,
            out JobId id,
            out List<IJobWorker> roster,
            float workAmount = JobsTestKit.LongWork)
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var spec = JobsTestKit.Spec("build", JobColumns.Construct);
            spec.WorkAmount = workAmount;
            id = board.Post(spec);
            roster = JobsTestKit.Roster(worker);
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            return board;
        }
    }
}
