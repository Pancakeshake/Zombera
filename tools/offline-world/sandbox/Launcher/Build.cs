// Build.cs — the build-once/mutex/publish half of the PowerShell-free sandbox launcher (brief 44b).
//
// Decision and publication are inherited from brief 44's Sandbox.Build.ps1 and share its on-disk
// contract, so .ps1 callers and dotnet callers can mix freely:
//   * the source stamp (sources.txt) is written by Sandbox.csproj's WriteSandboxSourceStamp target;
//   * a live glob adds every .cs the project compiles today, including a new file in a wildcard folder;
//   * the named mutex is Global\Zombera.OfflineSandbox.Build.<checkout hash>, the exact name the .ps1
//     build uses;
//   * a build lands in an immutable .build\v-<utc>-p<pid>-<hex>\ folder and current.txt is repointed with
//     File.Replace, so a run never sees a half-written DLL;
//   * brief 49: a --source-root build lands in .build\src-<hash8>\v-* with its own pointer, while the
//     same named mutex still serialises every build in this checkout.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

/// <summary>
/// Where one source root's build lives. The default source root keeps the original layout
/// (<c>.build\v-*</c> + <c>.build\current.txt</c>); <c>--source-root</c> gets its own immutable root
/// <c>.build\src-&lt;hash8&gt;\</c> keyed by that source root, with its own pointer and log. The named
/// build mutex stays per checkout, so builds for different source roots still serialise.
/// </summary>
internal sealed class BuildPaths
{
    public string SandboxRoot;
    public string SourceRoot;
    public string BuildRoot;
    public string Pointer;
    public string Log;
    public string ProjectPath;
    public bool UseSourceRoot;
    public string IntermediatePath;
}

internal static partial class SandboxLauncher
{
    private static BuildState Inspect(BuildPaths paths)
    {
        var state = new BuildState { Reason = "no build yet" };
        if (!File.Exists(paths.Pointer)) return state;

        var version = File.ReadAllText(paths.Pointer).Trim();
        if (version.Length == 0)
        {
            state.Reason = "current.txt is empty";
            return state;
        }

        var versionDir = Path.Combine(paths.BuildRoot, version);
        var dll = Path.Combine(versionDir, DllName);
        var stamp = Path.Combine(versionDir, "sources.txt");
        state.Version = version;
        state.VersionDir = versionDir;
        state.Dll = dll;

        if (!File.Exists(dll))
        {
            state.Reason = "built DLL missing: " + dll;
            return state;
        }
        if (!File.Exists(stamp))
        {
            state.Reason = "source stamp missing; rebuild to record it";
            return state;
        }

        var dllTime = File.GetLastWriteTimeUtc(dll);
        foreach (var path in EnumerateSources(paths, stamp))
        {
            if (!File.Exists(path))
            {
                state.Reason = "source no longer exists: " + path;
                return state;
            }
            if (File.GetLastWriteTimeUtc(path) > dllTime)
            {
                state.Reason = "source newer than the DLL: " + path;
                return state;
            }
        }

        state.UpToDate = true;
        state.Reason = "sources unchanged";
        return state;
    }

