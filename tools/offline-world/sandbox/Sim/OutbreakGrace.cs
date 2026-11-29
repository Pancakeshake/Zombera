// OutbreakGrace.cs — brief 58's `--outbreak-grace off|auto|<days>`. EVERY `HAS_OUTBREAK_SCHEDULE`
// directive lives in this file: a tree whose Assets tree predates OutbreakSchedule.cs still compiles the
// flag, keeps the default run byte-identical to the golden, and fails a non-off value with a clear error.
//
// off (default): touch nothing. auto: roll 7..14 grace days from the world seed (source Rolled).
// <days> 0..60: explicit grace days (source Saved). startDay = StartDayForGrace(graceDays) = 1 + grace.

using System;
using System.Globalization;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    internal static class OutbreakGrace
    {
        public const string Off = "off";
        public const string Auto = "auto";
        public const int MinDays = 0;
        public const int MaxDays = 60;

        /// <summary>True for the default `--outbreak-grace off`, the only value that touches no product state.</summary>
        public static bool IsOff(SandboxOptions options)
        {
            return string.Equals(options?.OutbreakGrace ?? Off, Off, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     Fails a non-off value on a tree without the linked schedule. The parser calls this, so the error
        ///     appears for EVERY command mode (`--selftest`, `--check-golden`, ...), not only a simulation run.
        /// </summary>
        public static void EnsureSupported(string mode)
        {
            if (string.Equals(mode ?? Off, Off, StringComparison.OrdinalIgnoreCase)) return;
#if !HAS_OUTBREAK_SCHEDULE
            throw new ArgumentException(NeedsSchedule);
#endif
        }

        /// <summary>
        ///     The effective first outbreak day: <see cref="OutbreakStep.DefaultStartDay" /> for off, otherwise
        ///     the day implied by the rolled or explicit grace length. A bad value is an argument error.
        /// </summary>
        public static int ResolveStartDay(SandboxOptions options, int seed)
        {
            var mode = (options?.OutbreakGrace ?? Off).Trim();
            if (mode.Equals(Off, StringComparison.OrdinalIgnoreCase)) return OutbreakStep.DefaultStartDay;
            if (!mode.Equals(Auto, StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(mode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) ||
                    days < MinDays || days > MaxDays)
                {
                    throw new ArgumentException("--outbreak-grace expects off, auto or " + MinDays + ".." +
                                                MaxDays + " days, got '" + mode + "'");
                }

                return ResolveDays(options, days);
            }

            return ResolveAuto(options, seed);
        }

        private static int ResolveDays(SandboxOptions options, int days)
        {
#if HAS_OUTBREAK_SCHEDULE
            options.OutbreakGraceDays = days;
            return Remember(OutbreakSchedule.StartDayForGrace(days), OutbreakScheduleSource.Saved);
#else
            throw new ArgumentException(NeedsSchedule);
#endif
        }

        private static int ResolveAuto(SandboxOptions options, int seed)
        {
#if HAS_OUTBREAK_SCHEDULE
            var days = OutbreakSchedule.RollGraceDays(seed,
                OutbreakSchedule.DefaultMinGraceDays, OutbreakSchedule.DefaultMaxGraceDays);
            options.OutbreakGraceDays = days;
            return Remember(OutbreakSchedule.StartDayForGrace(days), OutbreakScheduleSource.Rolled);
#else
            throw new ArgumentException(NeedsSchedule);
#endif
        }

#if HAS_OUTBREAK_SCHEDULE
        private const int NoCommandLineOverride = 0;
        private static OutbreakScheduleSource _source = OutbreakScheduleSource.Legacy;

        private static int Remember(int startDay, OutbreakScheduleSource source)
        {
            _source = source;
            return startDay;
        }

        /// <summary>Puts the resolved day on the gate. The caller also stamps each city's OutbreakStep.</summary>
        public static void Apply(int startDay)
        {
            OutbreakGateRules.ApplySchedule(startDay, _source, NoCommandLineOverride);
        }

        /// <summary>
        ///     Returns the gate to the legacy day-2 start, so a later run in the same process (a seed sweep,
        ///     a selftest, the scenario runner) cannot inherit this run's grace period.
        /// </summary>
        public static void Restore()
        {
            _source = OutbreakScheduleSource.Legacy;
            OutbreakGateRules.ApplySchedule(OutbreakStep.DefaultStartDay, OutbreakScheduleSource.Legacy,
                NoCommandLineOverride);
        }
#else
        private const string NeedsSchedule =
            "--outbreak-grace needs Assets\\01_Game\\01_Core\\Outbreak\\OutbreakSchedule.cs " +
            "(not in this tree; use --source-root)";

        /// <summary>No schedule linked in this tree; ResolveStartDay has already rejected a non-off value.</summary>
        public static void Apply(int startDay)
        {
        }

        /// <summary>No schedule linked in this tree, so there is no gate value to restore.</summary>
        public static void Restore()
        {
        }
#endif
    }
}
