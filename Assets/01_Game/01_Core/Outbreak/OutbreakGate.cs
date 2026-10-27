#region

using System.Globalization;
using UnityEngine;
using Zombera.Environment;

#endregion

namespace Zombera.Systems
{
    /// <summary>Outbreak progression, derived from the in-game day number.</summary>
    public enum OutbreakPhase
    {
        Dormant = 0,
        Incipient = 1,
        Escalating = 2,
        Saturated = 3
    }

    /// <summary>
    ///     Result of <see cref="OutbreakGate.ParseCommandLine" />: the overrides a process command line supplied,
    ///     already sanitised, plus at most one warning describing the first malformed value.
    /// </summary>
    /// <remarks>
    ///     PURE DATA. Parsing never touches the process, Unity, or the gate's state, so an EditMode test can feed
    ///     it any array and assert the result without a player build.
    /// </remarks>
    public readonly struct OutbreakCommandLineOverride
    {
        /// <summary>True when <c>-outbreakStartDay</c> supplied a usable value.</summary>
        public bool HasStartDay { get; }

        /// <summary>Start day clamped to a minimum of 1. Only meaningful when <see cref="HasStartDay" />.</summary>
        public int StartDay { get; }

        /// <summary>True when <c>-outbreakRampDays</c> supplied a usable value.</summary>
        public bool HasRampDays { get; }

        /// <summary>
        ///     Parsed ramp length, untouched by the parser. <see cref="OutbreakGate.RampDays" /> sanitises it
        ///     (NaN maps to the default, values below 1 clamp to 1). Only meaningful when <see cref="HasRampDays" />.
        /// </summary>
        public float RampDays { get; }

        /// <summary>
        ///     Description of the first malformed override value, or <c>null</c> when every recognised flag was
        ///     well-formed. At most one is kept per read, so a command line with several typos logs one warning.
        /// </summary>
        public string Warning { get; }

        /// <summary>True when at least one of the two flags was applied.</summary>
        public bool HasAnyOverride => HasStartDay || HasRampDays;

        public OutbreakCommandLineOverride(
            bool hasStartDay,
            int startDay,
            bool hasRampDays,
            float rampDays,
            string warning)
        {
            HasStartDay = hasStartDay;
            StartDay = startDay;
            HasRampDays = hasRampDays;
            RampDays = rampDays;
            Warning = warning;
        }
    }

    /// <summary>
    ///     Day-gated outbreak switch for zombie spawning. Day 1 is dormant; spawning opens on
    ///     <see cref="OutbreakStartDay" /> (default 2) and ramps to full rate across <see cref="RampDays" />
    ///     (default 4).
    /// </summary>
    /// <remarks>
    ///     DERIVED, NOT A KILL SWITCH. The state is read from <see cref="DayNightController.DayNumber" /> every
    ///     call through a cached instance (re-resolved at most once per second), so a domain reload or a new
    ///     day cannot leave a stale "off" switch behind.
    ///
    ///     FAILS OPEN. A missing clock must not silently delete zombies: with no <see cref="DayNightController" />
    ///     in the scene every caller sees <c>AllowsSpawning == true</c> and a full spawn rate, and one warning
    ///     is logged.
    ///
    ///     GUARDS, NOT NULL RETURNS. Callers must guard at the top of their own entry point. Several call sites
    ///     (debug tools, the region materializer) instantiate a prefab *because* a spawn returned null, so
    ///     gating only at the low level would make them spawn more, not less.
    ///
    ///     COMMAND-LINE OVERRIDE. A player build can start a fresh session with zombies already active via
    ///     <c>-outbreakStartDay &lt;int&gt;</c> and <c>-outbreakRampDays &lt;float&gt;</c>. The process arguments are read
    ///     exactly once per domain, lazily, on the first read through this class; a value assigned through a
    ///     setter after that first read still wins, because the command line is never re-applied. Parsing is pure
    ///     (<see cref="ParseCommandLine" />) so tests can cover it without a process.
    /// </remarks>
    public static partial class OutbreakGate
    {
        public const int DefaultOutbreakStartDay = 2;
        public const float DefaultRampDays = 4f;

