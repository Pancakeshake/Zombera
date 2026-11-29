// Program.cs — entry point and stable-path contract of the PowerShell-free sandbox launcher.
//
// WHAT THIS IS: a tiny, stable shim published once to .build\current\Sandbox.dll. Callers type only
//
//     dotnet tools\offline-world\sandbox\.build\current\Sandbox.dll --seed 1 --days 7
//
// and this shim resolves the shared build (stale check, named mutex, immutable versioned folder, atomic
// pointer), then executes the published sandbox DLL and passes its exit code through. Build.cs holds that
// machinery; this file holds the entry point, path discovery and the OUT= contract.
//
// `--source-root <dir>` selects the repo whose Assets\... product files get linked and compiled. That is
// CODE; `--repo-root` (read by the product) is INPUTS. They are independent on purpose. A source-root
// build lands in its own immutable root `.build\src-<hash8>\v-*`, so a worktree A/B can never silently
// run the main tree's DLL. Without the flag the layout and command line are exactly what they were.
//
// The build outputs are never under .build\current\; that fixed folder only holds this shim, which does
// not change when the sandbox sources change. Therefore a concurrent rebuild cannot corrupt the entry
// point, and there is nothing extra to bootstrap on every call.
//
// This shim deliberately does NOT print OUT= when --out was passed: Program.cs (the product) prints it
// when it chooses the default folder itself, and this shim prints it after the product exits when the
// caller supplied --out. Exactly one OUT= line is emitted either way, always last for a run. SOURCE= and
// BUILD= are printed before the product runs, so they always precede that OUT= line.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

internal static partial class SandboxLauncher
{
    private const string DllName = "Zombera.OfflineSandbox.dll";
    private const string ProjectName = "Sandbox.csproj";
    private const string PointerName = "current.txt";
    private const int BuildTimeoutSeconds = 600;

    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("ERROR: " + exception.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var root = FindSandboxRoot();
        if (!TryReadSourceRoot(args, out var requestedSourceRoot, out var error))
        {
            Console.Error.WriteLine("ERROR: " + error);
            return 2;
        }

        var repoRoot = FindRepoRoot(root) ?? DefaultRepoRoot(root);
        var sourceRoot = requestedSourceRoot ?? repoRoot;
        var projectPath = Path.Combine(root, ProjectName);

        // Never fall back to the main tree silently: a missing linked file is a fatal, listed error.
        if (requestedSourceRoot != null)
        {
            var missing = SandboxLinkedSources.Missing(projectPath, repoRoot, sourceRoot);
            if (missing.Count > 0)
            {
                Console.Error.WriteLine("SOURCE-ROOT INVALID: " + missing.Count +
                    " linked file(s) missing under " + sourceRoot);
                foreach (var path in missing) Console.Error.WriteLine("  missing: " + path);
                return 2;
            }
        }

        var paths = CreateBuildPaths(root, sourceRoot, requestedSourceRoot != null);
        var state = GetSandboxDll(paths);
        Console.WriteLine("SOURCE=" + sourceRoot);
        Console.WriteLine("BUILD=" + state.VersionDir);

        var productArgs = WithoutSourceRoot(args);
        var exitCode = RunProduct(state.Dll, productArgs, sourceRoot, state.VersionDir);
        PrintOutIfRequested(productArgs);
        return exitCode;
    }

    private static BuildPaths CreateBuildPaths(string root, string sourceRoot, bool explicitSource)
    {
        var buildRoot = explicitSource
            ? Path.Combine(root, ".build", "src-" + Hash8(sourceRoot))
            : Path.Combine(root, ".build");
        return new BuildPaths
        {
            SandboxRoot = root,
            SourceRoot = sourceRoot,
            BuildRoot = buildRoot,
            Pointer = Path.Combine(buildRoot, PointerName),
            Log = Path.Combine(buildRoot, "build.log"),
            ProjectPath = Path.Combine(root, ProjectName),
            UseSourceRoot = explicitSource,
            IntermediatePath = Path.Combine(buildRoot, "obj") + Path.DirectorySeparatorChar
        };
    }

    private static BuildState GetSandboxDll(BuildPaths paths)
    {
        var state = Inspect(paths);
        if (state.UpToDate)
        {
            Console.WriteLine("BUILD reuse " + state.Version + " (sources unchanged)");
            return state;
        }

        Directory.CreateDirectory(paths.BuildRoot);
        var mutex = CreateMutex(paths.SandboxRoot, out var mutexName);
        var acquired = false;
        try
        {
            acquired = WaitForMutex(mutex, TimeSpan.Zero);
            if (!acquired)
            {
                Console.WriteLine("BUILD wait pid=" + Environment.ProcessId +
                    " (another chat is building; waiting on mutex " + mutexName + " for up to " +
                    BuildTimeoutSeconds + " s)");
                acquired = WaitForMutex(mutex, TimeSpan.FromSeconds(BuildTimeoutSeconds));
                if (!acquired)
                    throw new InvalidOperationException("timed out after " + BuildTimeoutSeconds +
                        " s waiting for the sandbox build mutex");
                Console.WriteLine("BUILD acquired pid=" + Environment.ProcessId +
                    " (the other chat finished building)");
            }

            // Re-check inside the lock: whoever held it may have just built exactly these sources.
            state = Inspect(paths);
            if (state.UpToDate)
            {
                Console.WriteLine("BUILD reuse " + state.Version +
                    " (reused the build published while waiting)");
                return state;
            }

            return Build(paths, state.Reason);
        }
        finally
        {
            if (acquired)
            {
                try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
            }
            mutex.Dispose();
        }
    }

