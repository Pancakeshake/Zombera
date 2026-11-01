// Scope: locate the stage/live root from the test source file, so v3p tests also work with every
// ZOMBERA_* harness variable unset (the Unity Editor sets none of them).
using System;
using System.IO;

namespace Zombera.Audio.Tests
{
    internal static class SfxStagePaths
    {
        public static string Root(string sourceFile)
        {
            var directory = SourceDirectory(sourceFile);
            while (directory != null)
            {
                if (IsRoot(directory.FullName)) return directory.FullName;
                directory = directory.Parent;
            }

            var mapping = System.Environment.GetEnvironmentVariable("ZOMBERA_SFX_MAPPING");
            if (!string.IsNullOrEmpty(mapping) && File.Exists(mapping))
            {
                var fromMapping = Path.GetDirectoryName(Path.GetFullPath(mapping));
                if (fromMapping != null && IsRoot(fromMapping)) return fromMapping;
            }

            var configured = System.Environment.GetEnvironmentVariable("ZOMBERA_ROOT");
            if (!string.IsNullOrEmpty(configured) && IsRoot(configured)) return Path.GetFullPath(configured);

            var current = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (current != null)
            {
                if (IsRoot(current.FullName)) return current.FullName;
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the stage root from " + sourceFile);
        }

        public static string ManifestPath(string sourceFile)
        {
            return Path.Combine(Root(sourceFile), "Assets", "Editor", "Audio", "sfx-manifest.json");
        }

        public static string MappingPath(string sourceFile)
        {
            return Path.Combine(Root(sourceFile), "mapping.md");
        }

        public static string AudioRoot(string sourceFile)
        {
            return Path.Combine(Root(sourceFile), "Assets", "01_Game", "00_Framework", "Audio");
        }

        private static DirectoryInfo SourceDirectory(string sourceFile)
        {
            if (string.IsNullOrEmpty(sourceFile)) return new DirectoryInfo(Directory.GetCurrentDirectory());
            var full = Path.IsPathRooted(sourceFile) ? sourceFile : Path.GetFullPath(sourceFile);
            var directory = Path.GetDirectoryName(full);
            return !string.IsNullOrEmpty(directory) && Directory.Exists(directory)
                ? new DirectoryInfo(directory)
                : new DirectoryInfo(Directory.GetCurrentDirectory());
        }

        private static bool IsRoot(string path)
        {
            return Directory.Exists(Path.Combine(path, "Assets", "01_Game", "00_Framework", "Audio")) &&
                   File.Exists(Path.Combine(path, "Assets", "Editor", "Audio", "sfx-manifest.json"));
        }
    }
}
