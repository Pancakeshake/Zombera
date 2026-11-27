#region

using System;

#endregion

namespace Zombera.Environment
{
    public readonly struct DayNightAdvanceResult
    {
        public DayNightAdvanceResult(float hour, int dayNumber, float deltaGameHours)
            : this(hour, dayNumber, deltaGameHours, DayNightClockLogic.ToAbsoluteHours(hour, dayNumber))
        {
        }

        public DayNightAdvanceResult(float hour, int dayNumber, float deltaGameHours, double absoluteHours)
        {
            Hour = hour;
            DayNumber = dayNumber;
            DeltaGameHours = deltaGameHours;
            AbsoluteHours = absoluteHours;
        }

        public float Hour { get; }
        public int DayNumber { get; }

        /// <summary>
        ///     Unrounded game hours since day 1 00:00. The next <see cref="DayNightClockLogic.Advance(double, float, float, float)" />
        ///     must resume from this, not from <see cref="Hour" />: casting the hour to float every frame is what
        ///     lost ~34 s over seven game hours at 30 Hz.
        /// </summary>
        public double AbsoluteHours { get; }

        /// <summary>Game hours the frame actually advanced; 0 while paused and never wrapped at midnight.</summary>
        public float DeltaGameHours { get; }
    }

    public readonly struct DayNightTickResult
    {
        public DayNightTickResult(int lastWholeHour, TimeOfDayPhase phase, bool hourChanged, bool phaseChanged)
        {
            LastWholeHour = lastWholeHour;
            Phase = phase;
            HourChanged = hourChanged;
            PhaseChanged = phaseChanged;
        }

        public int LastWholeHour { get; }
        public TimeOfDayPhase Phase { get; }
        public bool HourChanged { get; }
        public bool PhaseChanged { get; }
    }

    /// <summary>
    ///     Pure clock arithmetic: no UnityEngine dependency, so the offline console harness can link this file
    ///     directly and the EditMode tests need no scene.
    /// </summary>
    public static class DayNightClockLogic
    {
        private const double HoursPerDay = 24.0;

        public static float NormalizeHour(float hour)
        {
            return WrapHour(hour);
        }

        /// <summary>Converts the public (hour, day) pair to the <see cref="DayNightAdvanceResult.AbsoluteHours" /> seam.</summary>
        public static double ToAbsoluteHours(float hour, int dayNumber)
        {
            return (dayNumber - 1.0) * HoursPerDay + hour;
        }

        /// <summary>
        ///     Advances the clock by <paramref name="unscaledDeltaTime" /> seconds, rolling every whole day the
        ///     delta contains instead of at most one.
        /// </summary>
        /// <remarks>
        ///     A long hitch must not lose a day. The day count is derived by division and floor rather than a
        ///     single <c>if</c>, so a delta of 49 game hours advances two whole days, and a negative scale
        ///     (slow-motion rewind) rolls backwards with the same arithmetic. The reported
        ///     <see cref="DayNightAdvanceResult.DeltaGameHours" /> stays unwrapped, which is what the published
        ///     clock delta needs.
        /// </remarks>
        public static DayNightAdvanceResult Advance(float currentHour, int dayNumber, float unscaledDeltaTime, float timeScale,
            float realSecondsPerGameDay)
        {
            return Advance(ToAbsoluteHours(currentHour, dayNumber), unscaledDeltaTime, timeScale, realSecondsPerGameDay);
        }

        /// <summary>
        ///     High-precision overload for a clock owner that keeps <see cref="DayNightAdvanceResult.AbsoluteHours" />
        ///     between frames. Rebuilding the double from a float hour every frame reintroduces the rounding this avoids.
        /// </summary>
        public static DayNightAdvanceResult Advance(double absoluteHours, float unscaledDeltaTime, float timeScale,
            float realSecondsPerGameDay)
        {
            var safeSecondsPerGameDay = Math.Max(1f, realSecondsPerGameDay);
            var deltaGameHours = (double)unscaledDeltaTime * timeScale * HoursPerDay / safeSecondsPerGameDay;
            return FromAbsoluteHours(absoluteHours + deltaGameHours, (float)deltaGameHours);
        }

        private static DayNightAdvanceResult FromAbsoluteHours(double absoluteHours, float deltaGameHours)
        {
            var daysAdvanced = (int)Math.Floor(absoluteHours / HoursPerDay);
            var nextHour = (float)(absoluteHours - daysAdvanced * HoursPerDay);

            // Float rounding can only land on the upper bound; treat it as the start of the next day.
            if (nextHour >= 24f)
            {
                nextHour = 0f;
                daysAdvanced++;
            }

            return new DayNightAdvanceResult(nextHour, daysAdvanced + 1, deltaGameHours, absoluteHours);
        }

        public static TimeOfDayPhase GetPhase(float hour)
        {
            return hour switch
            {
                >= 5f and < 7f => TimeOfDayPhase.Dawn,
                >= 7f and < 18f => TimeOfDayPhase.Day,
                >= 18f and < 21f => TimeOfDayPhase.Dusk,
                _ => TimeOfDayPhase.Night
            };
        }

        public static DayNightTickResult Tick(float currentHour, TimeOfDayPhase currentPhase, int lastWholeHour)
        {
            var wholeHour = (int)Math.Floor(currentHour);
            var nextLastWholeHour = lastWholeHour;
            var hourChanged = false;
            if (wholeHour != lastWholeHour)
            {
                nextLastWholeHour = wholeHour;
                hourChanged = true;
            }

            var phase = GetPhase(currentHour);
            var phaseChanged = phase != currentPhase;
            return new DayNightTickResult(nextLastWholeHour, phase, hourChanged, phaseChanged);
        }

        public static string FormatHour(float hour)
        {
            var wrappedHour = WrapHour(hour);
            var wholeHour = (int)Math.Floor(wrappedHour);
            var minute = (int)Math.Floor((wrappedHour - wholeHour) * 60f);
            return $"{wholeHour:00}:{minute:00}";
        }

        private static float WrapHour(float hour)
        {
            return (float)(hour - HoursPerDay * Math.Floor(hour / HoursPerDay));
        }
    }
}
