using System;
using System.Globalization;
using System.IO;

namespace Zombera.BuildingGenLab
{
    /// <summary>Parsed command line. Bad input throws and the entry point maps it to exit code 2.</summary>
    public sealed class Options
    {
        public int Seeds { get; private set; } = 40;
        public int SeedStart { get; private set; } = 1;
        public string ConfigFilter { get; private set; }
        public string OutDir { get; private set; }
        public string AssetsDir { get; private set; }
        public bool NoFrames { get; private set; }
        public bool FailuresOnly { get; private set; }
        public bool ControlsOnly { get; private set; }
        public bool Stress { get; private set; }
        public bool Dump { get; private set; }

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                switch (arg)
                {
                    case "--seeds":
                        options.Seeds = ParseInt(Next(args, ref i, arg), arg, allowZero: true);
                        break;
                    case "--seed-start":
                        options.SeedStart = ParseInt(Next(args, ref i, arg), arg, allowZero: false);
                        break;
                    case "--config":
                        options.ConfigFilter = Next(args, ref i, arg);
                        break;
                    case "--out":
                        options.OutDir = Next(args, ref i, arg);
                        break;
                    case "--assets":
                        options.AssetsDir = Next(args, ref i, arg);
                        break;
                    case "--no-frames":
                        options.NoFrames = true;
                        break;
                    case "--failures-only":
                        options.FailuresOnly = true;
                        break;
                    case "--controls-only":
                        options.ControlsOnly = true;
                        break;
                    case "--stress":
                        options.Stress = true;
                        break;
                    case "--dump":
                        options.Dump = true;
                        break;
                    default:
                        throw new ArgumentException("Unknown argument: " + arg);
                }
            }

            if (string.IsNullOrWhiteSpace(options.ConfigFilter))
                options.ConfigFilter = null;
            return options;
        }

        public string ResolveOutDir(string repoRoot)
        {
            if (!string.IsNullOrWhiteSpace(OutDir))
                return Path.GetFullPath(OutDir);
            var stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmss", CultureInfo.InvariantCulture);
            return Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "offline-world", "building-gen-lab",
                "out", stamp + "Z-p" + Environment.ProcessId));
        }

        public static string FindRepoRoot(string start)
        {
            var current = Path.GetFullPath(start);
            while (!string.IsNullOrWhiteSpace(current))
            {
                if (Directory.Exists(Path.Combine(current, "Assets", "02_Shared")) ||
                    Directory.Exists(Path.Combine(current, ".git")) ||
                    File.Exists(Path.Combine(current, ".git")))
                    return current;
                var parent = Directory.GetParent(current);
                if (parent == null)
                    break;
                current = parent.FullName;
            }

            throw new DirectoryNotFoundException(
                "Could not find the repo root (no Assets/02_Shared or .git above " + start + ").");
        }

        public string ResolveAssets(string repoRoot)
        {
            var requested = string.IsNullOrWhiteSpace(AssetsDir)
                ? Path.Combine(repoRoot, "Assets")
                : Path.GetFullPath(AssetsDir);
            if (!Directory.Exists(Path.Combine(requested, "02_Shared")))
                throw new DirectoryNotFoundException("Assets directory has no 02_Shared folder: " + requested);
            return requested;
        }

        private static int ParseInt(string value, string option, bool allowZero)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                throw new ArgumentException(option + " must be an integer.");
            if (parsed < 0 || (!allowZero && parsed == 0))
                throw new ArgumentException(option + " must be " + (allowZero ? "non-negative" : "positive") + ".");
            return parsed;
        }

        private static string Next(string[] args, ref int index, string option)
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException("Missing value for " + option);
            index++;
            return args[index];
        }
    }
}
