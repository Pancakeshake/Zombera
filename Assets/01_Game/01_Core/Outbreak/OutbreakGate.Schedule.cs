// OutbreakGate.Schedule.cs
// Read-only schedule view over OutbreakGate.OutbreakStartDay. Split out of OutbreakGate.cs so the gate keeps
// exactly one clock: this file never stores a day of its own, it records only where that day came from.
//
// COMMAND LINE ALWAYS WINS. ApplySchedule is the single entry point a session uses; it re-applies the
// -outbreakStartDay override (already parsed once per domain by OutbreakGate) and reports CommandLine.

using UnityEngine;

namespace Zombera.Systems
{
    public static partial class OutbreakGate
    {
        private static OutbreakScheduleSource _scheduleSource = OutbreakScheduleSource.Legacy;
        private static int _commandLineStartDay;
        private static bool _commandLineStartDayResolved;

        /// <summary>Where the current <see cref="OutbreakStartDay" /> came from.</summary>
        public static OutbreakScheduleSource ScheduleSource => _scheduleSource;

        /// <summary>Calm days between day 1 and the outbreak: <c>OutbreakStartDay - 1</c>, never negative.</summary>
        public static int GraceDays => Mathf.Max(0, OutbreakStartDay - 1);

        /// <summary>
        ///     True while the current day is before <see cref="OutbreakStartDay" />. Mirrors
        ///     <see cref="AllowsSpawning" /> and fails open (false) without a clock, because the rest of the gate
        ///     is already spawning at full rate in that state.
        /// </summary>
        public static bool IsGracePeriod
        {
            get
            {
                ResolveClockIfStale();
                return _hasClock && _cachedDay < OutbreakStartDay;
            }
        }

        /// <summary>Whole days until the outbreak opens, 0 on and after the start day (0 without a clock).</summary>
        public static int DaysUntilOutbreak
        {
            get
            {
                ResolveClockIfStale();
                return _hasClock ? Mathf.Max(0, OutbreakStartDay - _cachedDay) : 0;
            }
        }

        /// <summary>Pure grace rule for an explicit day; used by the read API and by EditMode tests.</summary>
        public static bool IsGracePeriodOnDay(int day)
        {
            return day < OutbreakStartDay;
        }

        /// <summary>Pure countdown for an explicit day: <c>max(0, start - day)</c>.</summary>
        public static int DaysUntilOutbreakOnDay(int day)
        {
            return Mathf.Max(0, OutbreakStartDay - day);
        }

        /// <summary>
        ///     Applies a session's start day, honouring <c>-outbreakStartDay</c> exactly as the gate already does.
        ///     A usable command-line value always wins and reports <see cref="OutbreakScheduleSource.CommandLine" />.
        /// </summary>
        public static void ApplySchedule(int startDay, OutbreakScheduleSource source)
        {
            ApplySchedule(startDay, source, ResolveCommandLineStartDay());
        }

        /// <summary>
        ///     Same rule with the command-line day supplied by the caller (0 = none). The two-argument overload
        ///     reads the process arguments; this overload keeps the precedence testable without a player build.
        /// </summary>
        public static void ApplySchedule(int startDay, OutbreakScheduleSource source, int commandLineStartDay)
        {
            // Apply the launch override first so a first-ever read through the gate cannot overwrite it later.
            EnsureCommandLineAppliedOnce();

            var resolved = OutbreakSchedule.ResolveStartDay(
                startDay, source, commandLineStartDay, out var resolvedSource);

            OutbreakStartDay = resolved;
            _scheduleSource = resolvedSource;
            ResetLoggedStateForSession();
        }

        private static int ResolveCommandLineStartDay()
        {
            if (_commandLineStartDayResolved) return _commandLineStartDay;

            _commandLineStartDayResolved = true;
            var parsed = ParseCommandLine(System.Environment.GetCommandLineArgs());
            _commandLineStartDay = parsed.HasStartDay ? parsed.StartDay : 0;
            return _commandLineStartDay;
        }
    }
}
