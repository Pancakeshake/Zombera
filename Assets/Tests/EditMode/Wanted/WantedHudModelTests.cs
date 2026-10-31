// Pure tests for the wanted-stars HUD frame: star clamp, 2 Hz flash, law plate countdown and witness bell.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class WantedHudModelTests
    {
        [Test]
        public void Build_NoStatus_IsEmptyButKeepsSquadMax()
        {
            var frame = WantedHudModel.Build(false, default, 3, true, 0.75f);

            Assert.AreEqual(0, frame.FilledStars);
            Assert.IsFalse(frame.RedPhase);
            Assert.IsFalse(frame.Grey);
            Assert.AreEqual(WantedHudPlate.Hidden, frame.Plate);
            Assert.AreEqual(0, frame.PlateMinutes);
            Assert.AreEqual(0, frame.PlateSeconds);
            Assert.IsFalse(frame.ShowWitnessBell);
            Assert.AreEqual(3, frame.SquadMaxStars);
        }

        [Test]
        public void FilledStars_ClampsAboveFiveAndBelowZero()
        {
            var above = WantedHudModel.Build(true, Status(8, WantedPhase.Responding), 0, false, 0f);
            var below = WantedHudModel.Build(true, Status(-3, WantedPhase.Clean), 4, false, 0f);

            Assert.AreEqual(5, above.FilledStars);
            Assert.AreEqual(0, below.FilledStars);
        }

        [TestCase(WantedPhase.Searching, 0f, false)]
        [TestCase(WantedPhase.Searching, 0.25f, true)]
        [TestCase(WantedPhase.Searching, 0.5f, false)]
        [TestCase(WantedPhase.Searching, 0.75f, true)]
        [TestCase(WantedPhase.Cooldown, 0f, false)]
        [TestCase(WantedPhase.Cooldown, 0.25f, true)]
        [TestCase(WantedPhase.Cooldown, 0.5f, false)]
        [TestCase(WantedPhase.Cooldown, 0.75f, true)]
        public void RedPhase_TogglesEveryQuarterSecond(WantedPhase phase, float clockSeconds, bool expected)
        {
            var frame = WantedHudModel.Build(true, Status(2, phase), 2, false, clockSeconds);

            Assert.AreEqual(expected, frame.RedPhase);
        }

        [Test]
        public void RedPhase_NegativeClockCountsAsZero()
        {
            var frame = WantedHudModel.Build(true, Status(2, WantedPhase.Searching), 2, false, -0.25f);

            Assert.IsFalse(frame.RedPhase);
        }

        [Test]
        public void RedPhase_RequiresStarsAndFlashPhase()
        {
            var noStars = WantedHudModel.Build(true, Status(0, WantedPhase.Searching), 0, false, 0.25f);
            var responding = WantedHudModel.Build(true, Status(3, WantedPhase.Responding), 3, false, 0.25f);

            Assert.IsFalse(noStars.RedPhase);
            Assert.IsFalse(responding.RedPhase);
        }

        [Test]
        public void Gone_BeatsResponding_WithStarsKeptAndNoFlash()
        {
            var gone = WantedHudModel.Build(
                true,
                Status(4, WantedPhase.Responding, PolicePresence.Gone, 45f),
                0,
                false,
                0.25f);
            var goneSearching = WantedHudModel.Build(
                true,
                Status(4, WantedPhase.Searching, PolicePresence.Gone),
                0,
                false,
                0.25f);

            Assert.AreEqual(4, gone.FilledStars);
            Assert.IsTrue(gone.Grey);
            Assert.AreEqual(WantedHudPlate.NoLaw, gone.Plate);
            Assert.IsFalse(gone.RedPhase);
            Assert.AreEqual(0, gone.PlateMinutes);
            Assert.AreEqual(0, gone.PlateSeconds);
            Assert.IsFalse(goneSearching.RedPhase);
            Assert.AreEqual(WantedHudPlate.NoLaw, goneSearching.Plate);
        }

        [TestCase(45.0f, 0, 45)]
        [TestCase(44.01f, 0, 45)]
        [TestCase(60.0f, 1, 0)]
        [TestCase(125.5f, 2, 6)]
        [TestCase(0.0f, 0, 0)]
        [TestCase(-10.0f, 0, 0)]
        public void Countdown_RoundsArrivalUpIntoMinutesAndSeconds(float arrival, int minutes, int seconds)
        {
            var frame = WantedHudModel.Build(
                true,
                Status(3, WantedPhase.Responding, PolicePresence.Normal, arrival),
                3,
                false,
                0f);

            Assert.AreEqual(WantedHudPlate.PoliceCountdown, frame.Plate);
            Assert.AreEqual(minutes, frame.PlateMinutes);
            Assert.AreEqual(seconds, frame.PlateSeconds);
        }

        [Test]
        public void Pursuit_ShowsNoPlate()
        {
            var frame = WantedHudModel.Build(
                true,
                Status(3, WantedPhase.Pursuit, PolicePresence.Normal, 45f),
                3,
                false,
                0.25f);

            Assert.AreEqual(WantedHudPlate.Hidden, frame.Plate);
            Assert.AreEqual(0, frame.PlateMinutes);
            Assert.AreEqual(0, frame.PlateSeconds);
            Assert.IsFalse(frame.RedPhase);
        }

        [TestCase(1, true, true)]
        [TestCase(1, false, false)]
        [TestCase(0, true, false)]
        [TestCase(0, false, false)]
        public void Bell_NeedsPendingReportAndVisibleWitness(int pendingReports, bool witnessVisible, bool expected)
        {
            var frame = WantedHudModel.Build(
                true,
                Status(2, WantedPhase.Responding, PolicePresence.Normal, 45f, pendingReports),
                2,
                witnessVisible,
                0f);

            Assert.AreEqual(expected, frame.ShowWitnessBell);
        }

        [Test]
        public void SquadMax_ClampsAndNeverDropsBelowFilledStars()
        {
            var high = WantedHudModel.Build(true, Status(2, WantedPhase.Clean), 9, false, 0f);
            var low = WantedHudModel.Build(true, Status(0, WantedPhase.Clean), -2, false, 0f);
            var raised = WantedHudModel.Build(true, Status(4, WantedPhase.Clean), 1, false, 0f);
            var kept = WantedHudModel.Build(true, Status(2, WantedPhase.Clean), 3, false, 0f);
            var noStatus = WantedHudModel.Build(false, default, 9, false, 0f);

            Assert.AreEqual(5, high.SquadMaxStars);
            Assert.AreEqual(0, low.SquadMaxStars);
            Assert.AreEqual(4, raised.SquadMaxStars);
            Assert.AreEqual(3, kept.SquadMaxStars);
            Assert.AreEqual(5, noStatus.SquadMaxStars);
        }

        private static WantedStatus Status(
            int stars,
            WantedPhase phase,
            PolicePresence presence = PolicePresence.Normal,
            float arrival = 0f,
            int pendingReports = 0)
        {
            var status = default(WantedStatus);
            status.Stars = stars;
            status.Phase = phase;
            status.Presence = presence;
            status.ArrivalRemaining = arrival;
            status.PendingReports = pendingReports;
            return status;
        }
    }
}