    // -------------------------------------------------------------------------------------------------
    // --source-root
    // -------------------------------------------------------------------------------------------------

    private static bool TryReadSourceRoot(string[] args, out string sourceRoot, out string error)
    {
        sourceRoot = null;
        error = null;
        for (var index = 0; index < args.Length; index++)
        {
            string value;
            if (args[index] == "--source-root")
            {
                if (index + 1 >= args.Length)
                {
                    error = "--source-root needs a directory";
                    return false;
                }

                value = args[++index];
            }
            else if (args[index].StartsWith("--source-root=", StringComparison.Ordinal))
            {
                value = args[index].Substring("--source-root=".Length);
            }
            else
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                error = "--source-root needs a directory";
                return false;
            }

            try
            {
                sourceRoot = Path.GetFullPath(value);
            }
            catch (Exception exception) when (exception is ArgumentException ||
                                              exception is NotSupportedException ||
                                              exception is PathTooLongException)
            {
                error = "--source-root is not a usable path: " + value;
                return false;
            }
        }

        return true;
    }

    /// <summary>The product must not see the launcher-only flag; its own parser would reject it.</summary>
    private static string[] WithoutSourceRoot(string[] args)
    {
        var filtered = new List<string>(args.Length);
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index] == "--source-root")
            {
                index++;
                continue;
            }

            if (args[index].StartsWith("--source-root=", StringComparison.Ordinal)) continue;
            filtered.Add(args[index]);
        }

        return filtered.ToArray();
    }

    /// <summary>Short, stable folder key for a source root: `.build\src-&lt;hash8&gt;`.</summary>
    private static string Hash8(string path)
    {
        var normalized = Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToLowerInvariant();
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var builder = new StringBuilder(8);
        for (var index = 0; index < 4; index++) builder.Append(digest[index].ToString("x2"));
        return builder.ToString();
    }

    // -------------------------------------------------------------------------------------------------
    // Product execution and OUT= contract
    // -------------------------------------------------------------------------------------------------

    private static int RunProduct(string dll, string[] args, string sourceRoot, string buildFolder)
    {
        var startInfo = new ProcessStartInfo(DotnetPath())
        {
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(dll);
        foreach (var argument in args) startInfo.ArgumentList.Add(argument);

        // The product writes these into <OUT>\run.json, so the provenance travels with the run folder
        // without touching summary.json (which the golden hashes).
        startInfo.Environment["ZOMBERA_SANDBOX_SOURCE"] = sourceRoot;
        startInfo.Environment["ZOMBERA_SANDBOX_BUILD"] = buildFolder;

        using var process = Process.Start(startInfo);
        if (process == null) throw new InvalidOperationException("could not start dotnet " + dll);
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>
    /// When the caller supplied --out, the product does not print OUT= (it only does that when it chose
    /// the default folder), so the shim prints it here — still the last line. Self-test and the golden
    /// check are not runs and get no OUT= line.
    /// </summary>
    private static void PrintOutIfRequested(string[] args)
    {
        if (Array.IndexOf(args, "--selftest") >= 0 || Array.IndexOf(args, "--check-golden") >= 0) return;
        var index = Array.IndexOf(args, "--out");
        if (index < 0 || index + 1 >= args.Length) return;
        Console.WriteLine("OUT=" + Path.GetFullPath(args[index + 1]));
    }

    // -------------------------------------------------------------------------------------------------
    // Paths and small helpers
    // -------------------------------------------------------------------------------------------------

    private static string FindSandboxRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, ProjectName))) return directory.FullName;
                directory = directory.Parent;
            }
        }

        throw new InvalidOperationException("could not locate " + ProjectName +
            " above the launcher or the current directory");
    }

    private static string FindRepoRoot(string sandboxRoot)
    {
        var directory = new DirectoryInfo(sandboxRoot);
        while (directory != null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "Assets")) &&
                File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
            directory = directory.Parent;
        }
        return null;
    }

    /// <summary>Same three-levels-up default Sandbox.csproj computes for <c>$(RepoRoot)</c>.</summary>
    private static string DefaultRepoRoot(string sandboxRoot)
    {
        return Path.GetFullPath(Path.Combine(sandboxRoot, "..", "..", ".."));
    }

    private static string DotnetPath()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrEmpty(host) && File.Exists(host)) return host;
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath) &&
            Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }
        return "dotnet";
    }

    private static string RandomHex(int characters)
    {
        return Guid.NewGuid().ToString("N").Substring(0, characters);
    }

    private sealed class BuildState
    {
        public string Version;
        public string VersionDir;
        public string Dll;
        public bool UpToDate;
        public string Reason;
    }
}
