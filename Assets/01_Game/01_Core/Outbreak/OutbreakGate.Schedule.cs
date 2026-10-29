// OutbreakGate.Schedule.cs
// Read-only schedule view over OutbreakGate.OutbreakStartDay. Split out of OutbreakGate.cs so the gate keeps
// exactly one clock: this file never stores the current day, it records only where that day came from.
//
// COMMAND LINE ALWAYS WINS, THEN AN EDITOR/TEST OVERRIDE. ApplySchedule is the single entry point a
// session uses; it re-applies the -outbreakStartDay override (already parsed once per domain by
// OutbreakGate) and reports CommandLine, or reports TestOverride for a day set through
// SetTestOverrideStartDay.

using UnityEngine;

namespace Zombera.Systems
{
    public static partial class OutbreakGate
    {
        private static OutbreakScheduleSource _scheduleSource = OutbreakScheduleSource.Legacy;
        private static int _commandLineStartDay;
        private static bool _commandLineStartDayResolved;

        // An Editor/test override only: game code never sets it in a player build. It is a static, so a
        // play-mode domain reload clears it; the editor helper restores it from SessionState instead.
        private static int _testOverrideStartDay;

        // What the session asked for, remembered so a mid-session override can re-resolve the same request.
        private static bool _scheduleApplied;
        private static int _appliedRequestedStartDay;
        private static OutbreakScheduleSource _appliedRequestedSource;
        private static int _appliedCommandLineStartDay;

        /// <summary>Where the current <see cref="OutbreakStartDay" /> came from.</summary>
        public static OutbreakScheduleSource ScheduleSource => _scheduleSource;

        /// <summary>
        ///     The Editor/test override currently in force, or 0 when none is set. Set it through
        ///     <see cref="SetTestOverrideStartDay" />; it never survives a player build on its own.
        /// </summary>
        public static int TestOverrideStartDay => _testOverrideStartDay;

        /// <summary>
        ///     Forces <see cref="OutbreakStartDay" /> to <paramref name="day" /> for this session only (a value
        ///     of 0 or less turns the override off). When a session schedule is already applied and the override
        ///     is switched on, the schedule is re-resolved immediately so the new day takes effect and
        ///     <see cref="ScheduleSource" /> reports <see cref="OutbreakScheduleSource.TestOverride" />.
        /// </summary>
        /// <remarks>
        ///     CLEARING MID-SESSION DOES NOT RESTORE THE ROLL. Turning the override off only stops it from
        ///     applying to the next <see cref="ApplySchedule" />; the day already in force stays until a new
        ///     session calls ApplySchedule, so a test cannot silently un-start an outbreak that has begun.
        /// </remarks>
        public static void SetTestOverrideStartDay(int day)
        {
            var previous = _testOverrideStartDay;
            _testOverrideStartDay = day > 0 ? day : 0;

            if (_testOverrideStartDay == previous || !_scheduleApplied) return;

            // Only switching the override on re-resolves; clearing leaves the applied day in place (see above).
            if (_testOverrideStartDay > 0)
                ApplySchedule(_appliedRequestedStartDay, _appliedRequestedSource, _appliedCommandLineStartDay);
        }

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
        ///     An Editor/test override set through <see cref="SetTestOverrideStartDay" /> is applied between the
        ///     command line and the requested day.
        /// </summary>
        public static void ApplySchedule(int startDay, OutbreakScheduleSource source, int commandLineStartDay)
        {
            // Apply the launch override first so a first-ever read through the gate cannot overwrite it later.
            EnsureCommandLineAppliedOnce();

            // Remember the session's request so SetTestOverrideStartDay can re-resolve it mid-session.
            _scheduleApplied = true;
            _appliedRequestedStartDay = startDay;
            _appliedRequestedSource = source;
            _appliedCommandLineStartDay = commandLineStartDay;

            var resolved = OutbreakSchedule.ResolveStartDay(
                startDay, source, commandLineStartDay, _testOverrideStartDay, out var resolvedSource);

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
