// Absolute read-only inputs and the writable E1 output folder. The lab runs inside its git worktree.
using System;
using System.IO;

namespace Zombera.MoneyLab
{
    public static class LabPaths
    {
        /// <summary>Read-only census data that lives only in the live project's artifacts, never in source.</summary>
        public const string HousesPath = @"A:\Zombera\artifacts\grandplan-live\city-houses.json";

        /// <summary>Read-only Crafting lab exports (data inputs, not linked source).</summary>
        public const string CraftingWorktree = @"A:\Zombera\.claude\worktrees\crafting-system-9f2e10";

        public static readonly string RepoRoot = FindRepoRoot();

        public static string ItemValuesPath
        {
            get { return Path.Combine(RepoRoot, "tools", "money", "item-values.json"); }
        }

        public static string OptionsPath
        {
            get
            {
                return Path.Combine(
                    RepoRoot, "Assets", "Resources", "Zombera", "Dialogue", "options.json");
            }
        }

        public static string OutDir
        {
            get { return Path.Combine(RepoRoot, "artifacts", "money", "e1"); }
        }

        /// <summary>E1d diagnostic outputs (beg decline attribution); separate from the gated E1 report.</summary>
        public static string E1dOutDir
        {
            get { return Path.Combine(RepoRoot, "artifacts", "money", "e1d"); }
        }

        private static string FindRepoRoot()
        {
            string fromBinary = WalkUp(AppContext.BaseDirectory);
            if (fromBinary != null)
            {
                return fromBinary;
            }

            string fromCwd = WalkUp(Environment.CurrentDirectory);
            if (fromCwd != null)
            {
                return fromCwd;
            }

            return @"A:\Zombera\.claude\worktrees\money-trade-684a83";
        }

        private static string WalkUp(string start)
        {
            if (string.IsNullOrEmpty(start))
            {
                return null;
            }

            var directory = new DirectoryInfo(start);
            for (int depth = 0; depth < 12 && directory != null; depth++)
            {
                string marker = Path.Combine(
                    directory.FullName, "tools", "offline-world", "money-lab", "Lab");
                if (Directory.Exists(marker))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return null;
        }
    }
}
