// Local NTFS/ReFS supplies a file identity and change time even when a publisher restores its write time.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Zombera.GodotSpike
{
    internal static class KitModelRevision
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FileBasicInfo { internal long Created, Accessed, Written, Changed; internal uint Attributes; }
        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdInfo { internal ulong Volume, IdLow, IdHigh; }

        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx")]
        private static extern bool ReadBasic(SafeFileHandle file, int infoClass, out FileBasicInfo info, uint size);
        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx")]
        private static extern bool ReadId(SafeFileHandle file, int infoClass, out FileIdInfo info, uint size);

        internal static bool SupportsLocalIdentity(string model)
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(model)));
                return drive.DriveType == DriveType.Fixed && drive.DriveFormat is "NTFS" or "ReFS";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }

        internal static string Get(FileStream source, bool localIdentity)
        {
            if (localIdentity && ReadBasic(source.SafeFileHandle, 0, out var stamp, 40) && stamp.Changed > 0 &&
                ReadId(source.SafeFileHandle, 18, out var file, 24) && (file.IdLow != 0 || file.IdHigh != 0))
                return $"file:{file.Volume:X}:{file.IdHigh:X}:{file.IdLow:X}:{stamp.Changed:X}:{stamp.Written:X}:{source.Length:X}";
            return Convert.ToHexString(SHA256.HashData(source));
        }
    }
}
