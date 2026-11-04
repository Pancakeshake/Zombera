// Offline proofs for the capture-once helper and the leader's recorded job-row key. These run on the
// real .NET runtime; the same cases live under Assets/Tests/EditMode/Jobs for Unity.
using NUnit.Framework;
using Zombera.Characters.Work;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs.Offline
{
    public sealed class SquadCaptureLedgerOfflineTests
    {
        [Test]
        public void SameInstanceCapturedTwiceSkipsAndDoesNotRegenerate()
        {
            var ledger = new SquadCaptureLedger();
            Assert.AreEqual(SquadCaptureDecision.Capture, ledger.Decide(11, "unit-a"));
            ledger.Commit(11, "unit-a");

            var second = ledger.Decide(11, "unit-a");

            Assert.AreEqual(SquadCaptureDecision.Skip, second);
            Assert.AreNotEqual(
                SquadCaptureDecision.RegenerateThenCapture,
                second,
                "the same instance must not regenerate its id");
        }

        [Test]
        public void TwoDifferentInstancesSharingAnIdRegenerateThenCapture()
        {
            var ledger = new SquadCaptureLedger();
            Assert.AreEqual(SquadCaptureDecision.Capture, ledger.Decide(1, "shared"));
            ledger.Commit(1, "shared");

            Assert.AreEqual(
                SquadCaptureDecision.RegenerateThenCapture,
                ledger.Decide(2, "shared"));
        }

        [Test]
        public void DistinctIdsBothCapture()
        {
            var ledger = new SquadCaptureLedger();
            Assert.AreEqual(SquadCaptureDecision.Capture, ledger.Decide(1, "unit-a"));
            ledger.Commit(1, "unit-a");

            Assert.AreEqual(SquadCaptureDecision.Capture, ledger.Decide(2, "unit-b"));
        }
    }

    public sealed class LeaderRowSaveOfflineTests
    {
        [Test]
        public void RestoredLeaderRowIsAdoptedByTheLiveLeaderWithADifferentUnitId()
        {
            var saved = new JobBoard();
            var savedLeader = new FakeWorker(1L, "leader-old") { IsPlayerLeader = true };
            var profile = JobsTestKit.PlayerPriority(saved, savedLeader, JobColumns.ConstructIndex, 2);
            profile.SetByPlayer(JobColumns.HaulIndex, 3);

            var data = saved.Capture();
            data.leaderSaveKey = JobBoard.FindLeaderSaveKey(
                JobsTestKit.Roster(savedLeader, new FakeWorker(2L, "other")));
            Assert.AreEqual("leader-old", data.leaderSaveKey);

            var restored = new JobBoard();
            restored.Restore(data);
            var liveLeader = new FakeWorker(42L, "leader-new") { IsPlayerLeader = true };
            restored.Profiles.GetOrCreate(liveLeader.WorkerId, liveLeader.SaveKey);

            Assert.IsTrue(
                restored.AdoptRestoredLeaderRow(liveLeader.WorkerId, liveLeader.SaveKey),
                "the recorded leader row was not adopted");
            Assert.IsTrue(restored.Profiles.TryGet(liveLeader.WorkerId, out var adopted));
            Assert.AreEqual(2, adopted.Priorities[JobColumns.ConstructIndex]);
            Assert.AreEqual(3, adopted.Priorities[JobColumns.HaulIndex]);
            Assert.IsFalse(restored.Profiles.TryGetPending("leader-old", out _));
            Assert.IsTrue(restored.Profiles.TryGetSaveKey(liveLeader.WorkerId, out var key));
            Assert.AreEqual("leader-new", key);
        }

        [Test]
        public void OldSaveWithoutTheFieldGetsDefaultsAndDoesNotThrow()
        {
            Assert.AreEqual(
                string.Empty,
                new JobBoardSaveData().leaderSaveKey,
                "old saves read the field initializer");

            var saved = new JobBoard();
            var savedLeader = new FakeWorker(1L, "leader-old") { IsPlayerLeader = true };
            JobsTestKit.PlayerPriority(saved, savedLeader, JobColumns.ConstructIndex, 2);
            var data = saved.Capture();
            data.leaderSaveKey = null;

            var restored = new JobBoard();
            Assert.DoesNotThrow(() => restored.Restore(data));

            var liveLeader = new FakeWorker(7L, "live") { IsPlayerLeader = true };
            var fallback = restored.Profiles.GetOrCreate(liveLeader.WorkerId, liveLeader.SaveKey);
            PriorityDefaults.Generate(liveLeader, JobsTestKit.Roster(liveLeader), fallback);
            Assert.IsFalse(restored.AdoptRestoredLeaderRow(liveLeader.WorkerId, liveLeader.SaveKey));
            Assert.AreEqual(0, fallback.Priorities[JobColumns.ConstructIndex]);
            Assert.AreEqual(0, fallback.PlayerSetMask);
        }
    }
}
