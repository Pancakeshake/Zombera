#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Globalization;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>VFX state for a GPU A/B run. The ONLY argument that differs between the two captures.</summary>
    public enum VfxAbMode
    {
        On = 0,
        Off = 1
    }

    /// <summary>
    ///     Command-line switches for the built-player VFX A/B driver. Inert unless <c>-zomberaVfxAb=on|off</c> is
    ///     present, so a normal player run is unaffected:
    ///     <c>-zomberaVfxAb=on|off -zomberaVfxAbCapture=&lt;path&gt; [-zomberaVfxAbSeed=N] [-zomberaVfxAbInWorld=soakSeconds]</c>.
    /// </summary>
    public sealed class VfxAbOptions
    {
        public const string ModePrefix = "-zomberaVfxAb=";
        public const string CapturePrefix = "-zomberaVfxAbCapture=";
        public const string SeedPrefix = "-zomberaVfxAbSeed=";
        public const string InWorldPrefix = "-zomberaVfxAbInWorld=";
        public const int DefaultSeed = 20261104;

        public bool Enabled;
        public VfxAbMode Mode;
        public string CapturePath = string.Empty;
        public int Seed = DefaultSeed;

        /// <summary>Stage the scene in the live world under the game camera instead of a private ground plane.</summary>
        public bool InWorld;

        /// <summary>Seconds of rain to wait after it arrives, so road wetness has soaked before capture.</summary>
        public int SoakSeconds;

        public string Error = string.Empty;

        /// <summary>
        ///     Parses the switches. Returns true only when the run is armed; false means "normal player, do nothing".
        ///     A malformed value arms nothing and fills <see cref="Error" /> so the caller can log the reason.
        /// </summary>
        public static bool TryParse(string[] args, out VfxAbOptions options)
        {
            options = new VfxAbOptions();
            if (args == null || args.Length == 0) return false;

            for (var i = 0; i < args.Length; i++)
            {
                if (!TryApply(args[i], options)) return false;
            }

            return options.Enabled;
        }

        private static bool TryApply(string arg, VfxAbOptions options)
        {
            if (string.IsNullOrEmpty(arg)) return true;
            if (arg.StartsWith(ModePrefix, StringComparison.OrdinalIgnoreCase)) return ApplyMode(arg, options);

            if (arg.StartsWith(CapturePrefix, StringComparison.OrdinalIgnoreCase))
            {
                options.CapturePath = TrimValue(arg.Substring(CapturePrefix.Length));
                return true;
            }

            if (arg.StartsWith(SeedPrefix, StringComparison.OrdinalIgnoreCase))
                return TryParseInt(arg, SeedPrefix, options, out options.Seed);

            if (!arg.StartsWith(InWorldPrefix, StringComparison.OrdinalIgnoreCase)) return true;
            options.InWorld = true;
            return TryParseInt(arg, InWorldPrefix, options, out options.SoakSeconds);
        }

        private static bool ApplyMode(string arg, VfxAbOptions options)
        {
            if (!TryParseMode(arg.Substring(ModePrefix.Length), out var mode))
            {
                options.Error = "invalid " + ModePrefix + " value: " + arg;
                return false;
            }

            options.Enabled = true;
            options.Mode = mode;
            return true;
        }

        private static bool TryParseInt(string arg, string prefix, VfxAbOptions options, out int value)
        {
            var text = TrimValue(arg.Substring(prefix.Length));
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return true;
            options.Error = "invalid " + prefix + " value: " + arg;
            return false;
        }

        private static bool TryParseMode(string text, out VfxAbMode mode)
        {
            var value = TrimValue(text);
            if (string.Equals(value, "on", StringComparison.OrdinalIgnoreCase))
            {
                mode = VfxAbMode.On;
                return true;
            }

            if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                mode = VfxAbMode.Off;
                return true;
            }

            mode = VfxAbMode.On;
            return false;
        }

        private static string TrimValue(string text)
        {
            return text == null ? string.Empty : text.Trim().Trim('"');
        }
    }
}
#endif
