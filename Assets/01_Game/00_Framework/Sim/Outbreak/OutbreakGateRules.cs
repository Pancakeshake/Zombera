// OutbreakGateRules.cs — Pure Unity-free outbreak gate math & state shared by Zombera.Sim and Unity's OutbreakGate facade.

using System;
using Zombera.Sim;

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
    ///     Result of <see cref="OutbreakGateRules.ParseCommandLine" /> / <c>OutbreakGate.ParseCommandLine</c>:
    ///     the overrides a process command line supplied, already sanitised, plus at most one warning.
    /// </summary>
    public readonly struct OutbreakCommandLineOverride
    {
        public bool HasStartDay { get; }
        public int StartDay { get; }
        public bool HasRampDays { get; }
        public float RampDays { get; }
        public string Warning { get; }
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
    ///     Pure day-gated outbreak rules and schedule state with zero UnityEngine references.
    ///     Unity's <c>OutbreakGate</c> delegates its pure arithmetic and start/ramp state here so offline
    ///     hosts and Unity share one authoritative implementation.
    /// </summary>
    public static class OutbreakGateRules
    {
        public const int DefaultOutbreakStartDay = 2;
        public const float DefaultRampDays = 4f;

        private static int _outbreakStartDay = DefaultOutbreakStartDay;
        private static float _rampDays = DefaultRampDays;
        private static OutbreakScheduleSource _scheduleSource = OutbreakScheduleSource.Legacy;
        private static int _testOverrideStartDay;
        private static bool _scheduleApplied;
        private static int _appliedRequestedStartDay;
        private static OutbreakScheduleSource _appliedRequestedSource;
        private static int _appliedCommandLineStartDay;

        public static int OutbreakStartDay
        {
            get => _outbreakStartDay;
            set => _outbreakStartDay = SimMath.Max(1, value);
        }

        public static float RampDays
        {
            get => _rampDays;
            set => _rampDays = float.IsNaN(value) ? DefaultRampDays : SimMath.Max(1f, value);
        }

        public static OutbreakScheduleSource ScheduleSource
        {
            get => _scheduleSource;
            set => _scheduleSource = value;
        }

        public static int TestOverrideStartDay => _testOverrideStartDay;
        public static int GraceDays => SimMath.Max(0, _outbreakStartDay - 1);

        public static bool AllowsSpawningOnDay(int day) => day >= _outbreakStartDay;
        public static bool IsGracePeriodOnDay(int day) => day < _outbreakStartDay;
        public static int DaysUntilOutbreakOnDay(int day) => SimMath.Max(0, _outbreakStartDay - day);
        public static OutbreakPhase PhaseForDay(int day) => ResolvePhase(day, _outbreakStartDay, _rampDays);
        public static float SpawnRateMultiplierForDay(int day) => ResolveSpawnRateMultiplier(day, _outbreakStartDay, _rampDays);

        public static OutbreakPhase ResolvePhase(int day, int outbreakStartDay, float rampDays)
        {
            var progress = ResolveRampProgress(day, outbreakStartDay, rampDays);
            if (progress <= 0f) return OutbreakPhase.Dormant;
            if (progress < 0.5f) return OutbreakPhase.Incipient;
            if (progress < 1f) return OutbreakPhase.Escalating;
            return OutbreakPhase.Saturated;
        }

        public static float ResolveSpawnRateMultiplier(int day, int outbreakStartDay, float rampDays) =>
            ResolveRampProgress(day, outbreakStartDay, rampDays);

        public static float ResolveOutbreakProgress(int day, float dayFraction01, int outbreakStartDay, float rampDays)
        {
            var startDay = SimMath.Max(1, outbreakStartDay);
            if (day < startDay) return 0f;
            var fraction = float.IsNaN(dayFraction01) ? 0f : SimMath.Clamp01(dayFraction01);
            var ramp = float.IsNaN(rampDays) ? DefaultRampDays : SimMath.Max(1f, rampDays);
            return SimMath.Clamp01((day - startDay + fraction) / ramp);
        }

        public static int ScaleSpawnCount(int requestedCount, float spawnRateMultiplier)
        {
            if (requestedCount <= 0 || spawnRateMultiplier <= 0f) return 0;
            return SimMath.Max(1, SimMath.CeilToInt(requestedCount * spawnRateMultiplier));
        }

        public static void SetTestOverrideStartDay(int day)
        {
            var previous = _testOverrideStartDay;
            _testOverrideStartDay = day > 0 ? day : 0;
            if (_testOverrideStartDay == previous || !_scheduleApplied) return;
            if (_testOverrideStartDay > 0)
                ApplySchedule(_appliedRequestedStartDay, _appliedRequestedSource, _appliedCommandLineStartDay);
        }

        public static void ApplySchedule(int startDay, OutbreakScheduleSource source, int commandLineStartDay)
        {
            _scheduleApplied = true;
            _appliedRequestedStartDay = startDay;
            _appliedRequestedSource = source;
            _appliedCommandLineStartDay = commandLineStartDay;

            var resolved = OutbreakSchedule.ResolveStartDay(
                startDay, source, commandLineStartDay, _testOverrideStartDay, out var resolvedSource);
            OutbreakStartDay = resolved;
            _scheduleSource = resolvedSource;
        }

        public static void ResetDefaults()
        {
            _outbreakStartDay = DefaultOutbreakStartDay;
            _rampDays = DefaultRampDays;
            _scheduleSource = OutbreakScheduleSource.Legacy;
            _testOverrideStartDay = 0;
            _scheduleApplied = false;
            _appliedRequestedStartDay = 0;
            _appliedRequestedSource = OutbreakScheduleSource.Legacy;
            _appliedCommandLineStartDay = 0;
        }

        private static float ResolveRampProgress(int day, int outbreakStartDay, float rampDays)
        {
            var startDay = SimMath.Max(1, outbreakStartDay);
            if (day < startDay) return 0f;
            var ramp = float.IsNaN(rampDays) ? DefaultRampDays : SimMath.Max(1f, rampDays);
            return SimMath.Clamp01((day - startDay + 1f) / ramp);
        }
    }
}
