using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Zombera.OfflineMelee.P1.Tests
{
    /// <summary>Locations and small LIVE parsers shared by the P1 tests. Read-only.</summary>
    public static class LiveData
    {
        public const string LiveRoot = @"A:\Zombera";

        public static string WorktreeRoot { get; } = FindWorktreeRoot();

        public static string P1Src => Path.Combine(WorktreeRoot, "tools", "offline-melee", "p1", "src");

        public static string CatalogPath =>
            Path.Combine(P1Src, "Assets", "01_Game", "05_Combat", "Management", "CombatSwingCatalog.cs");

        public static string CatalogMeleePath =>
            Path.Combine(P1Src, "Assets", "01_Game", "05_Combat", "Management", "CombatSwingCatalog.Melee.cs");

        public static string RegistryPath =>
            Path.Combine(P1Src, "Assets", "01_Game", "05_Combat", "Visuals", "CombatAttackPresentationRegistry.cs");

        public static string ControllerPath =>
            Path.Combine(LiveRoot, "Assets", "02_Shared", "Animations", "Players", "Player_Default.controller");

        public static string ZombieControllerPath =>
            Path.Combine(LiveRoot, "Assets", "02_Shared", "Animations", "Zombies", "Zombie_Default.controller");

        public static string AnimMetaPath(string clipPath) => Path.Combine(LiveRoot, clipPath + ".meta");

        public static string AnimPath(string clipPath) => Path.Combine(LiveRoot, clipPath);

        private static string FindWorktreeRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                var probe = Path.Combine(directory.FullName, "tools", "offline-melee", "p1", "src");
                if (Directory.Exists(probe)) return directory.FullName;
                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the WT root from " + AppContext.BaseDirectory);
        }

        /// <summary>Parses CombatAttackStyle's persisted ints from the P1 registry source.</summary>
        public static Dictionary<string, int> ParseStyles()
        {
            var text = File.ReadAllText(RegistryPath);
            var start = text.IndexOf("enum CombatAttackStyle", StringComparison.Ordinal);
            if (start < 0) throw new InvalidOperationException("CombatAttackStyle enum not found");
            var open = text.IndexOf('{', start);
            var close = text.IndexOf('}', open);
            if (open < 0 || close < 0) throw new InvalidOperationException("CombatAttackStyle body not found");

            var body = text.Substring(open + 1, close - open - 1);
            var styles = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(body, @"(?m)^\s*([A-Za-z_]\w*)\s*=\s*(\d+)\s*,?\s*$"))
                styles[match.Groups[1].Value] = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            return styles;
        }

        public static string ClipGuid(string clipPath)
        {
            var meta = AnimMetaPath(clipPath);
            if (!File.Exists(meta)) throw new FileNotFoundException("clip meta missing", meta);
            var match = Regex.Match(File.ReadAllText(meta), @"guid:\s*([0-9a-f]{32})");
            if (!match.Success) throw new InvalidOperationException("guid missing in " + meta);
            return match.Groups[1].Value;
        }

        /// <summary>Finds an AnimatorState by m_Name and returns its motion GUID.</summary>
        public static bool TryGetStateClipGuid(string controllerText, string stateName, out string guid)
        {
            var pattern = "m_Name: " + Regex.Escape(stateName)
                          + @"\r?\n(?:(?!m_Name:).)*?m_Motion: \{fileID: -?\d+, guid: ([0-9a-f]{32}), type: \d+\}";
            var match = Regex.Match(controllerText, pattern, RegexOptions.Singleline);
            guid = match.Success ? match.Groups[1].Value : null;
            return match.Success;
        }

        public static double ClipLengthSeconds(string clipPath)
        {
            var text = File.ReadAllText(AnimPath(clipPath));
            return ParseAfter(text, "m_StopTime:") - ParseAfter(text, "m_StartTime:");
        }

        public static double ParseAfter(string text, string marker)
        {
            var match = Regex.Match(text, Regex.Escape(marker) + @"\s*(-?[0-9]+(?:\.[0-9]+)?)");
            if (!match.Success) throw new InvalidOperationException(marker + " not found");
            return double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }
    }
}
