// Thin read-only git bridge used by `items` to prove the assets against snapshot 462802f38.
// The worktree shares the main repo's object database, so `git -C <worktree>` can read the commit.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Zombera.OfflineCrafting.Lab
{
    public static class LabGit
    {
        public static bool TryShow(string snapshot, string path, out string text, out string error)
        {
            text = null;
            error = null;
            int exit;
            string stdout;
            string stderr;
            if (!Run(new[] { "show", snapshot + ":" + path }, out exit, out stdout, out stderr))
            {
                error = stderr;
                return false;
            }

            if (exit != 0)
            {
                error = "git show " + snapshot + ":" + path + " exited " + exit + ": " + stderr.Trim();
                return false;
            }

            text = stdout;
            return true;
        }

        /// <summary>`git grep -h -I &lt;pattern&gt; &lt;snapshot&gt; -- &lt;pathspec&gt;`. Exit 1 = no match.</summary>
        public static bool TryGrep(string snapshot, string pattern, string pathspec, out List<string> lines, out string error)
        {
            return TryGrepAt(LabPaths.RepoRoot, snapshot, pattern, new[] { pathspec }, out lines, out error);
        }

        /// <summary>Same, but against another worktree sharing the object database (Money). Keeps paths.</summary>
        public static bool TryGrepAt(
            string repoRoot, string snapshot, string pattern, string[] pathspecs,
            out List<string> lines, out string error)
        {
            lines = new List<string>();
            error = null;
            var arguments = new List<string> { "grep", "-n", "-I", pattern, snapshot, "--" };
            arguments.AddRange(pathspecs);
            int exit;
            string stdout;
            string stderr;
            if (!Run(repoRoot, arguments.ToArray(), out exit, out stdout, out stderr))
            {
                error = stderr;
                return false;
            }

            if (exit != 0 && exit != 1)
            {
                error = "git grep exited " + exit + ": " + stderr.Trim();
                return false;
            }

            foreach (var line in SplitLines(stdout))
            {
                lines.Add(line);
            }

            return true;
        }

        /// <summary>`git ls-tree -r --name-only &lt;snapshot&gt; -- &lt;pathspec&gt;`.</summary>
        public static bool TryListTree(string snapshot, string pathspec, out List<string> paths, out string error)
        {
            return TryListTreeAt(LabPaths.RepoRoot, snapshot, new[] { pathspec }, out paths, out error);
        }

        /// <summary>Same, but against another worktree sharing the object database (Money).</summary>
        public static bool TryListTreeAt(
            string repoRoot, string snapshot, string[] pathspecs, out List<string> paths, out string error)
        {
            paths = new List<string>();
            error = null;
            var arguments = new List<string> { "ls-tree", "-r", "--name-only", snapshot, "--" };
            arguments.AddRange(pathspecs);
            int exit;
            string stdout;
            string stderr;
            if (!Run(repoRoot, arguments.ToArray(), out exit, out stdout, out stderr))
            {
                error = stderr;
                return false;
            }

            if (exit != 0)
            {
                error = "git ls-tree exited " + exit + ": " + stderr.Trim();
                return false;
            }

            foreach (var line in SplitLines(stdout))
            {
                paths.Add(line);
            }

            return true;
        }

        /// <summary>`git cat-file -e &lt;snapshot&gt;:&lt;path&gt;`. Exit 128 means "not there", not an error.</summary>
        public static bool TryExists(string snapshot, string path, out bool exists, out string error)
        {
            exists = false;
            error = null;
            int exit;
            string stdout;
            string stderr;
            if (!Run(new[] { "cat-file", "-e", snapshot + ":" + path }, out exit, out stdout, out stderr))
            {
                error = stderr;
                return false;
            }

            if (exit == 0)
            {
                exists = true;
                return true;
            }

            if (exit == 128)
            {
                return true;
            }

            error = "git cat-file exited " + exit + ": " + stderr.Trim();
            return false;
        }

        private static bool Run(string[] arguments, out int exitCode, out string stdout, out string stderr)
        {
            return Run(LabPaths.RepoRoot, arguments, out exitCode, out stdout, out stderr);
        }

        private static bool Run(
            string repoRoot, string[] arguments, out int exitCode, out string stdout, out string stderr)
        {
            exitCode = -1;
            stdout = "";
            stderr = "";
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            info.ArgumentList.Add("-C");
            info.ArgumentList.Add(repoRoot);
            for (var i = 0; i < arguments.Length; i++)
            {
                info.ArgumentList.Add(arguments[i]);
            }

            try
            {
                using (var process = Process.Start(info))
                {
                    if (process == null)
                    {
                        stderr = "could not start git";
                        return false;
                    }

                    stdout = process.StandardOutput.ReadToEnd();
                    stderr = process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    exitCode = process.ExitCode;
                    return true;
                }
            }
            catch (Exception exception)
            {
                stderr = exception.Message;
                return false;
            }
        }

        private static List<string> SplitLines(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return result;
            }

            foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (line.Length > 0)
                {
                    result.Add(line);
                }
            }

            return result;
        }
    }
}
