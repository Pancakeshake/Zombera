#region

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
    /// </remarks>
    public static class OutbreakGate
    {
        public const int DefaultOutbreakStartDay = 2;
        public const float DefaultRampDays = 4f;

        private const float ClockResolveIntervalSeconds = 1f;

        private static int _outbreakStartDay = DefaultOutbreakStartDay;
        private static float _rampDays = DefaultRampDays;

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
        public static int OutbreakStartDay
        {
            get => _outbreakStartDay;
            set => _outbreakStartDay = Mathf.Max(1, value);
        }

        /// <summary>Days the spawn rate takes to reach full, counted from the start day. Minimum 1.</summary>
        public static float RampDays
        {
            get => _rampDays;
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
    }
}
