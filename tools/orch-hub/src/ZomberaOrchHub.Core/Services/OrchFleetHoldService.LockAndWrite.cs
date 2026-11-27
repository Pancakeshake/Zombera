using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

/// <summary>
/// Writer lock (.lock with dead-PID takeover) and Deny-Delete-safe file writes
/// for <see cref="OrchFleetHoldService"/>. Matches OrchLock.ps1 and OrchStoreWrite.ps1.
/// </summary>
public sealed partial class OrchFleetHoldService
{
    private static readonly ConcurrentDictionary<string, bool> DenyDeleteDirs = new(StringComparer.OrdinalIgnoreCase);

    private static void WriteTextSafe(string path, string text)
    {
        var bytes = Utf8NoBom.GetBytes(text);
        var dir = Path.GetDirectoryName(path) ?? "";
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

        if (File.Exists(path) && DirBlocksDelete(dir))
        {
            WriteBytesDirectLocked(path, bytes);
            return;
        }

        var tmp = $"{path}.tmp-{Guid.NewGuid():N}";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }

        if (!File.Exists(path)) { File.Move(tmp, path); return; }
        var bak = path + ".bak";
        try { if (File.Exists(bak)) File.Delete(bak); } catch { }
        try
        {
            File.Replace(tmp, path, bak);
            try { if (File.Exists(bak)) File.Delete(bak); } catch { }
        }
        catch (UnauthorizedAccessException)
        {
            if (!string.IsNullOrWhiteSpace(dir)) DenyDeleteDirs[dir.TrimEnd('\\')] = true;
            WriteBytesDirectLocked(path, bytes);
            try { File.Delete(tmp); } catch { }
        }
    }

    private static bool DirBlocksDelete(string dir)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dir)) return false;
        var key = dir.TrimEnd('\\');
        return DenyDeleteDirs.GetOrAdd(key, static d =>
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                var acl = new DirectoryInfo(d).GetAccessControl();
                foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (rule.AccessControlType == AccessControlType.Deny
                        && (rule.FileSystemRights.HasFlag(FileSystemRights.Delete)
                            || rule.FileSystemRights.HasFlag(FileSystemRights.DeleteSubdirectoriesAndFiles)))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        });
    }

    private static void WriteBytesDirectLocked(string path, byte[] bytes)
    {
        var hash = Sha256Prefix24(path.ToLowerInvariant());
        using var mtx = new Mutex(false, "Local\\ZomberaOrchWrite_" + hash);
        var held = false;
        try
        {
            try { held = mtx.WaitOne(5000); }
            catch (AbandonedMutexException) { held = true; }

            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }
        finally
        {
            if (held) { try { mtx.ReleaseMutex(); } catch { } }
        }
    }

    private sealed class StoreFileLock
    {
        public string Path { get; }
        public int TakeoverPid { get; }
        private readonly int _pid;

        private StoreFileLock(string path, int takeoverPid, int pid) { Path = path; TakeoverPid = takeoverPid; _pid = pid; }

        public static bool TryAcquire(string root, out StoreFileLock fileLock, out string error)
        {
            Directory.CreateDirectory(root);
            var lockPath = System.IO.Path.Combine(root, ".lock");
            var deadline = DateTime.UtcNow.AddSeconds(5);
            var takeoverPid = 0;
            var myPid = Environment.ProcessId;

            while (true)
            {
                try
                {
                    using var fs = new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    var payload = JsonSerializer.Serialize(new { pid = myPid, utc = UtcNowIso(), host = Environment.MachineName }, CompactJson);
                    var bytes = Utf8NoBom.GetBytes(payload);
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                    fileLock = new StoreFileLock(lockPath, takeoverPid, myPid);
                    error = "";
                    return true;
                }
                catch (IOException)
                {
                    if (TryClearStaleLock(lockPath, ref takeoverPid)) continue;
                    if (DateTime.UtcNow >= deadline)
                    {
                        fileLock = new StoreFileLock(lockPath, 0, myPid);
                        error = FormatLockBusyError(lockPath);
                        return false;
                    }
                    Thread.Sleep(50);
                }
            }
        }

        public void Release()
        {
            for (var i = 0; i < 10; i++)
            {
                var text = ReadLockText(Path);
                if (text is null) return;
                if (!TryReadLockPid(text, out var pid) || pid != _pid) return;
                try { File.Delete(Path); } catch { }
                if (!File.Exists(Path)) return;
                Thread.Sleep(20);
            }
        }

        private static bool TryClearStaleLock(string lockPath, ref int takeoverPid)
        {
            var text = ReadLockText(lockPath);
            if (text is null || !TryReadLockPid(text, out var lockPid) || IsPidAlive(lockPid)) return false;
            var again = ReadLockText(lockPath);
            if (!string.Equals(again, text, StringComparison.Ordinal)) return false;
            var existed = File.Exists(lockPath);
            try { File.Delete(lockPath); } catch { }
            if (!existed || File.Exists(lockPath)) return false;
            if (takeoverPid == 0) takeoverPid = lockPid;
            return true;
        }

        private static string FormatLockBusyError(string lockPath)
        {
            var text = ReadLockText(lockPath);
            return text is not null && TryReadLockPid(text, out var pid) ? $"lock busy: pid {pid}" : "lock busy";
        }

        private static string? ReadLockText(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                return sr.ReadToEnd();
            }
            catch { return null; }
        }

        private static bool TryReadLockPid(string text, out int pid)
        {
            pid = 0;
            try
            {
                using var doc = JsonDocument.Parse(text);
                return TryReadInt(doc.RootElement, "pid", out pid) && pid > 0;
            }
            catch { return false; }
        }

        private static bool IsPidAlive(int pid)
        {
            if (pid <= 0) return false;
            try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
            catch { return false; }
        }
    }
}
