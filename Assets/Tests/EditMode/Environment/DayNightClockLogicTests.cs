// DayNightClockLogicTests.cs
// EditMode coverage for the Unity-free clock arithmetic: multi-day rolls, the unwrapped published delta and the
// midnight wrap. No scene and no MonoBehaviour is instantiated.

using System;
using NUnit.Framework;
using Zombera.Environment;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class DayNightClockLogicTests
    {
        private const float Tolerance = 1e-5f;
        private const float ThirtyHzDelta = 1f / 30f;
        private const float RealSecondsPerGameDay = 1200f;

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

        [Test]
        public void Advance_AbsoluteHours_ThirtyDaysAtThirtyHz_DoesNotDrift()
        {
            const int frames = 30 * 1200 * 30;
            var absolute = DayNightClockLogic.ToAbsoluteHours(8f, 1);
            var expected = absolute + frames * (double)ThirtyHzDelta * 24.0 / RealSecondsPerGameDay;

            for (var i = 0; i < frames; i++)
                absolute = DayNightClockLogic.Advance(absolute, ThirtyHzDelta, 1f, RealSecondsPerGameDay).AbsoluteHours;

            // The float-hour path drifted ~1055 s here; double accumulation must stay in the millisecond range.
            Assert.That(Math.Abs(absolute - expected) * 3600.0, Is.LessThan(0.01));
        }

        [Test]
        public void Advance_AbsoluteHours_SevenGameHoursAcrossMidnight_RollsOnce()
        {
            const int frames = 7 * 1200 * 30 / 24;
            var absolute = DayNightClockLogic.ToAbsoluteHours(20f, 5);
            var expected = absolute + frames * (double)ThirtyHzDelta * 24.0 / RealSecondsPerGameDay;
            DayNightAdvanceResult result = default;

            for (var i = 0; i < frames; i++)
            {
                result = DayNightClockLogic.Advance(absolute, ThirtyHzDelta, 1f, RealSecondsPerGameDay);
                absolute = result.AbsoluteHours;
            }

            Assert.AreEqual(6, result.DayNumber);
            Assert.That(result.Hour, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(Math.Abs(result.AbsoluteHours - expected) * 3600.0, Is.LessThan(0.01));
        }

        [Test]
        public void Advance_AbsoluteHours_NegativeScale_RollsBackwards()
        {
            const int frames = 2 * 1200 * 30 / 24;
            var absolute = DayNightClockLogic.ToAbsoluteHours(1f, 5);
            DayNightAdvanceResult result = default;

            for (var i = 0; i < frames; i++)
            {
                result = DayNightClockLogic.Advance(absolute, ThirtyHzDelta, -1f, RealSecondsPerGameDay);
                absolute = result.AbsoluteHours;
            }

            Assert.AreEqual(4, result.DayNumber);
            Assert.That(result.Hour, Is.EqualTo(23f).Within(1e-4f));
            Assert.That(result.DeltaGameHours, Is.LessThan(0f));
        }

        [Test]
        public void Advance_AbsoluteHours_ZeroScale_HoldsTheFraction()
        {
            var absolute = DayNightClockLogic.ToAbsoluteHours(12.345678f, 3);
            var result = DayNightClockLogic.Advance(absolute, 100f, 0f, RealSecondsPerGameDay);

            Assert.AreEqual(absolute, result.AbsoluteHours);
            Assert.AreEqual(0f, result.DeltaGameHours);
        }

        [Test]
        public void ToAbsoluteHours_SaveRestore_KeepsTheClockContinuous()
        {
            var absolute = DayNightClockLogic.ToAbsoluteHours(23.5f, 3);
            var advanced = DayNightClockLogic.Advance(absolute, 75f, 1f, RealSecondsPerGameDay); // 1.5 game hours
            Assert.AreEqual(4, advanced.DayNumber);
            Assert.That(advanced.Hour, Is.EqualTo(1f).Within(Tolerance));

            // The save provider persists only the public (float hour, int day) pair.
            var restored = DayNightClockLogic.ToAbsoluteHours(advanced.Hour, advanced.DayNumber);
            Assert.That(restored, Is.EqualTo(advanced.AbsoluteHours).Within(2e-6));

            var next = DayNightClockLogic.Advance(restored, 0f, 1f, RealSecondsPerGameDay);
            Assert.AreEqual(advanced.Hour, next.Hour);
            Assert.AreEqual(advanced.DayNumber, next.DayNumber);
        }
    }
}