        /// <summary>Command-line flag for <see cref="OutbreakStartDay" />; matched case-insensitively.</summary>
        public const string StartDayFlag = "-outbreakStartDay";

        /// <summary>Command-line flag for <see cref="RampDays" />; matched case-insensitively.</summary>
        public const string RampDaysFlag = "-outbreakRampDays";

        private const float ClockResolveIntervalSeconds = 1f;

        private static int _outbreakStartDay = DefaultOutbreakStartDay;
        private static float _rampDays = DefaultRampDays;

        private static bool _commandLineApplied;

        private static DayNightController _clock;
        private static float _nextClockResolveAt;
        private static int _cachedDay = 1;
        private static bool _hasClock;

        private const int NoLoggedState = -1;
        private const int ClosedLoggedState = 0;
        private const int OpenLoggedState = 1;

        private static bool _loggedMissingClock;
        private static int _loggedGateState = NoLoggedState;

        /// <summary>First day on which zombies may spawn. Values below 1 are clamped to 1.</summary>
        /// <remarks>
        ///     The first read through this class consumes <c>-outbreakStartDay &lt;int&gt;</c> from the process
        ///     command line once per domain; <c>0</c> and negatives clamp to 1. Because that read happens only
        ///     once, assigning this property AFTER it still wins - an editor script or test can always override
        ///     the launch argument.
        /// </remarks>
        public static int OutbreakStartDay
        {
            get
            {
                EnsureCommandLineAppliedOnce();
                return _outbreakStartDay;
            }
            set => _outbreakStartDay = Mathf.Max(1, value);
        }

        /// <summary>Days the spawn rate takes to reach full, counted from the start day. Minimum 1.</summary>
        /// <remarks>
        ///     The first read through this class consumes <c>-outbreakRampDays &lt;float&gt;</c> from the process
        ///     command line once per domain; this setter sanitises it (NaN falls back to the default, values below
        ///     1 clamp to 1). Assigning this property AFTER that first read still wins.
        /// </remarks>
        public static float RampDays
        {
            get
            {
                EnsureCommandLineAppliedOnce();
                return _rampDays;
            }
            set => _rampDays = float.IsNaN(value) ? DefaultRampDays : Mathf.Max(1f, value);
        }

        /// <summary>Current in-game day, or 1 while no clock is available.</summary>
        public static int CurrentDay
        {
            get
            {
                ResolveClockIfStale();
                return _cachedDay;
            }
        }

        /// <summary>True when zombie spawning is open for the current day (fail-open without a clock).</summary>
        public static bool AllowsSpawning
        {
            get
            {
                ResolveClockIfStale();
                return !_hasClock || AllowsSpawningOnDay(_cachedDay);
            }
        }

        /// <summary>Outbreak phase for the current day (Saturated, the fail-open state, without a clock).</summary>
        public static OutbreakPhase CurrentPhase
        {
            get
            {
                ResolveClockIfStale();
                return _hasClock ? PhaseForDay(_cachedDay) : OutbreakPhase.Saturated;
            }
        }

        /// <summary>Multiplier for the ambient spawn chance (1 without a clock, 0 while dormant).</summary>
        public static float SpawnRateMultiplier
        {
            get
            {
                ResolveClockIfStale();
                return _hasClock ? SpawnRateMultiplierForDay(_cachedDay) : 1f;
            }
        }

        /// <summary>Day rule behind <see cref="AllowsSpawning" />; pure so tests need no scene.</summary>
        public static bool AllowsSpawningOnDay(int day)
        {
            return day >= OutbreakStartDay;
        }

        /// <summary>Phase for a day using the current settings; pure so tests need no scene.</summary>
        public static OutbreakPhase PhaseForDay(int day)
        {
            return ResolvePhase(day, OutbreakStartDay, RampDays);
        }

        /// <summary>Spawn multiplier for a day using the current settings; pure so tests need no scene.</summary>
        public static float SpawnRateMultiplierForDay(int day)
        {
            return ResolveSpawnRateMultiplier(day, OutbreakStartDay, RampDays);
        }