    /// <summary>
    /// The stamped file list plus a live glob of everything the build would compile today. The glob is
    /// what catches a new .cs file added to a wildcard folder (the .csproj then has not changed).
    /// </summary>
    private static IEnumerable<string> EnumerateSources(BuildPaths paths, string stamp)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadAllLines(stamp))
        {
            var path = raw.Trim();
            if (path.Length != 0 && seen.Add(path)) yield return path;
        }

        foreach (var path in EnumerateCurrentSourceFiles(paths))
        {
            if (seen.Add(path)) yield return path;
        }
    }

    private static IEnumerable<string> EnumerateCurrentSourceFiles(BuildPaths paths)
    {
        var pending = new Stack<string>();
        pending.Push(paths.SandboxRoot);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var file in Directory.GetFiles(directory, "*.cs")) yield return file;
            foreach (var child in Directory.GetDirectories(directory))
            {
                var name = Path.GetFileName(child);
                if (name.Equals(".build", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Launcher", StringComparison.OrdinalIgnoreCase)) continue;
                pending.Push(child);
            }
        }

        // Sandbox.csproj owns the linked set; expand it against THIS build's source root so a stale check
        // (and a --source-root run) looks at the same files the compiler will read.
        foreach (var file in SandboxLinkedSources.Existing(paths.ProjectPath, paths.SourceRoot))
            yield return file;
    }

    private static BuildState Build(BuildPaths paths, string reason)
    {
        var version = "v-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture) +
            "-p" + Environment.ProcessId + "-" + RandomHex(4);
        var staging = Path.Combine(paths.BuildRoot, ".staging-p" + Environment.ProcessId + "-" + RandomHex(8));
        var stamp = Path.Combine(staging, "sources.txt");
        Directory.CreateDirectory(staging);

        Console.WriteLine("BUILD start pid=" + Environment.ProcessId + " reason=" + reason);
        var started = DateTime.UtcNow;
        var buildArguments = new List<string>
        {
            "build", Path.Combine(paths.SandboxRoot, ProjectName), "-c", "Release", "--nologo", "-v", "minimal",
            "-o", staging, "-p:SandboxSourceStamp=" + stamp
        };
        AddSourceRootArguments(paths, buildArguments);
        var output = new List<string>();
        var exitCode = RunCaptured(buildArguments, output, out var timedOut);
        var seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1);

        var logLines = new List<string>
        {
            "[" + started.ToString("o", CultureInfo.InvariantCulture) + "] BUILD start pid=" +
                Environment.ProcessId + " reason=" + reason
        };
        foreach (var line in output) logLines.Add("  " + line);
        AppendLog(paths.Log, string.Join(Environment.NewLine, logLines) + Environment.NewLine);

        if (timedOut)
        {
            TryDelete(staging);
            AppendLog(paths.Log, "BUILD failed pid=" + Environment.ProcessId + " timed out" + Environment.NewLine);
            throw new InvalidOperationException("sandbox build timed out after " + BuildTimeoutSeconds +
                " s; see " + paths.Log);
        }
        if (exitCode != 0)
        {
            TryDelete(staging);
            AppendLog(paths.Log, "BUILD failed pid=" + Environment.ProcessId + " exit=" + exitCode +
                Environment.NewLine);
            throw new InvalidOperationException("sandbox build failed (exit " + exitCode + "); see " + paths.Log);
        }
        if (!File.Exists(stamp))
        {
            TryDelete(staging);
            AppendLog(paths.Log, "BUILD failed pid=" + Environment.ProcessId +
                " exit=0 missing source stamp" + Environment.NewLine);
            throw new InvalidOperationException("sandbox build produced no source stamp at " + stamp +
                "; the WriteSandboxSourceStamp target did not run");
        }

        // Renames inside one volume are atomic: the version folder is either absent or complete. The
        // pointer publication below is what makes it visible.
        var versionDir = Path.Combine(paths.BuildRoot, version);
        while (Directory.Exists(versionDir)) versionDir += "-" + RandomHex(2);
        Directory.Move(staging, versionDir);

        PublishPointer(paths.BuildRoot, paths.Pointer, version);

        AppendLog(paths.Log, "BUILD done pid=" + Environment.ProcessId + " version=" + version + " seconds=" +
            seconds + Environment.NewLine);
        Console.WriteLine("BUILD done pid=" + Environment.ProcessId + " version=" + version + " seconds=" +
            seconds);

        return new BuildState
        {
            Version = version,
            VersionDir = versionDir,
            Dll = Path.Combine(versionDir, DllName),
            UpToDate = true,
            Reason = "built"
        };
    }

    /// <summary>
    /// A source-root build compiles that root's <c>Assets\...</c> files through Sandbox.csproj's existing
    /// <c>$(RepoRoot)</c> links. RepoRoot and its intermediate folder are per source root, so a worktree
    /// build cannot reuse the main tree's cached compile. The default build passes neither and keeps the
    /// original command line and obj\ folder byte for byte.
    /// </summary>
    private static void AddSourceRootArguments(BuildPaths paths, List<string> buildArguments)
    {
        if (!paths.UseSourceRoot) return;

        buildArguments.Add("-p:RepoRoot=" + EnsureTrailingSeparator(paths.SourceRoot));
        buildArguments.Add("-p:BaseIntermediateOutputPath=" + paths.IntermediatePath);
        buildArguments.Add("-p:MSBuildProjectExtensionsPath=" + paths.IntermediatePath);
    }

    private static string EnsureTrailingSeparator(string path)
    {
        return path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
               path.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal)
            ? path
            : path + Path.DirectorySeparatorChar;
    }

    private static void PublishPointer(string buildRoot, string pointer, string version)
    {
        var temp = Path.Combine(buildRoot, "current.p" + Environment.ProcessId + "." + RandomHex(4) + ".tmp");
        File.WriteAllText(temp, version, new UTF8Encoding(false));

        if (!File.Exists(pointer))
        {
            File.Move(temp, pointer);
            return;
        }

        // A run may be opening current.txt at this instant; File.Replace needs delete access to the old
        // pointer, so retry instead of failing a build over a milliseconds-wide read.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                File.Replace(temp, pointer, null);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(100);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }

        File.Move(temp, pointer, true);
    }

    private static int RunCaptured(List<string> arguments, List<string> output, out bool timedOut)
    {
        var startInfo = new ProcessStartInfo(DotnetPath())
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data != null) lock (output) output.Add(eventArgs.Data);
        };
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data != null) lock (output) output.Add(eventArgs.Data);
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        timedOut = !process.WaitForExit(BuildTimeoutSeconds * 1000);
        if (timedOut)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            return -1;
        }
        process.WaitForExit();
        return process.ExitCode;
    }

    // -------------------------------------------------------------------------------------------------
    // Mutex — same name and fallback as Sandbox.Build.ps1 so the two entry points cannot build together
    // -------------------------------------------------------------------------------------------------

    private static Mutex CreateMutex(string root, out string mutexName)
    {
        var digest = SHA1.HashData(Encoding.UTF8.GetBytes(root.ToLowerInvariant()));
        var suffix = string.Concat(digest.Take(6).Select(value => value.ToString("x2")));
        mutexName = "Global\\Zombera.OfflineSandbox.Build." + suffix;
        try
        {
            return new Mutex(false, mutexName);
        }
        catch (UnauthorizedAccessException)
        {
            mutexName = "Local\\Zombera.OfflineSandbox.Build." + suffix;
            Console.WriteLine("BUILD note: global mutex refused; using " + mutexName);
            return new Mutex(false, mutexName);
        }
    }

    private static bool WaitForMutex(Mutex mutex, TimeSpan timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            Console.WriteLine("BUILD note: previous build owner died; taking over its mutex.");
            return true;
        }
    }

    private static void AppendLog(string log, string text)
    {
        try
        {
            File.AppendAllText(log, text, new UTF8Encoding(false));
        }
        catch (IOException)
        {
        }
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
