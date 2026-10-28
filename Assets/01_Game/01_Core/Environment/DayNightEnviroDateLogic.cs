// DayNightEnviroDateLogic.cs
// Unity-free mapping from the gameplay day number to an Enviro calendar date. Enviro keeps its own date
// ("2026-03-21" in the shipped configuration); that date must be derived from a fixed serialized base every
// push, never from Enviro's current date, or the day count compounds.

#region

using System;

#endregion

namespace Zombera.Environment
{
    /// <summary>A calendar date in the proleptic Gregorian calendar Enviro's realistic mode uses.</summary>
    public readonly struct DayNightCalendarDate
    {
        public DayNightCalendarDate(int year, int month, int day)
        {
            Year = year;
            Month = month;
            Day = day;
        }

        public int Year { get; }
        public int Month { get; }
        public int Day { get; }

        public override string ToString()
        {
            return $"{Year:0000}-{Month:00}-{Day:00}";
        }
    }

    /// <summary>
    ///     Derives Enviro's calendar date from the gameplay day number. Pure: no UnityEngine, no Enviro types.
    /// </summary>
    public static class DayNightEnviroDateLogic
    {
        /// <summary>The shipped Enviro configuration's start date; the default serialized base.</summary>
        public const int DefaultBaseYear = 2026;

        public const int DefaultBaseMonth = 3;
        public const int DefaultBaseDay = 21;

        /// <summary>
        ///     Returns <paramref name="baseDate" /> plus <c>dayNumber - 1</c> whole days. Day 1 is exactly the
        ///     base date, and every call recomputes from the caller's base, so pushing day 366 twice cannot
        ///     advance the result twice.
        /// </summary>
        public static DayNightCalendarDate ComputeDate(DayNightCalendarDate baseDate, int dayNumber)
        {
            var year = Clamp(baseDate.Year, 1, 9999);
            var month = Clamp(baseDate.Month, 1, 12);
            var day = Clamp(baseDate.Day, 1, DateTime.DaysInMonth(year, month));
            var baseDay = new DateTime(year, month, day);

            var daysToAdd = Math.Max(0L, dayNumber - 1L);
            var lastDayOffset = (DateTime.MaxValue.Date - baseDay).Days;
            if (daysToAdd > lastDayOffset) daysToAdd = lastDayOffset;

            var date = baseDay.AddDays(daysToAdd);
            return new DayNightCalendarDate(date.Year, date.Month, date.Day);
        }

        public static DayNightCalendarDate ComputeDate(int baseYear, int baseMonth, int baseDay, int dayNumber)
        {
            return ComputeDate(new DayNightCalendarDate(baseYear, baseMonth, baseDay), dayNumber);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
