// Save round trip: jobs/progress/profiles/posture survive, claims never do, owners re-bind by key.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class SaveRestoreTests
    {
        [Test]
        public void CaptureRestoreKeepsJobsProgressProfilesAndPosture()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "mara");
            var profile = JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 3);
            profile.Leash = RangeLeash.Nearby;
            profile.Fatigue01 = 0.2f;
            DaySchedule.ApplyDayShift(profile.Schedule);
            var spec = JobsTestKit.Spec("build", JobColumns.Construct);
            spec.WorkAmount = 60f;
            var id = board.Post(spec);
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(30f, JobsTestKit.Roster(worker));
            board.RaisePosture(ThreatPosture.Wary, 7f, "noise");

            var data = board.Capture();
            var savedFatigue = data.profiles[0].fatigue;
            var restored = new JobBoard();
            restored.RegisterHandler("build", new FakeHandler());
            restored.Restore(data);

            Assert.AreEqual(1, restored.ActiveJobCount);
            Assert.IsTrue(restored.TryGetJob(id, out var view));
            Assert.AreEqual(JobState.Posted, view.State);
            Assert.AreEqual(0.5f, view.Progress01, 0.0001f);
            Assert.AreEqual(ThreatPosture.Wary, restored.Posture);
            Assert.AreEqual(7f, restored.PostureLastRaiseHour, 0.0001f);

            Assert.IsTrue(restored.Profiles.TryGetPending("mara", out var restoredProfile));
            Assert.AreEqual(2, restoredProfile.Priorities[JobColumns.ConstructIndex]);
            Assert.AreEqual(3, restoredProfile.Priorities[JobColumns.HaulIndex]);
            Assert.AreEqual(PriorityMode.Numbers, restoredProfile.Mode);
            Assert.AreEqual(RangeLeash.Nearby, restoredProfile.Leash);
            Assert.AreEqual(ScheduleSlot.Sleep, restoredProfile.Schedule[0]);
            Assert.AreEqual(savedFatigue, restoredProfile.Fatigue01, 0.0001f);

            var replacement = new FakeWorker(99L, "mara");
            Assert.IsTrue(restored.TryClaimNext(replacement, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);
            Assert.IsTrue(restored.TryGetClaim(replacement.WorkerId, out var restoredClaim));
            Assert.AreEqual(id, restoredClaim.Id);
        }

        [Test]
        public void RestoreLeavesZeroClaimsAndKeepsIdsAboveTheSavedMaximum()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            var first = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            var second = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 2f, 0f));
            var third = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 3f, 0f));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));

            var data = board.Capture();
            data.nextJobId = 1L;
            var restored = new JobBoard();
            restored.RegisterHandler("haul", new FakeHandler());
            restored.Restore(data);

            Assert.AreEqual(3, restored.ActiveJobCount);
            Assert.IsFalse(restored.TryGetClaim(worker.WorkerId, out _));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(restored, first));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(restored, second));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(restored, third));

            var fresh = new FakeWorker(7L, "b");
            JobsTestKit.PlayerPriority(restored, fresh, JobColumns.HaulIndex, 2);
            Assert.IsTrue(restored.TryClaimNext(fresh, JobsTestKit.Context(), out var restoredClaim));
            Assert.AreEqual(first, restoredClaim.Id);

            var next = restored.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 9f, 0f));
            Assert.GreaterOrEqual(next.Value, third.Value + 1L);
        }

        [Test]
        public void OwnerRebindWithTheSameKeyReturnsTheSavedJobId()
        {
            var spec = JobsTestKit.Owned("build", JobColumns.Construct, OwnerKind.Structure, 42L);
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var id = board.Post(spec);
            var data = board.Capture();

            var restored = new JobBoard();
            restored.RegisterHandler("build", new FakeHandler());
            restored.Restore(data);
            Assert.AreEqual(1, restored.ActiveJobCount);

            var rebound = restored.Post(spec);

            Assert.AreEqual(id, rebound);
            Assert.AreEqual(1, restored.ActiveJobCount);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(restored, worker, JobColumns.ConstructIndex, 2);
            Assert.IsTrue(restored.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(id, claim.Id);

            restored.CancelUnclaimedOwners();
            Assert.AreEqual(1, restored.ActiveJobCount);
        }

        [Test]
        public void CancelUnclaimedOwnersCancelsTheRestWithOneLogPerJob()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("guard", new FakeHandler());
            var structure = board.Post(JobsTestKit.Owned("build", JobColumns.Construct, OwnerKind.Structure, 1L));
            var brush = board.Post(JobsTestKit.Owned("build", JobColumns.Construct, OwnerKind.BrushOp, 2L, 2f, 0f));
            var bill = board.Post(JobsTestKit.Owned("build", JobColumns.Construct, OwnerKind.Bill, 3L, 3f, 0f));
            var guardSpec = JobsTestKit.Spec("guard", JobColumns.Guard);
            guardSpec.OwnerKind = (byte)OwnerKind.Board;
            guardSpec.Repeat = true;
            guardSpec.WorkAmount = 0f;
            var guard = board.Post(guardSpec);
            var data = board.Capture();

            var restored = new JobBoard();
            restored.RegisterHandler("build", new FakeHandler());
            restored.RegisterHandler("guard", new FakeHandler());
            restored.Restore(data);
            var logs = new List<string>();
            restored.Log += message => logs.Add(message);

            restored.CancelUnclaimedOwners();

            Assert.AreEqual(1, restored.ActiveJobCount);
            Assert.AreEqual(3, logs.Count);
            AssertLogNames(logs, structure);
            AssertLogNames(logs, brush);
            AssertLogNames(logs, bill);
            Assert.IsFalse(restored.TryGetJob(structure, out _));
            Assert.IsFalse(restored.TryGetJob(brush, out _));
            Assert.IsFalse(restored.TryGetJob(bill, out _));
            Assert.IsTrue(restored.TryGetJob(guard, out var guardView));
            Assert.AreEqual(JobState.Posted, guardView.State);
        }

        [Test]
        public void RestoredLootJobWithNoRegisteredContainerIsCancelledNotStuck()
        {
            var board = new JobBoard();
            board.RegisterHandler("search", new FakeHandler());
            board.Post(JobsTestKit.Owned("loot", JobColumns.Scavenge, OwnerKind.Container, 107L));
            var data = board.Capture();

            var restored = new JobBoard();
            restored.RegisterHandler("search", new FakeHandler());
            var states = new List<JobState>();
            restored.JobStateChanged += (_, state) => states.Add(state);
            restored.Restore(data);
            Assert.AreEqual(1, restored.ActiveJobCount, "the saved loot job restores");

            var worker = new FakeWorker(1L, "s");
            JobsTestKit.PlayerPriority(restored, worker, JobColumns.ScavengeIndex, 2);
            Assert.IsFalse(restored.TryClaimNext(worker, JobsTestKit.Context(), out _), "the owner never re-registered");

            restored.CancelUnclaimedOwners();

            Assert.AreEqual(0, restored.ActiveJobCount, "a loot job with no container must not stay open");
            CollectionAssert.Contains(states, JobState.Cancelled);
        }

        [Test]
        public void BoardOwnedGuardAndPatrolJobsRebindImmediately()
        {
            var board = new JobBoard();
            board.RegisterHandler("guard", new FakeHandler());
            board.RegisterHandler("patrol", new FakeHandler());
            var guardSpec = JobsTestKit.Spec("guard", JobColumns.Guard);
            guardSpec.OwnerKind = (byte)OwnerKind.Board;
            guardSpec.Repeat = true;
            guardSpec.WorkAmount = 0f;
            var patrolSpec = JobsTestKit.Spec("patrol", JobColumns.Patrol, 4f, 0f);
            patrolSpec.OwnerKind = (byte)OwnerKind.Board;
            patrolSpec.Repeat = true;
            patrolSpec.WorkAmount = 0f;
            var guard = board.Post(guardSpec);
            var patrol = board.Post(patrolSpec);
            var data = board.Capture();

            var restored = new JobBoard();
            restored.RegisterHandler("guard", new FakeHandler());
            restored.RegisterHandler("patrol", new FakeHandler());
            restored.Restore(data);
            var guardWorker = new FakeWorker(1L, "g");
            var patrolWorker = new FakeWorker(2L, "p");
            JobsTestKit.PlayerPriority(restored, guardWorker, JobColumns.GuardIndex, 2);
            JobsTestKit.PlayerPriority(restored, patrolWorker, JobColumns.PatrolIndex, 2);

            Assert.IsTrue(restored.TryClaimNext(guardWorker, JobsTestKit.Context(), out var guardClaim));
            Assert.IsTrue(restored.TryClaimNext(patrolWorker, JobsTestKit.Context(), out var patrolClaim));
            Assert.AreEqual(guard, guardClaim.Id);
            Assert.AreEqual(patrol, patrolClaim.Id);
            restored.CancelUnclaimedOwners();
            Assert.AreEqual(2, restored.ActiveJobCount);
        }

        private static void AssertLogNames(List<string> logs, JobId id)
        {
            var needle = "Job " + id.Value + " (";
            var found = 0;
            for (var i = 0; i < logs.Count; i++)
            {
                if (logs[i].Contains(needle))
                {
                    found++;
                }
            }

            Assert.AreEqual(1, found, "one log line for job " + id.Value);
        }
    }
}
