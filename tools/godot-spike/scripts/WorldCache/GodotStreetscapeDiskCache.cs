// GodotStreetscapeDiskCache.cs — Atomic, self-invalidating binary disk cache (ZSTR1) for
// GodotStreetscapeDresser (EXP-038). Eliminates ~3.8s of repeated 36MB road-raster fields +
// 1.14M placement JSON parsing/seating across unchanged worlds while preserving bit-for-bit
// identical props, fence panels, catenary wires, lamp heads, and prototype ordering.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct StreetCacheProp { public int Proto; public float X, Y, Z, Yaw, Sx, Sy, Sz; }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct StreetCachePanel { public int Style; public float Ax, Ay, Az, Bx, By, Bz; }

    public sealed class StreetCacheCell
    {
        public long Key;
        public StreetCacheProp[] Props = Array.Empty<StreetCacheProp>();
        public StreetCachePanel[] Panels = Array.Empty<StreetCachePanel>();
        public float[] WireFloats = Array.Empty<float>();
    }

    public sealed class StreetCacheSnapshot
    {
        public string[] FenceStyleNames = Array.Empty<string>();
        public string[] ProtoNames = Array.Empty<string>();
        public Vector3[] LampHeads = Array.Empty<Vector3>();
        public StreetCacheCell[] Cells = Array.Empty<StreetCacheCell>();
        public int TotalProps;
        public long FileBytes;
    }

    public static partial class GodotStreetscapeDiskCache
    {
        private const uint CacheMagic = 0x31525453u; // "STR1"
        private const uint CacheEndMagic = 0x444E455Au; // "ZEND"
        private const int FormatVersion = 1;
        private const int MaxCacheFiles = 4;
        private static readonly FastDiskHitCache<StreetCacheSnapshot> FastHitCache = new(2);

        public static bool IsDisabled() =>
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_STREET_CACHE"), "1", StringComparison.Ordinal) ||
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal);

        public static string ResolveCacheDirectory() => WorldSimSceneLoader.ResolveCacheDirectory();

        private static string ResolveThisSourceDir([CallerFilePath] string callerPath = "") =>
            string.IsNullOrWhiteSpace(callerPath) ? null : Path.GetDirectoryName(callerPath);

        public static string ComputeFingerprint(
            string placementsDir, string vehiclesDir, LoadedWorldSimScene scene,
            Vector2 worldMax, Rect2 carparkRect, out string fpSummary)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            GodotWorldSceneData.AppendCoastalGrade(sha, scene);
            AppendUtf8(sha, $"ZSTR1-v{FormatVersion}|junction-anchors=1\n");
            AppendUtf8(sha, $"scene:{scene?.Seed ?? 0}:{scene?.Polylines?.Count ?? 0}:{scene?.Buildings?.Count ?? 0}:{scene?.Cities?.Count ?? 0}:{worldMax.X:F1}:{worldMax.Y:F1}\n");
            AppendUtf8(sha, $"carpark:{carparkRect.Position.X:F2},{carparkRect.Position.Y:F2},{carparkRect.Size.X:F2},{carparkRect.Size.Y:F2}\n");

            var pCount = AppendDirMetadata(sha, "placements", placementsDir, "*.json");
            var vCount = AppendDirMetadata(sha, "vehicles", vehiclesDir, "*.glb");
            var srcCount = AppendStreetSourceHashes(sha);

            var hex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            fpSummary = $"p={pCount} v={vCount} src={srcCount}";
            return hex;
        }

        public static bool TryLoad(string cacheDir, string fingerprint, out StreetCacheSnapshot snapshot, out long loadMs)
        {
            snapshot = null;
            loadMs = 0;
            if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir) || string.IsNullOrWhiteSpace(fingerprint))
                return false;

            var path = GetCachePath(cacheDir, fingerprint);
            if (!File.Exists(path)) return false;

            var sw = Stopwatch.StartNew();
            if (FastHitCache.TryGet(path, fingerprint, out var memHit, out _))
            {
                sw.Stop();
                loadMs = sw.ElapsedMilliseconds;
                snapshot = memHit;
                return true;
            }
            try
            {
                using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 20);
                using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
                if (br.ReadUInt32() != CacheMagic || br.ReadInt32() != FormatVersion) return false;
                if (!string.Equals(br.ReadString(), fingerprint, StringComparison.Ordinal)) return false;

                var fenceNames = ReadStringArray(br, 4096);
                var protoNames = ReadStringArray(br, 4096);
                var lamps = ReadLampVectors(br, 3_000_000);
                if (fenceNames == null || protoNames == null || lamps == null)
                    return false;

                var cellCount = br.ReadInt32();
                if (cellCount < 0 || cellCount > 250_000) return false;
                var cells = new StreetCacheCell[cellCount];
                var totalProps = 0;
                for (var i = 0; i < cellCount; i++)
                {
                    var key = br.ReadInt64();
                    var props = ReadStructArray<StreetCacheProp>(br, 5_000_000);
                    var panels = ReadStructArray<StreetCachePanel>(br, 5_000_000);
                    var wires = ReadStructArray<float>(br, 6_000_000);
                    if (props == null || panels == null || wires == null || wires.Length % 3 != 0) return false;
                    totalProps += props.Length;
                    cells[i] = new StreetCacheCell { Key = key, Props = props, Panels = panels, WireFloats = wires };
                }

                if (br.ReadUInt32() != CacheEndMagic) return false;
                sw.Stop();
                loadMs = sw.ElapsedMilliseconds;
                snapshot = new StreetCacheSnapshot
                {
                    FenceStyleNames = fenceNames,
                    ProtoNames = protoNames,
                    LampHeads = lamps,
                    Cells = cells,
                    TotalProps = totalProps,
                    FileBytes = fs.Length,
                };
                FastHitCache.Put(path, fingerprint, fs.Length, snapshot);
                return true;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[StreetCache] Corrupted/unreadable cache ignored ({Path.GetFileName(path)}): {ex.Message}");
                return false;
            }
        }

        public static bool Save(string cacheDir, string fingerprint, StreetCacheSnapshot snapshot, out long saveMs, out long bytesWritten)
        {
            saveMs = 0;
            bytesWritten = 0;
            if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir) || string.IsNullOrWhiteSpace(fingerprint) || snapshot == null)
                return false;

            Directory.CreateDirectory(cacheDir);
            var finalPath = GetCachePath(cacheDir, fingerprint);
            var tmpPath = $"{finalPath}.tmp.{Guid.NewGuid():N}";
            var sw = Stopwatch.StartNew();
            try
            {
                using (var fs = new FileStream(tmpPath, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 20))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true))
                {
                    bw.Write(CacheMagic);
                    bw.Write(FormatVersion);
                    bw.Write(fingerprint);
                    WriteStringArray(bw, snapshot.FenceStyleNames);
                    WriteStringArray(bw, snapshot.ProtoNames);
                    WriteLampVectors(bw, snapshot.LampHeads);

                    bw.Write(snapshot.Cells.Length);
                    foreach (var cell in snapshot.Cells)
                    {
                        bw.Write(cell.Key);
                        WriteStructArray(bw, cell.Props);
                        WriteStructArray(bw, cell.Panels);
                        WriteStructArray(bw, cell.WireFloats);
                    }
                    bw.Write(CacheEndMagic);
                    bw.Flush();
                    bytesWritten = fs.Length;
                }

                File.Move(tmpPath, finalPath, overwrite: true);
                FastHitCache.Put(finalPath, fingerprint, bytesWritten, snapshot);
                PruneOldCaches(cacheDir, MaxCacheFiles);
                sw.Stop();
                saveMs = sw.ElapsedMilliseconds;
                return true;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[StreetCache] Save failed ({Path.GetFileName(finalPath)}): {ex.Message}");
                return false;
            }
            finally
            {
                if (File.Exists(tmpPath)) { try { File.Delete(tmpPath); } catch { } }
            }
        }

        public static string GetCachePath(string cacheDir, string fingerprint)
        {
            var shortFp = fingerprint.Length >= 16 ? fingerprint.Substring(0, 16) : fingerprint;
            return Path.Combine(cacheDir, $"street-{shortFp}.zstr1");
        }

        public static void PruneOldCaches(string cacheDir, int keepLatest)
        {
            if (keepLatest <= 0 || !Directory.Exists(cacheDir)) return;
            var files = new DirectoryInfo(cacheDir).GetFiles("street-*.zstr1");
            if (files.Length <= keepLatest) return;
            Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (var i = keepLatest; i < files.Length; i++)
            {
                try { files[i].Delete(); } catch { }
            }
        }

        private static int AppendDirMetadata(IncrementalHash sha, string label, string dir, string pattern)
        {
            AppendUtf8(sha, $"dir:{label}\n");
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return 0;
            var files = Directory.GetFiles(dir, pattern);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                var fi = new FileInfo(f);
                AppendUtf8(sha, $"{fi.Name}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}\n");
            }
            return files.Length;
        }

        private static int AppendStreetSourceHashes(IncrementalHash sha)
        {
            var thisDir = ResolveThisSourceDir();
            var scriptsDir = string.IsNullOrEmpty(thisDir) ? null : Path.GetDirectoryName(thisDir);
            var worldDir = string.IsNullOrEmpty(scriptsDir) ? null : Path.Combine(scriptsDir, "World");
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir)) return 0;
            string[] tracked = { "GodotStreetscapeDresser.Load.cs", "GodotStreetscapeDresser.Lines.cs", "GodotStreetscapeDresser.Assets.cs", "GodotStreetscapeFields.cs" };
            var count = 0;
            foreach (var name in tracked)
            {
                var p = Path.Combine(worldDir, name);
                if (WorldCacheFastMemo.AppendNormalizedFile(sha, $"src:{name}\n", p)) count++;
            }
            return count;
        }

        private static void AppendUtf8(IncrementalHash sha, string s) => sha.AppendData(Encoding.UTF8.GetBytes(s));

        private static void WriteStringArray(BinaryWriter bw, string[] arr)
        {
            bw.Write(arr.Length);
            for (var i = 0; i < arr.Length; i++) bw.Write(arr[i] ?? "");
        }

        private static string[] ReadStringArray(BinaryReader br, int maxLen)
        {
            var n = br.ReadInt32();
            if (n < 0 || n > maxLen) return null;
            var arr = new string[n];
            for (var i = 0; i < n; i++) arr[i] = br.ReadString();
            return arr;
        }

        private static void WriteLampVectors(BinaryWriter bw, Vector3[] lamps)
        {
            var arr = lamps ?? Array.Empty<Vector3>();
            bw.Write(arr.Length * 3);
            if (arr.Length == 0) return;
            if (Unsafe.SizeOf<Vector3>() == sizeof(float) * 3)
            {
                bw.Write(MemoryMarshal.AsBytes(arr.AsSpan()));
                return;
            }
            for (var i = 0; i < arr.Length; i++) { bw.Write(arr[i].X); bw.Write(arr[i].Y); bw.Write(arr[i].Z); }
        }

        private static Vector3[] ReadLampVectors(BinaryReader br, int maxFloats)
        {
            var floatCount = br.ReadInt32();
            if (floatCount < 0 || floatCount > maxFloats || floatCount % 3 != 0) return null;
            if (floatCount == 0) return Array.Empty<Vector3>();
            var lamps = new Vector3[floatCount / 3];
            if (Unsafe.SizeOf<Vector3>() == sizeof(float) * 3)
            {
                var bytes = MemoryMarshal.AsBytes(lamps.AsSpan());
                var read = 0;
                while (read < bytes.Length)
                {
                    var r = br.BaseStream.Read(bytes.Slice(read));
                    if (r <= 0) return null;
                    read += r;
                }
                return lamps;
            }
            for (var i = 0; i < lamps.Length; i++) lamps[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
            return lamps;
        }

        private static void WriteStructArray<T>(BinaryWriter bw, T[] arr) where T : unmanaged
        {
            bw.Write(arr.Length);
            if (arr.Length > 0) bw.Write(MemoryMarshal.AsBytes(arr.AsSpan()));
        }

        private static T[] ReadStructArray<T>(BinaryReader br, int maxLen) where T : unmanaged
        {
            var n = br.ReadInt32();
            if (n < 0 || n > maxLen) return null;
            if (n == 0) return Array.Empty<T>();
            var arr = new T[n];
            var bytes = MemoryMarshal.AsBytes(arr.AsSpan());
            var read = 0;
            while (read < bytes.Length)
            {
                var r = br.BaseStream.Read(bytes.Slice(read));
                if (r <= 0) return null;
                read += r;
            }
            return arr;
        }
    }
}
