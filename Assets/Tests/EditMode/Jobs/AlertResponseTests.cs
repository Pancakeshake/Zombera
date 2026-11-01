// Ruling 2: per-member AlertResponse (FallBack default, Fight opt-in), the pure fall-back decision and
// hysteresis, and the WorkerBrain Alert branches (paused claim never walked to, one Stop at the end).
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class AlertResponseTests
    {
        [Test]
        public void DefaultResponseIsFallBack()
        {
            Assert.AreEqual(AlertResponse.FallBack, new MemberJobProfile().AlertResponse);
            Assert.AreEqual(0, (int)AlertResponse.FallBack);
            Assert.AreEqual(1, (int)AlertResponse.Fight);
        }

        [Test]
        public void FightSurvivesTheSaveRoundTrip()
        {
            var board = new JobBoard();
            var worker = new FakeWorker(1L, "mara");
            var profile = JobsTestKit.Profile(board, worker);
            profile.AlertResponse = AlertResponse.Fight;

            var data = board.Capture();
            Assert.AreEqual(AlertResponse.Fight, data.profiles[0].alertResponse);

            var restored = new JobBoard();
            restored.Restore(data);
            Assert.IsTrue(restored.Profiles.TryGetPending("mara", out var restoredProfile));
            Assert.AreEqual(AlertResponse.Fight, restoredProfile.AlertResponse);
        }

        [Test]
        public void OldSaveWithoutTheFieldReadsFallBack()
        {
            var data = new JobBoardSaveData();
            data.profiles.Add(new MemberProfileSaveEntry { saveKey = "old" });

            var restored = new JobBoard();
            restored.Restore(data);

            Assert.IsTrue(restored.Profiles.TryGetPending("old", out var profile));
            Assert.AreEqual(AlertResponse.FallBack, profile.AlertResponse);
        }

        [TestCase(ThreatPosture.Calm, AlertResponse.FallBack, false, false, false, false, false, false)]
        [TestCase(ThreatPosture.Wary, AlertResponse.FallBack, false, false, false, false, false, false)]
        [TestCase(ThreatPosture.Alert, AlertResponse.Fight, false, false, false, false, false, false)]
        [TestCase(ThreatPosture.Alert, AlertResponse.FallBack, true, false, false, false, false, false)]
        [TestCase(ThreatPosture.Alert, AlertResponse.FallBack, false, false, false, true, false, false)]
        [TestCase(ThreatPosture.Alert, AlertResponse.FallBack, false, false, false, false, true, false)]
        [TestCase(ThreatPosture.Alert, AlertResponse.FallBack, false, true, false, false, false, false)]
        [TestCase(ThreatPosture.Alert, AlertResponse.FallBack, false, false, false, false, false, true)]
        [TestCase(ThreatPosture.Alert, AlertResponse.FallBack, false, true, true, false, false, true)]
        public void ShouldFallBackRows(
            ThreatPosture posture,
            AlertResponse response,
            bool onOrders,
            bool hasClaim,
            bool claimPaused,
            bool held,
            bool controlled,
            bool expected)
        {
            Assert.AreEqual(
                expected,
                AlertFallbackRules.ShouldFallBack(posture, response, onOrders, hasClaim, claimPaused, held, controlled));
        }

        [Test]
        public void FightNeverFallsBackEvenWithoutAClaim()
        {
            Assert.IsFalse(AlertFallbackRules.ShouldFallBack(
                ThreatPosture.Alert, AlertResponse.Fight, false, false, false, false, false));
        }

        [Test]
        public void HysteresisStartsBeyondEightAndStopsInsideFour()
        {
            Assert.IsFalse(AlertFallbackRules.ShouldStartMove(4f));
            Assert.IsFalse(AlertFallbackRules.ShouldStartMove(8f));
            Assert.IsTrue(AlertFallbackRules.ShouldStartMove(8.01f));
            Assert.IsTrue(AlertFallbackRules.ShouldStand(4f));
            Assert.IsFalse(AlertFallbackRules.ShouldStand(4.01f));

            // Stationary inside the 4-8 m band: no move. Moving inside it: keep going until 4 m.
            Assert.IsFalse(AlertFallbackRules.ShouldMove(false, 6f));
            Assert.IsTrue(AlertFallbackRules.ShouldMove(true, 6f));
            Assert.IsTrue(AlertFallbackRules.ShouldMove(false, 9f));
            Assert.IsFalse(AlertFallbackRules.ShouldMove(true, 3f));
        }

        [Test]
        public void ReissueIsLimitedToOnePerSecond()
        {
            Assert.IsTrue(AlertFallbackRules.MayReissue(10f, -1f));
            Assert.IsFalse(AlertFallbackRules.MayReissue(10.5f, 10f));
            Assert.IsFalse(AlertFallbackRules.MayReissue(10.99f, 10f));
            Assert.IsTrue(AlertFallbackRules.MayReissue(11f, 10f));
        }

        [Test]
        public void PausedClaimHoldsInsteadOfWalkingToIt()
        {
            // Response Fight: no fall back, but the paused claim must not be walked to.
            Assert.AreEqual(WorkerBrainAction.HoldPosition, WorkerBrainRules.AlertMove(true, false));
            Assert.AreEqual(WorkerBrainAction.FallBack, WorkerBrainRules.AlertMove(true, true));
            Assert.AreEqual(WorkerBrainAction.None, WorkerBrainRules.AlertMove(false, false));
            Assert.AreEqual(WorkerBrainAction.FallBack, WorkerBrainRules.AlertMove(false, true));
        }

        [Test]
        public void AlertExitResumesAClaimAndOnlyStopsAnIssuedClaimlessFallback()
        {
            Assert.AreEqual(
                WorkerBrainAction.ResumeClaim,
                WorkerBrainRules.AlertExit(true, true, true, false));
            Assert.AreEqual(
                WorkerBrainAction.ResumeClaim,
                WorkerBrainRules.AlertExit(true, true, false, false),
                "a claim resumes even when no move was issued");
            Assert.AreEqual(
                WorkerBrainAction.Stop,
                WorkerBrainRules.AlertExit(false, true, true, false));
            Assert.AreEqual(
                WorkerBrainAction.None,
                WorkerBrainRules.AlertExit(false, true, true, true),
                "cancelled by an order during Alert: never Stop a Follow move");
            Assert.AreEqual(
                WorkerBrainAction.None,
                WorkerBrainRules.AlertExit(false, true, false, false),
                "nothing was issued, so nothing is cancelled");
            Assert.AreEqual(
                WorkerBrainAction.None,
                WorkerBrainRules.AlertExit(false, false, true, false));
        }
    }
}
