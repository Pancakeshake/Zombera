// GodotRoadMeshDiskCache.cs — Atomic, self-invalidating binary disk cache (ZRD1) for
// ZomberaSceneBuilder.BuildRoadNetworkMesh() (EXP-040). Eliminates ~600 ms of repeated
// RoadMeshStreamBuilder.BuildBinary + triangle winding/normal computation per boot & teleport
// while preserving bit-for-bit identical verts, normals, colors, tris & junctions.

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
    public sealed class RoadMeshCacheData
    {
        public int Tris;
        public int Juncs;
        public Vector3[] Verts = Array.Empty<Vector3>();
        public Vector3[] Norms = Array.Empty<Vector3>();
        public Color[] Cols = Array.Empty<Color>();
        public long FileBytes;
    }

    public readonly record struct RoadMeshCacheSelfTestReport(bool Ok, int Tris, int Verts, string Error)
    {
        public string FormatSmokeLine() =>
            $"[RoadMeshCache] SelfTest={(Ok ? "PASS" : "FAIL")} Tris={Tris} Verts={Verts}" + (Ok ? "" : $" Error={Error}");
    }

    public static class GodotRoadMeshDiskCache
    {
        private const uint CacheMagic = 0x3144525Au; // "ZRD1"
        private const uint CacheEndMagic = 0x444E455Au; // "ZEND"
        private const int FormatVersion = 2; // EXP-053: bump v1->v2 to invalidate pre-RoadHairpinFilletPass caches
        private const int MaxCacheFiles = 8;
        private static readonly FastDiskHitCache<RoadMeshCacheData> FastHitCache = new(4);

        public static bool IsDisabled() =>
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_ROAD_CACHE"), "1", StringComparison.Ordinal) ||
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal);

        public static string ResolveCacheDirectory() => WorldSimSceneLoader.ResolveCacheDirectory();

        private static string ResolveThisSourceDir([CallerFilePath] string callerPath = "") =>
            string.IsNullOrWhiteSpace(callerPath) ? null : Path.GetDirectoryName(callerPath);

        public static string ComputeFingerprint(LoadedWorldSimScene scene, Vector2 focus, float radius, out string fpSummary)
        {
            var fxBucket = (int)MathF.Round(focus.X / 100f);
            var fzBucket = (int)MathF.Round(focus.Y / 100f);
            var radInt = (int)MathF.Round(radius);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            GodotWorldSceneData.AppendCoastalGrade(sha, scene);
            AppendUtf8(sha, $"ZRD1-v{FormatVersion}|seed={scene?.Seed ?? 0}|r={scene?.Polylines?.Count ?? 0}|b={scene?.Buildings?.Count ?? 0}|c={scene?.Cities?.Count ?? 0}|fx={fxBucket}|fz={fzBucket}|rad={radInt}\n");
            var srcCount = AppendRoadSourceHashes(sha);
            var hex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            fpSummary = $"fx={fxBucket} fz={fzBucket} rad={radInt} src={srcCount}";
            return hex;
        }

        public static bool TryLoad(string cacheDir, string fingerprint, out RoadMeshCacheData data, out long loadMs)
        {
            data = null;
            loadMs = 0;
            if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir) || string.IsNullOrWhiteSpace(fingerprint)) return false;
            var path = GetCachePath(cacheDir, fingerprint);
            if (!File.Exists(path)) return false;

            var sw = Stopwatch.StartNew();
            if (FastHitCache.TryGet(path, fingerprint, out var memHit, out _))
            {
                sw.Stop();
                loadMs = sw.ElapsedMilliseconds;
                data = memHit;
                return true;
            }
            try
            {
                using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 20);
                using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
                if (br.ReadUInt32() != CacheMagic || br.ReadInt32() != FormatVersion) return false;
                if (!string.Equals(br.ReadString(), fingerprint, StringComparison.Ordinal)) return false;
                var tris = br.ReadInt32();
                var juncs = br.ReadInt32();
                var vertCount = br.ReadInt32();
                if (tris < 0 || vertCount < 0 || vertCount > 10_000_000 || vertCount != tris * 3) return false;

                var verts = ReadUnmanagedArray<Vector3>(fs, vertCount);
                var norms = ReadUnmanagedArray<Vector3>(fs, vertCount);
                var cols = ReadUnmanagedArray<Color>(fs, vertCount);
                if (verts == null || norms == null || cols == null) return false;
                if (br.ReadUInt32() != CacheEndMagic) return false;

                data = new RoadMeshCacheData { Tris = tris, Juncs = juncs, Verts = verts, Norms = norms, Cols = cols, FileBytes = fs.Length };
                FastHitCache.Put(path, fingerprint, fs.Length, data);
                sw.Stop();
                loadMs = sw.ElapsedMilliseconds;
                return true;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[RoadMeshCache] Corrupted cache ignored ({Path.GetFileName(path)}): {ex.Message}");
                return false;
            }
        }

        public static bool Save(string cacheDir, string fingerprint, int tris, int juncs, Vector3[] verts, Vector3[] norms, Color[] cols, out long saveMs, out long bytesWritten)
        {
            saveMs = 0;
            bytesWritten = 0;
            if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir) || string.IsNullOrWhiteSpace(fingerprint) || verts == null || norms == null || cols == null)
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
                    bw.Write(CacheMagic); bw.Write(FormatVersion); bw.Write(fingerprint);
                    bw.Write(tris); bw.Write(juncs); bw.Write(verts.Length);
                    if (verts.Length > 0)
                    {
                        bw.Write(MemoryMarshal.AsBytes(verts.AsSpan()));
                        bw.Write(MemoryMarshal.AsBytes(norms.AsSpan()));
                        bw.Write(MemoryMarshal.AsBytes(cols.AsSpan()));
                    }
                    bw.Write(CacheEndMagic); bw.Flush();
                    bytesWritten = fs.Length;
                }
                File.Move(tmpPath, finalPath, overwrite: true);
                FastHitCache.Put(finalPath, fingerprint, bytesWritten, new RoadMeshCacheData { Tris = tris, Juncs = juncs, Verts = verts, Norms = norms, Cols = cols, FileBytes = bytesWritten });
                PruneOldCaches(cacheDir, MaxCacheFiles);
                sw.Stop(); saveMs = sw.ElapsedMilliseconds;
                return true;
            }
            catch (Exception ex) { GD.PrintErr($"[RoadMeshCache] Save failed ({Path.GetFileName(finalPath)}): {ex.Message}"); return false; }
            finally { if (File.Exists(tmpPath)) { try { File.Delete(tmpPath); } catch { } } }
        }

        public static string GetCachePath(string cacheDir, string fingerprint) =>
            Path.Combine(cacheDir, $"road-{(fingerprint.Length >= 16 ? fingerprint.Substring(0, 16) : fingerprint)}.zrd1");

        public static void PruneOldCaches(string cacheDir, int keepLatest)
        {
            if (keepLatest <= 0 || !Directory.Exists(cacheDir)) return;
            var files = new DirectoryInfo(cacheDir).GetFiles("road-*.zrd1");
            if (files.Length <= keepLatest) return;
            Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (var i = keepLatest; i < files.Length; i++) { try { files[i].Delete(); } catch { } }
        }

        public static RoadMeshCacheSelfTestReport RunHeadlessSelfTest()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"zombera-zrd1-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var fp = "1122334455667788112233445566778811223344556677881122334455667788";
                var verts = new[] { new Vector3(1f, 2f, 3f), new Vector3(4f, 2f, 3f), new Vector3(1f, 2f, 8f), new Vector3(10f, 3f, 11f), new Vector3(12f, 3f, 11f), new Vector3(10f, 3f, 15f) };
                var norms = new[] { Vector3.Up, Vector3.Up, Vector3.Up, new Vector3(1f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(1f, 0f, 0f) };
                var cols = new[] { new Color(0.22f, 0.22f, 0.22f), new Color(0.22f, 0.22f, 0.22f), new Color(0.9f, 0.9f, 0.85f), new Color(0.4f, 0.4f, 0.4f), new Color(0.4f, 0.4f, 0.4f), new Color(0.4f, 0.4f, 0.4f) };

                if (!Save(tempDir, fp, 2, 1, verts, norms, cols, out _, out _)) return new RoadMeshCacheSelfTestReport(false, 0, 0, "Save failed");
                FastHitCache.Invalidate(GetCachePath(tempDir, fp));
                if (!TryLoad(tempDir, fp, out var loaded, out _)) return new RoadMeshCacheSelfTestReport(false, 0, 0, "TryLoad disk miss");
                if (loaded.Tris != 2 || loaded.Juncs != 1 || loaded.Verts.Length != 6 || loaded.Norms[4] != norms[4] || loaded.Cols[2] != cols[2] || loaded.Verts[5] != verts[5])
                    return new RoadMeshCacheSelfTestReport(false, 0, 0, "Roundtrip data mismatch");
                if (!TryLoad(tempDir, fp, out var fastHit, out var fastMs) || fastMs > 1 || fastHit.Verts.Length != 6)
                    return new RoadMeshCacheSelfTestReport(false, 0, 0, $"Fast cache hit failed (ms={fastMs})");
                if (TryLoad(tempDir, "9999999999999999112233445566778811223344556677881122334455667788", out _, out _))
                    return new RoadMeshCacheSelfTestReport(false, 0, 0, "Accepted mismatched fingerprint");
                var file = GetCachePath(tempDir, fp);
                var raw = File.ReadAllBytes(file);
                File.WriteAllBytes(file, raw.AsSpan(0, Math.Max(1, raw.Length - 8)).ToArray());
                if (TryLoad(tempDir, fp, out _, out _)) return new RoadMeshCacheSelfTestReport(false, 0, 0, "Accepted truncated file");
                for (var k = 0; k < 10; k++) Save(tempDir, $"{k:D16}112233445566778811223344556677881122334455667788", 2, 1, verts, norms, cols, out _, out _);
                if (Directory.GetFiles(tempDir, "road-*.zrd1").Length > MaxCacheFiles) return new RoadMeshCacheSelfTestReport(false, 0, 0, "LRU cap exceeded");
                return new RoadMeshCacheSelfTestReport(true, loaded.Tris, loaded.Verts.Length, "");
            }
            catch (Exception ex) { return new RoadMeshCacheSelfTestReport(false, 0, 0, ex.Message); }
            finally { if (Directory.Exists(tempDir)) { try { Directory.Delete(tempDir, recursive: true); } catch { } } }
        }

        private static int AppendRoadSourceHashes(IncrementalHash sha)
        {
            var thisDir = ResolveThisSourceDir();
            var scriptsDir = string.IsNullOrEmpty(thisDir) ? null : Path.GetDirectoryName(thisDir);
            var spikeDir = string.IsNullOrEmpty(scriptsDir) ? null : Path.GetDirectoryName(scriptsDir);
            var toolsDir = string.IsNullOrEmpty(spikeDir) ? null : Path.GetDirectoryName(spikeDir);
            var count = 0;
            var builderPath = string.IsNullOrEmpty(scriptsDir) ? null : Path.Combine(scriptsDir, "ZomberaSceneBuilder.cs");
            if (!string.IsNullOrEmpty(builderPath) && File.Exists(builderPath)) { AppendRoadMethodHash(sha, "ZomberaSceneBuilder.BuildRoadNetworkMesh", builderPath); count++; }
            var worldScriptsDir = string.IsNullOrEmpty(scriptsDir) ? null : Path.Combine(scriptsDir, "World");
            if (!string.IsNullOrEmpty(worldScriptsDir) && Directory.Exists(worldScriptsDir))
            {
                var roadPasses = Directory.GetFiles(worldScriptsDir, "*Road*.cs");
                Array.Sort(roadPasses, StringComparer.OrdinalIgnoreCase);
                foreach (var rp in roadPasses) { AppendFileHash(sha, $"World/{Path.GetFileName(rp)}", rp); count++; }
            }
            var wsDir = string.IsNullOrEmpty(toolsDir) ? null : Path.Combine(toolsDir, "orch-hub", "src", "ZomberaOrchHub.WorldSim");
            if (!string.IsNullOrEmpty(wsDir) && Directory.Exists(wsDir))
            {
                var files = Directory.GetFiles(wsDir, "RoadMeshStreamBuilder*.cs");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files) { AppendFileHash(sha, Path.GetFileName(f), f); count++; }
            }
            return count;
        }

        // Hash only the BuildRoadNetworkMesh method body so non-road edits to ZomberaSceneBuilder.cs (sky, water, proxy hooks)
        // never cause false ZRD1 misses across rounds (EXP-047). Falls back to full file if the signature is absent.
        private static void AppendRoadMethodHash(IncrementalHash sha, string label, string path)
        {
            var text = WorldCacheFastMemo.GetNormalizedText(path);
            if (text == null) return;
            var start = text.IndexOf("BuildRoadNetworkMesh(", StringComparison.Ordinal);
            if (start < 0) { AppendFileHash(sha, label, path); return; }
            var openBrace = text.IndexOf('{', start);
            if (openBrace < 0) { AppendFileHash(sha, label, path); return; }
            var end = FindMatchingBrace(text, openBrace);
            var slice = end > openBrace ? text.Substring(start, end - start + 1) : text.Substring(start);
            AppendUtf8(sha, $"src:{label}\n");
            sha.AppendData(Encoding.UTF8.GetBytes(slice));
        }

        private static int FindMatchingBrace(string text, int openIndex)
        {
            var depth = 0;
            for (var i = openIndex; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}' && --depth == 0) return i;
            }
            return -1;
        }

        private static void AppendFileHash(IncrementalHash sha, string label, string path) =>
            WorldCacheFastMemo.AppendNormalizedFile(sha, $"src:{label}\n", path);

        private static void AppendUtf8(IncrementalHash sha, string s) => sha.AppendData(Encoding.UTF8.GetBytes(s));

        private static T[] ReadUnmanagedArray<T>(Stream fs, int count) where T : unmanaged
        {
            if (count == 0) return Array.Empty<T>();
            var arr = new T[count];
            var bytes = MemoryMarshal.AsBytes(arr.AsSpan());
            var read = 0;
            while (read < bytes.Length)
            {
                var r = fs.Read(bytes.Slice(read));
                if (r <= 0) return null;
                read += r;
            }
            return arr;
        }
    }
}
