#region

using System;

#endregion

namespace Zombera.Environment
{
    public readonly struct DayNightAdvanceResult
    {
        public DayNightAdvanceResult(float hour, int dayNumber, float deltaGameHours)
        {
            Hour = hour;
            DayNumber = dayNumber;
            DeltaGameHours = deltaGameHours;
        }

        public float Hour { get; }
        public int DayNumber { get; }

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
            var safeSecondsPerGameDay = Math.Max(1f, realSecondsPerGameDay);
            var deltaGameHours = unscaledDeltaTime * timeScale * 24f / safeSecondsPerGameDay;
            var totalHours = (double)currentHour + deltaGameHours;

            var daysAdvanced = (int)Math.Floor(totalHours / HoursPerDay);
            var nextHour = (float)(totalHours - daysAdvanced * HoursPerDay);

            // Float rounding can only land on the upper bound; treat it as the start of the next day.
            if (nextHour >= 24f)
            {
                nextHour = 0f;
                daysAdvanced++;
            }

            return new DayNightAdvanceResult(nextHour, dayNumber + daysAdvanced, deltaGameHours);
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
