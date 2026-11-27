// Native calls for the DeepSeek bridge, compiled by Add-Type in BridgeProcess.ps1 (C# 5: Windows PowerShell 5.1).
//   ProcessJob      a Windows Job Object that holds a dsh and everything it starts, orphans included
//   Paths.FinalPath where a path really lands once junctions, symlinks and subst are followed
//   Paths.FindReparsePoints  every junction or symlink under a folder, without following any
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ZomberaBridge
{
    public sealed class ProcessJob : IDisposable
    {
        const int ExtendedLimitInformation = 9;
        const int BasicProcessIdList = 3;
        const uint KillOnJobClose = 0x2000;
        const uint ProcessQueryLimitedInformation = 0x1000;

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimit
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimit
        {
            public BasicLimit Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimit info, uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool QueryInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length, out uint returned);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);

        IntPtr _handle;

        public int LastError { get; private set; }

        public ProcessJob()
        {
            _handle = CreateJobObject(IntPtr.Zero, null);
            if (_handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            SetKillOnClose(true);
        }

        // On: closing the last handle, including this process dying, ends every process in the job.
        public void SetKillOnClose(bool on)
        {
            var info = new ExtendedLimit();
            info.Basic.LimitFlags = on ? KillOnJobClose : 0;
            if (!SetInformationJobObject(_handle, ExtendedLimitInformation, ref info, (uint)Marshal.SizeOf(typeof(ExtendedLimit))))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public bool Assign(IntPtr processHandle)
        {
            if (AssignProcessToJobObject(_handle, processHandle)) return true;
            LastError = Marshal.GetLastWin32Error();
            return false;
        }

        public int[] ProcessIds()
        {
            const int capacity = 4096;
            int size = 8 + IntPtr.Size * capacity;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                uint returned;
                if (!QueryInformationJobObject(_handle, BasicProcessIdList, buffer, (uint)size, out returned)) return new int[0];
                int count = Marshal.ReadInt32(buffer, 4);
                var ids = new int[count];
                for (int i = 0; i < count; i++) ids[i] = (int)Marshal.ReadIntPtr(buffer, 8 + i * IntPtr.Size).ToInt64();
                return ids;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // Windows PowerShell's ProcessName enumerates system processes for each PID.
        public static string GetProcessName(int processId)
        {
            IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (process == IntPtr.Zero) return null;
            try
            {
                var image = new StringBuilder(32768);
                int length = image.Capacity;
                if (!QueryFullProcessImageName(process, 0, image, ref length)) return null;
                string name = Path.GetFileName(image.ToString());
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - 4);
                return name.ToLowerInvariant();
            }
            finally { CloseHandle(process); }
        }

        public bool Terminate()
        {
            return _handle != IntPtr.Zero && TerminateJobObject(_handle, 1);
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    public static class Paths
    {
        const uint ShareAll = 7;
        const uint OpenExisting = 3;
        const uint BackupSemantics = 0x02000000;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder buffer, uint length, uint flags);

        // Null when the path cannot be opened, for example a link whose target is gone.
        public static string FinalPath(string path)
        {
            using (SafeFileHandle handle = CreateFileW(path, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero))
            {
                if (handle.IsInvalid) return null;
                var buffer = new StringBuilder(2048);
                uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
                if (length == 0 || length >= buffer.Capacity) return null;
                string final = buffer.ToString();
                if (final.StartsWith(@"\\?\UNC\")) return @"\\" + final.Substring(8);
                if (final.StartsWith(@"\\?\")) return final.Substring(4);
                return final;
            }
        }

        // Junctions and symlinks under Root, not followed. A folder that cannot be listed is returned
        // with a leading '?', since it could hide one.
        public static List<string> FindReparsePoints(string root, out int scanned)
        {
            var found = new List<string>();
            var pending = new Stack<string>();
            pending.Push(root);
            scanned = 0;
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                IEnumerable<FileSystemInfo> entries;
                try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos(); }
                catch (Exception) { found.Add("?" + dir); continue; }
                try
                {
                    foreach (FileSystemInfo entry in entries)
                    {
                        scanned++;
                        FileAttributes attributes = entry.Attributes;
                        if ((attributes & FileAttributes.ReparsePoint) != 0) found.Add(entry.FullName);
                        else if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry.FullName);
                    }
                }
                catch (Exception) { found.Add("?" + dir); }
            }
            return found;
        }
    }
}