        /// <summary>Pure phase rule. Dormant before the start day, then Incipient, Escalating, Saturated.</summary>
        public static OutbreakPhase ResolvePhase(int day, int outbreakStartDay, float rampDays)
        {
            var progress = ResolveRampProgress(day, outbreakStartDay, rampDays);

            if (progress <= 0f) return OutbreakPhase.Dormant;
            if (progress < 0.5f) return OutbreakPhase.Incipient;
            if (progress < 1f) return OutbreakPhase.Escalating;
            return OutbreakPhase.Saturated;
        }

        /// <summary>
        ///     Pure rate rule. 0 before the start day, then (day - start + 1) / rampDays clamped to 1, so the
        ///     start day itself is already a trickle rather than a dead day.
        /// </summary>
        public static float ResolveSpawnRateMultiplier(int day, int outbreakStartDay, float rampDays)
        {
            return ResolveRampProgress(day, outbreakStartDay, rampDays);
        }

        /// <summary>
        ///     Scales a forced or nearby-threat catch-up spawn count by the outbreak ramp, rounded up, so a
        ///     day-2 wave is a trickle instead of a burst. Returns 0 while the gate is closed; otherwise the
        ///     result is at least 1 so an open gate can still make progress at a 0.25x rate.
        /// </summary>
        public static int ScaleSpawnCount(int requestedCount, float spawnRateMultiplier)
        {
            if (requestedCount <= 0) return 0;
            if (spawnRateMultiplier <= 0f) return 0;

            return Mathf.Max(1, Mathf.CeilToInt(requestedCount * spawnRateMultiplier));
        }

        /// <summary>
        ///     Logs the resolved gate state once per transition (closed, then open). Safe to call from every
        ///     gated branch: only a state change logs, so the day-2 "outbreak open" line still appears.
        /// </summary>
        /// <remarks>
        ///     A missing clock is not part of the transition: <see cref="ResolveClockIfStale" /> already logs
        ///     its fail-open warning once, so this method stays silent until a clock exists.
        /// </remarks>
        public static void LogResolvedStateOnce(Object context)
        {
            ResolveClockIfStale();

            if (!_hasClock) return;

            if (!AllowsSpawningOnDay(_cachedDay))
            {
                if (!TryClaimGateLogState(ClosedLoggedState)) return;

                Debug.LogWarning(
                    "[OutbreakGate] Outbreak gated: day " + _cachedDay + " < start day " + OutbreakStartDay +
                    " - zombie spawning is blocked (phase " + PhaseForDay(_cachedDay) + ").", context);
                return;
            }

            if (!TryClaimGateLogState(OpenLoggedState)) return;

            Debug.Log(
                "[OutbreakGate] Outbreak open: day " + _cachedDay + ", phase " + PhaseForDay(_cachedDay) +
                ", spawn rate x" + SpawnRateMultiplierForDay(_cachedDay).ToString("0.00") + " (start day " +
                OutbreakStartDay + ", ramp " + RampDays.ToString("0.0") + " days).", context);
        }

        /// <summary>
        ///     Forgets the last logged transition so a new session logs its first resolved state again.
        /// </summary>
        public static void ResetLoggedStateForSession()
        {
            _loggedGateState = NoLoggedState;
        }

        private static bool TryClaimGateLogState(int state)
        {
            if (_loggedGateState == state) return false;

            _loggedGateState = state;
            return true;
        }

        private static float ResolveRampProgress(int day, int outbreakStartDay, float rampDays)
        {
            var startDay = Mathf.Max(1, outbreakStartDay);
            if (day < startDay) return 0f;

            var ramp = float.IsNaN(rampDays) ? DefaultRampDays : Mathf.Max(1f, rampDays);
            return Mathf.Clamp01((day - startDay + 1f) / ramp);
        }

        private static void ResolveClockIfStale()
        {
            EnsureCommandLineAppliedOnce();

            var now = Time.unscaledTime;

            if (_clock != null)
            {
                _cachedDay = _clock.DayNumber;

                if (now < _nextClockResolveAt) return;
            }
            else if (now < _nextClockResolveAt)
            {
                // No clock is cached; the lookup already ran inside this cache window.
                return;
            }

            _nextClockResolveAt = now + ClockResolveIntervalSeconds;
            _clock = Object.FindFirstObjectByType<DayNightController>();

            if (_clock != null)
            {
                _cachedDay = _clock.DayNumber;
                _hasClock = true;
                _loggedMissingClock = false;
                return;
            }

            _hasClock = false;

            if (_loggedMissingClock) return;

            _loggedMissingClock = true;
            Debug.LogWarning(
                "[OutbreakGate] No DayNightController in the loaded scene - outbreak gate failing OPEN at full " +
                "spawn rate until a clock exists.");
        }

