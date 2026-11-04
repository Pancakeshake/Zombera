// Paths and defaults: the lab lives inside the git worktree, inputs and outputs are resolved from there.
using System;
using System.IO;

namespace Zombera.NpcDialogueLab.Lab
{
    public static class LabPaths
    {
        /// <summary>Absolute city-houses.json the brief names (read-only, outside the worktree).</summary>
        public const string DefaultHouses = @"A:\Zombera\artifacts\grandplan-live\city-houses.json";

        private static readonly Lazy<string> _repoRoot = new Lazy<string>(FindRepoRoot);

        public static string RepoRoot
        {
            get { return _repoRoot.Value; }
        }

        public static string DefaultOut
        {
            get { return Path.Combine(RepoRoot, "artifacts", "npc-dialogue", "p0b"); }
        }

        /// <summary>
        /// Artifact-first sample profiles: artifacts/ is gitignored, so fall back to the tracked fixture in
        /// Assets/Tests/EditMode/Social/Fixtures when artifacts/npc-dialogue/samples is absent.
        /// </summary>
        public static string SamplesProfiles
        {
            get
            {
                string fromArtifacts = Path.Combine(RepoRoot, "artifacts", "npc-dialogue", "samples", "profiles.sample.json");
                if (File.Exists(fromArtifacts))
                {
                    return fromArtifacts;
                }

                return Path.Combine(RepoRoot, "Assets", "Tests", "EditMode", "Social", "Fixtures", "profiles.sample.json");
            }
        }

        public static string OptionsJson
        {
            get { return Path.Combine(RepoRoot, "Assets", "Resources", "Zombera", "Dialogue", "options.json"); }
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

            throw new InvalidOperationException("Could not find the worktree root (no directory containing both Assets and tools above the lab).");
        }

        private static string WalkUp(string start)
        {
            if (string.IsNullOrEmpty(start))
            {
                return null;
            }

            DirectoryInfo directory = new DirectoryInfo(start);
            for (int depth = 0; depth < 14 && directory != null; depth++)
            {
                if (IsRepoRoot(directory.FullName))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return null;
        }

        private static bool IsRepoRoot(string directory)
        {
            return Directory.Exists(Path.Combine(directory, "Assets"))
                && Directory.Exists(Path.Combine(directory, "tools"));
        }
    }
}
