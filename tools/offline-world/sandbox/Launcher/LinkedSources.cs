// LinkedSources.cs — the one list of product files the sandbox compiles from a repo's Assets tree.
//
// Sandbox.csproj already owns that list as <Compile Include="$(RepoRoot)Assets\..."> items. Reading it
// here, instead of repeating the paths, is what makes --source-root honest: every file the project would
// compile must exist under the source root, and the same expansion is the launcher's live glob for the
// "is the DLL stale?" check. A new <Compile Include> in the csproj needs no edit in this file.
//
// The canonical (validation) list is expanded against the MAIN tree, so a worktree that is missing a
// linked file is reported by its exact path rather than silently replaced by the main tree's copy.

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

internal static class SandboxLinkedSources
{
    private const string RepoRootToken = "$(RepoRoot)";

    /// <summary>
    /// Every repo-relative file the project links from <c>$(RepoRoot)Assets\...</c>, expanded against
    /// <paramref name="repoRoot"/>. Wildcards are directories' <c>*.cs</c> globs (the Model folder today).
    /// </summary>
    internal static List<string> RelativePaths(string projectPath, string repoRoot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var relative = new List<string>();
        foreach (var full in Expand(projectPath, repoRoot))
        {
            var path = Path.GetRelativePath(repoRoot, full);
            if (seen.Add(path)) relative.Add(path);
        }

        relative.Sort(StringComparer.OrdinalIgnoreCase);
        return relative;
    }

    /// <summary>
    /// The linked files that <paramref name="sourceRoot"/> does not have, as full paths under it. Empty
    /// means the source root can stand in for the main tree's Assets\ linked files.
    /// </summary>
    internal static List<string> Missing(string projectPath, string repoRoot, string sourceRoot)
    {
        var missing = new List<string>();
        foreach (var relative in RelativePaths(projectPath, repoRoot))
        {
            var expected = Path.Combine(sourceRoot, relative);
            if (!File.Exists(expected)) missing.Add(expected);
        }

        return missing;
    }

    /// <summary>Every linked file that currently exists under <paramref name="root"/>.</summary>
    internal static List<string> Existing(string projectPath, string root)
    {
        var files = new List<string>();
        foreach (var full in Expand(projectPath, root))
        {
            if (File.Exists(full)) files.Add(full);
        }

        return files;
    }

    private static IEnumerable<string> Expand(string projectPath, string root)
    {
        var document = XDocument.Load(projectPath);
        foreach (var element in document.Descendants("Compile"))
        {
            var include = (string)element.Attribute("Include");
            if (string.IsNullOrEmpty(include)) continue;

            var token = include.IndexOf(RepoRootToken, StringComparison.OrdinalIgnoreCase);
            if (token < 0) continue;

            var relative = include.Substring(token + RepoRootToken.Length).Replace('/', '\\');
            var combined = Path.Combine(root, relative);
            var fileName = Path.GetFileName(combined);
            if (fileName.IndexOf('*') < 0 && fileName.IndexOf('?') < 0)
            {
                yield return combined;
                continue;
            }

            // The project only uses a single-level file glob (Model\*.cs); a recursive ** glob would need
            // its own expansion and is not part of the linked set today.
            var directory = Path.GetDirectoryName(combined);
            if (directory == null || !Directory.Exists(directory)) continue;
            foreach (var match in Directory.GetFiles(directory, fileName, SearchOption.TopDirectoryOnly))
                yield return match;
        }
    }
}
