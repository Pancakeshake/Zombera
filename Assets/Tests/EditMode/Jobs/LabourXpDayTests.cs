// Labour XP falloff: per worker, owner and game day, reset at the day rollover.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class LabourXpDayTests
    {
        [Test]
        public void ThresholdsAreSettings()
        {
            var ledger = new XpLedger();
            Assert.AreEqual(12f, ledger.DiminishAfterHours, 0.0001f);
            Assert.AreEqual(16f, ledger.DiminishHardAfterHours, 0.0001f);

            var board = new JobBoard();
            board.LabourXpHalfAfterHours = 10f;
            board.LabourXpQuarterAfterHours = 20f;
            Assert.AreEqual(10f, board.LabourXpHalfAfterHours, 0.0001f);
            Assert.AreEqual(20f, board.LabourXpQuarterAfterHours, 0.0001f);

            board.LabourXpHalfAfterHours = -1f;
            board.LabourXpQuarterAfterHours = -1f;
            Assert.AreEqual(0f, board.LabourXpHalfAfterHours, 0.0001f);
            Assert.AreEqual(0f, board.LabourXpQuarterAfterHours, 0.0001f);
        }

        [Test]
        public void MustDetectControlPaysLessThanTheFlatRate()
        {
            var ledger = new XpLedger();
            var total = 0f;
            for (var tick = 0; tick < 18; tick++)
            {
                total += ledger.Award(1L, 7L, 1f, 60f);
            }

            Assert.AreEqual(2320f, total, 0.0001f);
            Assert.Less(total, 18f * 160f);
        }

        [Test]
        public void RolloverResetsTheCounters()
        {
            var ledger = new XpLedger();
            ledger.SetGameDay(1);
            for (var tick = 0; tick < 16; tick++)
            {
                ledger.Award(1L, 7L, 1f, 60f);
            }

            Assert.AreEqual(40f, ledger.Award(1L, 7L, 1f, 60f), 0.0001f);

            ledger.SetGameDay(2);
            Assert.AreEqual(160f, ledger.Award(1L, 7L, 1f, 60f), 0.0001f);
            Assert.AreEqual(1f, ledger.HoursWorked(1L, 7L), 0.0001f);

            ledger.SetGameDay(2);
            Assert.AreEqual(160f, ledger.Award(1L, 7L, 1f, 60f), 0.0001f);
            Assert.AreEqual(2f, ledger.HoursWorked(1L, 7L), 0.0001f);
        }

        [Test]
        public void LoadMidDayKeepsTheRemainingCurve()
        {
            var ledger = new XpLedger();
            ledger.SetGameDay(5);
            for (var tick = 0; tick < 14; tick++)
            {
                ledger.Award(1L, 7L, 1f, 60f);
            }

            ledger.Clear();
            Assert.AreEqual(160f, ledger.Award(1L, 7L, 1f, 60f), 0.0001f);

            for (var tick = 0; tick < 11; tick++)
            {
                ledger.Award(1L, 7L, 1f, 60f);
            }

            ledger.SetGameDay(5);
            Assert.AreEqual(80f, ledger.Award(1L, 7L, 1f, 60f), 0.0001f);

            ledger.SetGameDay(6);
            Assert.AreEqual(160f, ledger.Award(1L, 7L, 1f, 60f), 0.0001f);
        }

        [Test]
        public void OtherOwnersKeepTheirOwnCounters()
        {
            var ledger = new XpLedger();
            ledger.SetGameDay(1);
            for (var tick = 0; tick < 13; tick++)
            {
                ledger.Award(1L, 7L, 1f, 60f);
            }

            Assert.AreEqual(160f, ledger.Award(1L, 8L, 1f, 60f), 0.0001f);
        }

        [Test]
        public void FourHundredHourProof()
        {
            var target = SkillXpCost.CumulativeXp(100);

            var newRealHours = RealHours(HoursToReach(new XpLedger(), target));
            var oldLedger = new XpLedger();
            oldLedger.DiminishAfterHours = 4f;
            oldLedger.DiminishHardAfterHours = 8f;
            var oldRealHours = RealHours(HoursToReach(oldLedger, target));

            TestContext.WriteLine("New curve real hours: " + newRealHours.ToString("F2"));
            TestContext.WriteLine("Old falloff real hours: " + oldRealHours.ToString("F2"));

            Assert.That(newRealHours, Is.InRange(390f, 410f));
            Assert.Greater(oldRealHours, 600f);
        }

        private static int HoursToReach(XpLedger ledger, float target)
        {
            var totalXp = 0f;
            var workedHours = 0;
            for (var day = 1; totalXp < target; day++)
            {
                ledger.SetGameDay(day);
                for (var hour = 0; hour < 12 && totalXp < target; hour++)
                {
                    totalXp += ledger.Award(1L, 7L, 1f, 60f);
                    workedHours++;
                }
            }

            return workedHours;
        }

        private static float RealHours(int workedGameHours) =>
            workedGameHours * 1200f / 24f / 3600f;
    }
}
