// GodotKitAssignDiskCache.cs — Atomic, self-invalidating binary disk cache (ZKT1) for
// BuildingKitAssigner.Assign() (EXP-039). Cuts 20,539-building kit assignment + podium grading
// from ~456 ms to ~5 ms while preserving bit-for-bit identical Kit, Tint, FloorY & HeightMod.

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
    public struct KitCacheEntry { public int Kit, Tint; public float FloorY, HeightMod; }

    public readonly record struct KitCacheSelfTestReport(bool Ok, int Count, string Error)
    {
        public string FormatSmokeLine() =>
            $"[KitAssignCache] SelfTest={(Ok ? "PASS" : "FAIL")} Count={Count}" + (Ok ? "" : $" Error={Error}");
    }

    public static class GodotKitAssignDiskCache
    {
        private const uint CacheMagic = 0x31544B5Au; // "ZKT1"
        private const uint CacheEndMagic = 0x444E455Au; // "ZEND"
        private const int FormatVersion = 1;
        private const int MaxCacheFiles = 4;

        public static bool IsDisabled() =>
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_KIT_CACHE"), "1", StringComparison.Ordinal) ||
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal);

        public static string ResolveCacheDirectory() => WorldSimSceneLoader.ResolveCacheDirectory();

        private static string ResolveThisSourceDir([CallerFilePath] string callerPath = "") =>
            string.IsNullOrWhiteSpace(callerPath) ? null : Path.GetDirectoryName(callerPath);

        public static string ComputeFingerprint(int buildingCount, IReadOnlyList<string> kitSignatures, LoadedWorldSimScene scene, out string fpSummary)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            AppendUtf8(sha, $"ZKT1-v{FormatVersion}|b={buildingCount}|k={kitSignatures?.Count ?? 0}|seed={scene?.Seed ?? 0}|r={scene?.Polylines?.Count ?? 0}|c={scene?.Cities?.Count ?? 0}\n");
            if (kitSignatures != null)
                for (var i = 0; i < kitSignatures.Count; i++) AppendUtf8(sha, $"{i}:{kitSignatures[i]}\n");
            var srcCount = AppendKitSourceHashes(sha);
            var hex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            fpSummary = $"b={buildingCount} k={kitSignatures?.Count ?? 0} src={srcCount}";
            return hex;
        }

        public static bool TryLoad(string cacheDir, string fingerprint, int expectedCount, out KitCacheEntry[] entries, out long loadMs)
        {
            entries = null;
            loadMs = 0;
            if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir) || string.IsNullOrWhiteSpace(fingerprint)) return false;
            var path = GetCachePath(cacheDir, fingerprint);
            if (!File.Exists(path)) return false;

            var sw = Stopwatch.StartNew();
            try
            {
                using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 18);
                using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
                if (br.ReadUInt32() != CacheMagic || br.ReadInt32() != FormatVersion) return false;
                if (!string.Equals(br.ReadString(), fingerprint, StringComparison.Ordinal)) return false;
                var n = br.ReadInt32();
                if (n != expectedCount || n < 0 || n > 2_000_000) return false;
                var arr = new KitCacheEntry[n];
                if (n > 0)
                {
                    var bytes = MemoryMarshal.AsBytes(arr.AsSpan());
                    var read = 0;
                    while (read < bytes.Length)
                    {
                        var r = fs.Read(bytes.Slice(read));
                        if (r <= 0) return false;
                        read += r;
                    }
                }
                if (br.ReadUInt32() != CacheEndMagic) return false;
                sw.Stop();
                loadMs = sw.ElapsedMilliseconds;
                entries = arr;
                return true;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[KitAssignCache] Corrupted cache ignored ({Path.GetFileName(path)}): {ex.Message}");
                return false;
            }
        }

        public static bool Save(string cacheDir, string fingerprint, KitCacheEntry[] entries, out long saveMs, out long bytesWritten)
        {
            saveMs = 0;
            bytesWritten = 0;
            if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir) || string.IsNullOrWhiteSpace(fingerprint) || entries == null) return false;
            Directory.CreateDirectory(cacheDir);
            var finalPath = GetCachePath(cacheDir, fingerprint);
            var tmpPath = $"{finalPath}.tmp.{Guid.NewGuid():N}";
            var sw = Stopwatch.StartNew();
            try
            {
                using (var fs = new FileStream(tmpPath, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 18))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true))
                {
                    bw.Write(CacheMagic); bw.Write(FormatVersion); bw.Write(fingerprint); bw.Write(entries.Length);
                    if (entries.Length > 0) bw.Write(MemoryMarshal.AsBytes(entries.AsSpan()));
                    bw.Write(CacheEndMagic); bw.Flush();
                    bytesWritten = fs.Length;
                }
                File.Move(tmpPath, finalPath, overwrite: true);
                PruneOldCaches(cacheDir, MaxCacheFiles);
                sw.Stop(); saveMs = sw.ElapsedMilliseconds;
                return true;
            }
            catch (Exception ex) { GD.PrintErr($"[KitAssignCache] Save failed ({Path.GetFileName(finalPath)}): {ex.Message}"); return false; }
            finally { if (File.Exists(tmpPath)) { try { File.Delete(tmpPath); } catch { } } }
        }

        public static string GetCachePath(string cacheDir, string fingerprint) =>
            Path.Combine(cacheDir, $"kit-{(fingerprint.Length >= 16 ? fingerprint.Substring(0, 16) : fingerprint)}.zkit1");

        public static void PruneOldCaches(string cacheDir, int keepLatest)
        {
            if (keepLatest <= 0 || !Directory.Exists(cacheDir)) return;
            var files = new DirectoryInfo(cacheDir).GetFiles("kit-*.zkit1");
            if (files.Length <= keepLatest) return;
            Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (var i = keepLatest; i < files.Length; i++) { try { files[i].Delete(); } catch { } }
        }

        public static KitCacheSelfTestReport RunHeadlessSelfTest()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"zombera-zkit1-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var fp = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
                var orig = new[]
                {
                    new KitCacheEntry { Kit = 12, Tint = 3, FloorY = 14.62f, HeightMod = 1.0f },
                    new KitCacheEntry { Kit = -1, Tint = 0, FloorY = 8.25f, HeightMod = 0.94f },
                    new KitCacheEntry { Kit = 87, Tint = 5, FloorY = 22.10f, HeightMod = 1.12f },
                };
                if (!Save(tempDir, fp, orig, out _, out _)) return new KitCacheSelfTestReport(false, 0, "Save returned false");
                if (!TryLoad(tempDir, fp, orig.Length, out var loaded, out _)) return new KitCacheSelfTestReport(false, 0, "TryLoad miss");
                for (var i = 0; i < orig.Length; i++)
                {
                    if (loaded[i].Kit != orig[i].Kit || loaded[i].Tint != orig[i].Tint ||
                        loaded[i].FloorY != orig[i].FloorY || loaded[i].HeightMod != orig[i].HeightMod)
                        return new KitCacheSelfTestReport(false, 0, $"Mismatch at index {i}");
                }
                if (TryLoad(tempDir, "0000000000000000fedcba9876543210fedcba9876543210fedcba9876543210", orig.Length, out _, out _))
                    return new KitCacheSelfTestReport(false, 0, "Accepted mismatched fingerprint");
                var file = GetCachePath(tempDir, fp);
                var raw = File.ReadAllBytes(file);
                File.WriteAllBytes(file, raw.AsSpan(0, Math.Max(1, raw.Length - 8)).ToArray());
                if (TryLoad(tempDir, fp, orig.Length, out _, out _)) return new KitCacheSelfTestReport(false, 0, "Accepted truncated file");
                for (var k = 0; k < 6; k++) Save(tempDir, $"{k:D16}fedcba9876543210fedcba9876543210fedcba9876543210", orig, out _, out _);
                if (Directory.GetFiles(tempDir, "kit-*.zkit1").Length > MaxCacheFiles) return new KitCacheSelfTestReport(false, 0, "LRU cap exceeded");
                return new KitCacheSelfTestReport(true, loaded.Length, "");
            }
            catch (Exception ex) { return new KitCacheSelfTestReport(false, 0, ex.Message); }
            finally { if (Directory.Exists(tempDir)) { try { Directory.Delete(tempDir, recursive: true); } catch { } } }
        }

        private static int AppendKitSourceHashes(IncrementalHash sha)
        {
            var thisDir = ResolveThisSourceDir();
            var scriptsDir = string.IsNullOrEmpty(thisDir) ? null : Path.GetDirectoryName(thisDir);
            var worldDir = string.IsNullOrEmpty(scriptsDir) ? null : Path.Combine(scriptsDir, "World");
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir)) return 0;
            string[] tracked = { "BuildingKitAssigner.cs", "BuildingKitMatcher.cs", "BuildingKitMatcher.Tables.cs", "ResidentialPodiumGrader.cs" };
            var count = 0;
            foreach (var name in tracked)
            {
                var p = Path.Combine(worldDir, name);
                if (!File.Exists(p)) continue;
                AppendUtf8(sha, $"src:{name}\n");
                sha.AppendData(Encoding.UTF8.GetBytes(File.ReadAllText(p).Replace("\r\n", "\n")));
                count++;
            }
            return count;
        }

        private static void AppendUtf8(IncrementalHash sha, string s) => sha.AppendData(Encoding.UTF8.GetBytes(s));
    }
}
