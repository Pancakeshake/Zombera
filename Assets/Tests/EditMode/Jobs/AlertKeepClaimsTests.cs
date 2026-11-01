// Ruling 1 (keep claims): Alert pauses work but never releases a claim, stops progress, or lets the
// no-progress timer block the job. Guard/Medic keep working, and a combat hold still wins.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class AlertKeepClaimsTests
    {
        [Test]
        public void AlertKeepsEveryClaimAndRaisesNoInterrupt()
        {
            var fixture = Fixture("build", JobColumns.Construct, out var handler);
            var board = fixture.Board;
            var worker = fixture.Worker;
            var job = fixture.Job;
            board.RaisePosture(ThreatPosture.Alert, 5f, "spotted");

            Assert.AreEqual(0, handler.Interrupted);
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(job, claim.Id);

            worker.IsAtWorkPoint = true;
            board.AdvanceWork(60f, JobsTestKit.Roster(worker));

            Assert.AreEqual(0, handler.Interrupted);
            Assert.AreEqual(0f, JobsTestKit.ProgressOf(board, job), 0.0001f);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, job));
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out claim));
            Assert.AreEqual(job, claim.Id);
        }

        [Test]
        public void ThreeGameHoursAtAlertKeepsNoProgressAndNeverBlocks()
        {
            var fixture = Fixture("build", JobColumns.Construct, out var handler);
            var board = fixture.Board;
            var worker = fixture.Worker;
            var job = fixture.Job;
            board.RaisePosture(ThreatPosture.Alert, 5f, "spotted");
            worker.IsAtWorkPoint = true;

            var roster = JobsTestKit.Roster(worker);
            for (var hour = 0; hour < 3; hour++)
            {
                board.AdvanceWork(60f, roster);
            }

            Assert.AreEqual(0f, JobsTestKit.ProgressOf(board, job), 0.0001f);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, job), "the no-progress timer must not grow");
            Assert.AreEqual(0, handler.Interrupted);
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(job, claim.Id);
        }

        [Test]
        public void WaryResumesTheSameClaimAndProgress()
        {
            var fixture = Fixture("build", JobColumns.Construct, out _);
            var board = fixture.Board;
            var worker = fixture.Worker;
            var job = fixture.Job;

            worker.IsAtWorkPoint = true;
            var roster = JobsTestKit.Roster(worker);
            board.AdvanceWork(30f, roster);
            var beforePause = JobsTestKit.ProgressOf(board, job);
            Assert.Greater(beforePause, 0f, "the worker made progress before Alert");

            board.RaisePosture(ThreatPosture.Alert, 6f, "spotted");
            board.AdvanceWork(60f, roster);
            Assert.AreEqual(beforePause, JobsTestKit.ProgressOf(board, job), 0.0001f);

            board.TickPosture(7.01f);
            Assert.AreEqual(ThreatPosture.Wary, board.Posture);
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(job, claim.Id, "the same claim survives Alert to Wary");

            board.AdvanceWork(30f, roster);
            Assert.Greater(JobsTestKit.ProgressOf(board, job), beforePause, "work resumes on the same claim");
        }

        [Test]
        public void PausedJobIsNotPreempted()
        {
            var fixture = Fixture("build", JobColumns.Construct, out _);
            var board = fixture.Board;
            var worker = fixture.Worker;
            var original = fixture.Job;
            board.RaisePosture(ThreatPosture.Alert, 5f, "spotted");

            JobsTestKit.PlayerPriority(board, worker, JobColumns.GuardIndex, 1);
            var urgent = board.Post(JobsTestKit.Spec("guard", JobColumns.Guard, 40f, 0f));
            board.MarkDirty(worker.WorkerId);
            board.RunScheduler(JobsTestKit.Roster(worker), JobsTestKit.Context(posture: ThreatPosture.Alert), 4);

            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(original, claim.Id, "a paused claim is never preempted");
            Assert.AreNotEqual(urgent, claim.Id);
        }

        [Test]
        public void GuardAndMedicStillTickAtAlert()
        {
            var board = new JobBoard();
            board.RegisterHandler("guard", new FakeHandler());
            board.RegisterHandler("treat", new FakeHandler());
            var guard = new FakeWorker(1L, "guard");
            var medic = new FakeWorker(2L, "medic");
            JobsTestKit.PlayerPriority(board, guard, JobColumns.GuardIndex, 2);
            JobsTestKit.PlayerPriority(board, medic, JobColumns.MedicIndex, 2);
            var guardJob = board.Post(JobsTestKit.Spec("guard", JobColumns.Guard));
            var medicJob = board.Post(JobsTestKit.Spec("treat", JobColumns.Medic, 3f, 0f));
            Assert.IsTrue(board.TryClaimNext(guard, JobsTestKit.Context(), out _));
            Assert.IsTrue(board.TryClaimNext(medic, JobsTestKit.Context(), out _));
            guard.IsAtWorkPoint = true;
            medic.IsAtWorkPoint = true;

            board.RaisePosture(ThreatPosture.Alert, 5f, "spotted");
            board.AdvanceWork(60f, JobsTestKit.Roster(guard, medic));

            Assert.Greater(JobsTestKit.ProgressOf(board, guardJob), 0f);
            Assert.Greater(JobsTestKit.ProgressOf(board, medicJob), 0f);
            Assert.IsTrue(board.TryGetClaim(guard.WorkerId, out _));
            Assert.IsTrue(board.TryGetClaim(medic.WorkerId, out _));
        }

        [Test]
        public void HeldWorkerOnAPausedJobKeepsItsClaim()
        {
            var fixture = Fixture("build", JobColumns.Construct, out _);
            var board = fixture.Board;
            var worker = fixture.Worker;
            var job = fixture.Job;
            board.RaisePosture(ThreatPosture.Alert, 5f, "spotted");
            worker.IsHeldForCombat = true;

            board.AdvanceWork(60f, JobsTestKit.Roster(worker));

            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(job, claim.Id);
            Assert.AreEqual(0f, JobsTestKit.ProgressOf(board, job), 0.0001f);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(board, job));
        }

        private static ClaimFixture Fixture(string typeId, string columnId, out FakeHandler handler)
        {
            handler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler(typeId, handler);
            var worker = new FakeWorker(1L, "mara");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.IndexOf(columnId), 2);
            var spec = JobsTestKit.Spec(typeId, columnId);
            spec.WorkAmount = 240f;
            var job = board.Post(spec);
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            return new ClaimFixture(board, worker, job);
        }

        private sealed class ClaimFixture
        {
            public ClaimFixture(JobBoard board, FakeWorker worker, JobId job)
            {
                Board = board;
                Worker = worker;
                Job = job;
            }

            public JobBoard Board { get; }

            public FakeWorker Worker { get; }

            public JobId Job { get; }
        }
    }
}
