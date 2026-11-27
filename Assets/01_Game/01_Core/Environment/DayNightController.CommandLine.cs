// DayNightController.CommandLine.cs
// Pure command-line parsing for the world clock: -worldStartDay <int> and -worldStartHour <float>.
// Deliberately Unity-free so an EditMode/offline test can feed it an argument array with no scene and no
// process. DayNightController applies the result once, in Start, and a save restore always wins.

#region

using System.Globalization;

#endregion

namespace Zombera.Environment
{
    /// <summary>
    ///     Result of <see cref="DayNightStartCommandLine.Parse" />: the overrides a process command line
    ///     supplied, already sanitised, plus at most one warning describing the first malformed value.
    /// </summary>
    public readonly struct DayNightStartOverride
    {
        /// <summary>True when <c>-worldStartDay</c> supplied a usable value.</summary>
        public bool HasDay { get; }

        /// <summary>Start day clamped to a minimum of 1. Only meaningful when <see cref="HasDay" />.</summary>
        public int Day { get; }

        /// <summary>True when <c>-worldStartHour</c> supplied a usable value.</summary>
        public bool HasHour { get; }

        /// <summary>Start hour clamped to 0-24. Only meaningful when <see cref="HasHour" />.</summary>
        public float Hour { get; }

        /// <summary>
        ///     Description of the first malformed override value, or <c>null</c> when every recognised flag was
        ///     well-formed. At most one is kept so a command line with several typos logs one warning.
        /// </summary>
        public string Warning { get; }

        /// <summary>True when at least one of the two flags was applied.</summary>
        public bool HasAnyOverride => HasDay || HasHour;

        public DayNightStartOverride(bool hasDay, int day, bool hasHour, float hour, string warning)
        {
            HasDay = hasDay;
            Day = day;
            HasHour = hasHour;
            Hour = hour;
            Warning = warning;
        }
    }

    /// <summary>
    ///     Parses <c>-worldStartDay &lt;int&gt;</c> and <c>-worldStartHour &lt;float&gt;</c> out of a process
    ///     command-line argument array.
    /// </summary>
    /// <remarks>
    ///     Both flags are matched case-insensitively and the LAST occurrence of a flag wins. Values are parsed
    ///     with the invariant culture, so <c>6.5</c> is a number and <c>6,5</c> is not, whatever culture the
    ///     machine runs under. A recognised flag with a missing or non-numeric value is ignored, and the FIRST
    ///     such problem is reported once through <see cref="DayNightStartOverride.Warning" />; unrecognised
    ///     arguments (Unity passes plenty) are ignored silently. The day clamps to at least 1; the hour clamps
    ///     to 0-24, where 24 is midnight of the same day and is normalised to 0 by the controller.
    /// </remarks>
    public static class DayNightStartCommandLine
    {
        /// <summary>Command-line flag for the starting day; matched case-insensitively.</summary>
        public const string DayFlag = "-worldStartDay";

        /// <summary>Command-line flag for the starting hour; matched case-insensitively.</summary>
        public const string HourFlag = "-worldStartHour";

        /// <summary>The day a fresh session starts on when no flag is supplied.</summary>
        public const int DefaultDay = 1;

        /// <summary>Lowest accepted hour.</summary>
        public const float MinHour = 0f;

        /// <summary>Highest accepted hour; 24 is midnight of the same day.</summary>
        public const float MaxHour = 24f;

        /// <summary>
        ///     Parses the two start-clock overrides. Pure: no Unity, no process, no controller state - the only
        ///     input is <paramref name="args" />.
        /// </summary>
        public static DayNightStartOverride Parse(string[] args)
        {
            var hasDay = false;
            var day = DefaultDay;
            var hasHour = false;
            var hour = MinHour;
            string warning = null;

            if (args == null)
                return new DayNightStartOverride(false, day, false, hour, null);

            for (var i = 0; i < args.Length; i++)
            {
                if (IsFlag(args[i], DayFlag))
                {
                    i = ReadDay(args, i, ref day, ref hasDay, ref warning);
                    continue;
                }

                if (IsFlag(args[i], HourFlag))
                    i = ReadHour(args, i, ref hour, ref hasHour, ref warning);
            }

            return new DayNightStartOverride(hasDay, day, hasHour, hour, warning);
        }

        private static int ReadDay(
            string[] args,
            int index,
            ref int value,
            ref bool hasValue,
            ref string warning)
        {
            if (index + 1 >= args.Length)
            {
                if (warning == null) warning = DayFlag + " has no value; ignored.";
                return index;
            }

            var raw = args[index + 1];

            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                if (warning == null) warning = DayFlag + " value '" + raw + "' is not an integer; ignored.";
                return index;
            }

            value = parsed < DefaultDay ? DefaultDay : parsed;
            hasValue = true;
            return index + 1;
        }

        private static int ReadHour(
            string[] args,
            int index,
            ref float value,
            ref bool hasValue,
            ref string warning)
        {
            if (index + 1 >= args.Length)
            {
                if (warning == null) warning = HourFlag + " has no value; ignored.";
                return index;
            }

            var raw = args[index + 1];

            if (!TryParseHour(raw, out var parsed))
            {
                if (warning == null) warning = HourFlag + " value '" + raw + "' is not a number; ignored.";
                return index;
            }

            value = ClampHour(parsed);
            hasValue = true;
            return index + 1;
        }

        private static bool TryParseHour(string raw, out float parsed)
        {
            // NaN and the infinities parse with NumberStyles.Float but are not usable clock values.
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
                   !float.IsNaN(parsed) &&
                   !float.IsInfinity(parsed);
        }

        private static float ClampHour(float hour)
        {
            if (hour < MinHour) return MinHour;
            if (hour > MaxHour) return MaxHour;
            return hour;
        }

        private static bool IsFlag(string token, string flag)
        {
            return string.Equals(token, flag, System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
