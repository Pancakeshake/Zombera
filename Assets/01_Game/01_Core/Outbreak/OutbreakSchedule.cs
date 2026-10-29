// OutbreakSchedule.cs
// Pure schedule behind the outbreak grace period: a deterministic per-world-seed roll of 7-14 calm days,
// and the start-day arithmetic built on it. Unity-free on purpose so popsim2d and the EditMode tests link
// exactly the rule the game runs.
//
// THE GATE STAYS THE ONLY CLOCK. This file owns no state: OutbreakGate.OutbreakStartDay remains the single
// value every system reads, and a session only chooses its value through ApplySchedule.

using System;

namespace Zombera.Systems
{
    /// <summary>Where the current <see cref="OutbreakGate.OutbreakStartDay" /> came from.</summary>
    public enum OutbreakScheduleSource
    {
        /// <summary>A save made before the grace roll existed: the legacy day-2 start.</summary>
        Legacy = 0,

        /// <summary>A fresh world session rolled 7-14 grace days from the world seed.</summary>
        Rolled = 1,

        /// <summary>A loaded save supplied the start day.</summary>
        Saved = 2,

        /// <summary><c>-outbreakStartDay</c> overrode every other source.</summary>
        CommandLine = 3,

        /// <summary>
        ///     An Editor/test override set through <see cref="OutbreakGate.SetTestOverrideStartDay" />; never set
        ///     in a player build by game code.
        /// </summary>
        TestOverride = 4
    }

    /// <summary>
    ///     Pure grace-day roll and start-day rules. <see cref="RollGraceDays" /> is deterministic for a given
    ///     world seed and fixed salt, inclusive of both range ends, and never touches Unity or the process.
    /// </summary>
    public static class OutbreakSchedule
    {
        /// <summary>Default calm days before the outbreak opens (the plan's 1-2 weeks).</summary>
        public const int DefaultMinGraceDays = 7;

        /// <summary>Default upper end of the calm period.</summary>
        public const int DefaultMaxGraceDays = 14;

        /// <summary>
        ///     Fixed salt mixed into every roll. Changing it re-rolls every existing world's schedule, so it is
        ///     deliberately a constant rather than a per-session value.
        /// </summary>
        public const ulong GraceSalt = 0x9E3779B97F4A7C15UL;

        /// <summary>
        ///     Rolls the grace days for a world seed, inclusive of <paramref name="min" /> and
        ///     <paramref name="max" />. Inverted bounds are swapped and a negative minimum clamps to 0, so a bad
        ///     inspector value can never produce a negative start day.
        /// </summary>
        public static int RollGraceDays(int worldSeed, int min, int max)
        {
            NormalizeRange(min, max, out var low, out var high);

            var state = unchecked((ulong)(uint)worldSeed) ^ GraceSalt;
            var span = (ulong)((long)high - low + 1);
            return low + (int)(Mix(state) % span);
        }

        /// <summary>The first outbreak day for a grace length: day 1 is always normal life, so 7-14 days is day 8-15.</summary>
        public static int StartDayForGrace(int graceDays)
        {
            return 1 + (graceDays > 0 ? graceDays : 0);
        }

        /// <summary>
        ///     Start day restored from a save. A zero field means the save predates the grace roll and keeps the
        ///     legacy start day instead of re-rolling, which would un-start an outbreak already in progress.
        /// </summary>
        public static int ResolveSavedStartDay(int savedStartDay, int legacyStartDay)
        {
            return savedStartDay > 0 ? savedStartDay : Math.Max(1, legacyStartDay);
        }

        /// <summary>Source that belongs to a restored start day: <see cref="OutbreakScheduleSource.Saved" /> or legacy.</summary>
        public static OutbreakScheduleSource ResolveSavedSource(int savedStartDay)
        {
            return savedStartDay > 0 ? OutbreakScheduleSource.Saved : OutbreakScheduleSource.Legacy;
        }

        /// <summary>
        ///     Precedence rule: a usable command-line day always wins and reports
        ///     <see cref="OutbreakScheduleSource.CommandLine" />; otherwise the requested start day and source
        ///     are kept and the day is clamped to at least 1.
        /// </summary>
        /// <remarks>
        ///     Kept for every caller that has no test override (the shipped default): it delegates to the
        ///     overload below with <paramref name="testOverrideStartDay" /> = 0, so a run without an override
        ///     resolves exactly as it always has.
        /// </remarks>
        public static int ResolveStartDay(
            int requestedStartDay,
            OutbreakScheduleSource requestedSource,
            int commandLineStartDay,
            out OutbreakScheduleSource source)
        {
            return ResolveStartDay(
                requestedStartDay, requestedSource, commandLineStartDay, 0, out source);
        }

        /// <summary>
        ///     Same precedence with an Editor/test override: command line (&gt; 0) wins and reports
        ///     <see cref="OutbreakScheduleSource.CommandLine" />; otherwise the test override (&gt; 0) reports
        ///     <see cref="OutbreakScheduleSource.TestOverride" />; otherwise the requested day and source are
        ///     kept and the day is clamped to at least 1. Pure and Unity-free so popsim links the same rule.
        /// </summary>
        public static int ResolveStartDay(
            int requestedStartDay,
            OutbreakScheduleSource requestedSource,
            int commandLineStartDay,
            int testOverrideStartDay,
            out OutbreakScheduleSource source)
        {
            if (commandLineStartDay > 0)
            {
                source = OutbreakScheduleSource.CommandLine;
                return commandLineStartDay;
            }

            if (testOverrideStartDay > 0)
            {
                source = OutbreakScheduleSource.TestOverride;
                return testOverrideStartDay;
            }

            source = requestedSource;
            return Math.Max(1, requestedStartDay);
        }

        private static void NormalizeRange(int min, int max, out int low, out int high)
        {
            if (min > max)
            {
                var swap = min;
                min = max;
                max = swap;
            }

            low = min < 0 ? 0 : min;
            high = max < low ? low : max;
        }

        /// <summary>SplitMix64 finalizer: a fixed, well-distributed mapping from seed to bucket.</summary>
        private static ulong Mix(ulong value)
        {
            unchecked
            {
                value ^= value >> 30;
                value *= 0xBF58476D1CE4E5B9UL;
                value ^= value >> 27;
                value *= 0x94D049BB133111EBUL;
                value ^= value >> 31;
                return value;
            }
        }
    }
}