        /// <summary>
        ///     Parses outbreak overrides out of a process command-line argument array. Pure: no Unity, no process,
        ///     no gate state - the only inputs are <paramref name="args" /> and the default constants.
        /// </summary>
        /// <remarks>
        ///     Both flags are matched case-insensitively and the LAST occurrence of a flag wins. A recognised flag
        ///     with a missing or non-numeric value is ignored, and the FIRST such problem is reported once through
        ///     <see cref="OutbreakCommandLineOverride.Warning" />. Unrecognised arguments (Unity passes plenty) are
        ///     ignored silently so this can never spam a player log. <c>-outbreakStartDay</c> is clamped to 1 here,
        ///     so <c>0</c> and negatives mean "zombies from the first frame"; <c>-outbreakRampDays</c> is left raw
        ///     for the sanitising <see cref="RampDays" /> setter.
        /// </remarks>
        public static OutbreakCommandLineOverride ParseCommandLine(string[] args)
        {
            var hasStartDay = false;
            var startDay = DefaultOutbreakStartDay;
            var hasRampDays = false;
            var rampDays = DefaultRampDays;
            string warning = null;

            if (args == null)
                return new OutbreakCommandLineOverride(false, startDay, false, rampDays, null);

            for (var i = 0; i < args.Length; i++)
            {
                if (IsFlag(args[i], StartDayFlag))
                {
                    i = ReadStartDay(args, i, ref startDay, ref hasStartDay, ref warning);
                    continue;
                }

                if (IsFlag(args[i], RampDaysFlag))
                    i = ReadRampDays(args, i, ref rampDays, ref hasRampDays, ref warning);
            }

            return new OutbreakCommandLineOverride(hasStartDay, startDay, hasRampDays, rampDays, warning);
        }

        private static void EnsureCommandLineAppliedOnce()
        {
            if (_commandLineApplied) return;

            // Set before applying, so a getter reached from the override log cannot re-enter the parse.
            _commandLineApplied = true;

            ApplyCommandLineOverride(System.Environment.GetCommandLineArgs());
        }

        private static void ApplyCommandLineOverride(string[] args)
        {
            var parsed = ParseCommandLine(args);

            if (parsed.Warning != null)
                Debug.LogWarning("[OutbreakGate] command-line override ignored: " + parsed.Warning);

            if (!parsed.HasAnyOverride) return;

            if (parsed.HasStartDay) OutbreakStartDay = parsed.StartDay;
            if (parsed.HasRampDays) RampDays = parsed.RampDays;

            Debug.Log(
                "[OutbreakGate] command-line override: startDay=" + OutbreakStartDay +
                " rampDays=" + RampDays.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static int ReadStartDay(
            string[] args,
            int index,
            ref int value,
            ref bool hasValue,
            ref string warning)
        {
            if (index + 1 >= args.Length)
            {
                if (warning == null) warning = StartDayFlag + " has no value; ignored.";
                return index;
            }

            var raw = args[index + 1];

            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                if (warning == null) warning = StartDayFlag + " value '" + raw + "' is not an integer; ignored.";
                return index;
            }

            value = Mathf.Max(1, parsed);
            hasValue = true;
            return index + 1;
        }

        private static int ReadRampDays(
            string[] args,
            int index,
            ref float value,
            ref bool hasValue,
            ref string warning)
        {
            if (index + 1 >= args.Length)
            {
                if (warning == null) warning = RampDaysFlag + " has no value; ignored.";
                return index;
            }

            var raw = args[index + 1];

            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                if (warning == null) warning = RampDaysFlag + " value '" + raw + "' is not a number; ignored.";
                return index;
            }

            value = parsed;
            hasValue = true;
            return index + 1;
        }

        private static bool IsFlag(string token, string flag)
        {
            return string.Equals(token, flag, System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
