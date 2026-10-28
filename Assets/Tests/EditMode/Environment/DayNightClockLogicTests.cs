// DayNightClockLogicTests.cs
// EditMode coverage for the Unity-free clock arithmetic: multi-day rolls, the unwrapped published delta and the
// midnight wrap. No scene and no MonoBehaviour is instantiated.

using NUnit.Framework;
using Zombera.Environment;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class DayNightClockLogicTests
    {
        private const float Tolerance = 1e-5f;

        [Test]
        public void Advance_MultiDayDelta_RollsEveryWholeDay()
        {
            // 23:00 + 49 game hours = 72 hours = three whole days, landing on day 4 at 00:00.
            var result = DayNightClockLogic.Advance(23f, 1, 49f, 1f, 24f);

            Assert.AreEqual(0f, result.Hour, Tolerance);
            Assert.AreEqual(4, result.DayNumber);
            Assert.AreEqual(49f, result.DeltaGameHours, Tolerance);
        }

        [Test]
        public void Advance_ExactMidnight_RollsOneDay()
        {
            var result = DayNightClockLogic.Advance(23.5f, 7, 0.5f, 1f, 24f);

            Assert.AreEqual(0f, result.Hour, Tolerance);
            Assert.AreEqual(8, result.DayNumber);
        }

        [Test]
        public void Advance_TenWholeDays_DoesNotLoseDays()
        {
            var result = DayNightClockLogic.Advance(6f, 1, 240f, 1f, 24f);

            Assert.AreEqual(6f, result.Hour, Tolerance);
            Assert.AreEqual(11, result.DayNumber);
            Assert.AreEqual(240f, result.DeltaGameHours, Tolerance);
        }

        [Test]
        public void Advance_OneThousandDays_DoesNotLoseDays()
        {
            var result = DayNightClockLogic.Advance(12f, 1, 24000f, 1f, 24f);

            Assert.AreEqual(12f, result.Hour, Tolerance);
            Assert.AreEqual(1001, result.DayNumber);
        }

        [Test]
        public void Advance_DeltaAcrossMidnight_StaysUnwrapped()
        {
            var result = DayNightClockLogic.Advance(23f, 3, 2f, 1f, 24f);

            Assert.AreEqual(1f, result.Hour, Tolerance);
            Assert.AreEqual(4, result.DayNumber);
            Assert.AreEqual(2f, result.DeltaGameHours, Tolerance);
        }

        [Test]
        public void Advance_PausedAtZeroTimeScale_AdvancesNothing()
        {
            var result = DayNightClockLogic.Advance(10f, 5, 100f, 0f, 24f);

            Assert.AreEqual(10f, result.Hour, Tolerance);
            Assert.AreEqual(5, result.DayNumber);
            Assert.AreEqual(0f, result.DeltaGameHours, Tolerance);
        }

        [Test]
        public void Advance_LargeFrameDelta_UsesConfiguredDayLength()
        {
            // 1200 s per day: a 60 s frame with scale 1 is 1.2 game hours.
            var result = DayNightClockLogic.Advance(22f, 2, 60f, 1f, 1200f);

            Assert.AreEqual(23.2f, result.Hour, 1e-4f);
            Assert.AreEqual(2, result.DayNumber);
            Assert.AreEqual(1.2f, result.DeltaGameHours, 1e-4f);
        }

        [Test]
        public void NormalizeHour_WrapsFullDaysAndNegatives()
        {
            Assert.AreEqual(0f, DayNightClockLogic.NormalizeHour(24f), Tolerance);
            Assert.AreEqual(1f, DayNightClockLogic.NormalizeHour(25f), Tolerance);
            Assert.AreEqual(23f, DayNightClockLogic.NormalizeHour(-1f), Tolerance);
        }
    }
}
