// Locates the worktree root from the test binary, so asset-table tests read the REAL assets.
using System;
using System.IO;

namespace Zombera.Specialities.Tests
{
    internal static class RepoPaths
    {
        private const string Marker = @"Assets\01_Game\05_Combat\Weapons";

        public static string WorktreeRoot { get; } = FindWorktreeRoot();

        public static string WeaponDataRoot => Path.Combine(WorktreeRoot, Marker);

        public static string Asset(string relativePath)
        {
            return Path.Combine(WorktreeRoot, relativePath.Replace('/', '\\'));
        }

        private static string FindWorktreeRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, Marker)))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException(
                "Could not find the worktree root (marker " + Marker + ") above " + AppContext.BaseDirectory);
        }
    }
}
