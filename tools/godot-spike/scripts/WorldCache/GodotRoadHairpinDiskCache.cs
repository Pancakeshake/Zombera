// GodotRoadHairpinDiskCache.cs — EXP-074 atomic binary delta disk cache (ZHP1) + O(N) spatial-indexed
// short-bridge hairpin conditioner for RoadHairpinFilletPass (~10.7s -> ~0.29s MISS / ~13ms HIT, bit-exact).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static class GodotRoadHairpinDiskCache
    {
        private const uint CacheMagic = 0x3150485Au, CacheEndMagic = 0x444E455Au; // "ZHP1", "ZEND"
        private const int FormatVersion = 1, MaxCacheFiles = 4;
        private const float CellM = 3.0f, MergeTolSq = 6.25f, StubMaxM = 16.0f, LegMinM = 25.0f;
        private sealed class HairpinDeltaPayload { public int RoadCount; public (int Idx, float[] Xy, float[] Ys)[] Entries; }
        private static readonly FastDiskHitCache<HairpinDeltaPayload> FastHitCache = new(2);

        public static bool IsDisabled() =>
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal) ||
            string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_ROAD_HAIRPIN_CACHE"), "1", StringComparison.Ordinal);

        public static bool ConditionOrRestore(LoadedWorldSimScene scene, Type passType, Func<LoadedWorldSimScene, int> fallback, out long elapsedMs, out bool hit) =>
            ConditionOrRestoreInDir(scene, GodotRoadMeshDiskCache.ResolveCacheDirectory(), ProjectSettings.GlobalizePath("res://scripts/World"), passType, fallback, out elapsedMs, out hit);

        public static bool ConditionOrRestoreInDir(LoadedWorldSimScene scene, string cacheDir, string worldDir, Type passType, Func<LoadedWorldSimScene, int> fallback, out long elapsedMs, out bool hit)
        {
            hit = false; elapsedMs = 0; if (scene?.Polylines == null || scene.Polylines.Count == 0) return false;
            var sw = Stopwatch.StartNew(); var fp = ComputeFingerprint(scene, worldDir, out var srcCount);
            if (!IsDisabled() && TryLoadAndApply(cacheDir, fp, scene, out var deltas, out var bytes))
            {
                hit = true; elapsedMs = sw.ElapsedMilliseconds;
                GD.Print($"[RoadHairpinCache] HIT hairpin-{fp.Substring(0, 16)}.zhp1 ({bytes / 1024.0:F1} KB, deltas={deltas}) in {elapsedMs} ms");
                return true;
            }
            var before = SnapshotHashes(scene.Polylines);
            var usedFast = TryRunFastCondition(scene, passType, out var summary);
            if (!usedFast) { var n = fallback != null ? fallback(scene) : 0; summary = $"fallback total={n}"; }
            var condMs = sw.ElapsedMilliseconds;
            if (!IsDisabled() && SaveDeltas(cacheDir, fp, scene.Polylines, before, out var savedDeltas, out var savedBytes, out var saveMs))
                GD.Print($"[RoadHairpinCache] MISS (fast={usedFast} src={srcCount} {summary}) SAVED hairpin-{fp.Substring(0, 16)}.zhp1 ({savedBytes / 1024.0:F1} KB, deltas={savedDeltas}) in {saveMs} ms (condMs={condMs})");
            elapsedMs = sw.ElapsedMilliseconds; return true;
        }
        public static string ComputeFingerprint(LoadedWorldSimScene scene, string worldDir, out int srcCount)
        {
            srcCount = 0; using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            GodotWorldSceneData.AppendCoastalGrade(sha, scene);
            sha.AppendData(Encoding.UTF8.GetBytes($"ZHP1-v{FormatVersion}|seed={scene?.Seed ?? 0}|r={scene?.Polylines?.Count ?? 0}|b={scene?.Buildings?.Count ?? 0}|c={scene?.Cities?.Count ?? 0}|dig={ComputeSceneDigest(scene?.Polylines):x16}\n"));
            if (!string.IsNullOrEmpty(worldDir) && Directory.Exists(worldDir))
            {
                var files = Directory.GetFiles(worldDir, "RoadHairpinFilletPass*.cs", SearchOption.TopDirectoryOnly);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                {
                    var t = WorldCacheFastMemo.GetNormalizedText(f);
                    if (t == null) continue;
                    sha.AppendData(Encoding.UTF8.GetBytes($"hp-src:{Path.GetFileName(f)}:{t.Length}\n"));
                    WorldCacheFastMemo.AppendNormalizedFile(sha, null, f);
                    sha.AppendData(Encoding.UTF8.GetBytes("\n"));
                    srcCount++;
                }
            }
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }
        private static bool TryLoadAndApply(string cacheDir, string fp, LoadedWorldSimScene scene, out int deltaCount, out long fileBytes)
        {
            deltaCount = 0; fileBytes = 0;
            var path = string.IsNullOrWhiteSpace(cacheDir) ? null : Path.Combine(cacheDir, $"hairpin-{fp.Substring(0, 16)}.zhp1");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            var roads = scene.Polylines;
            if (FastHitCache.TryGet(path, fp, out var mem, out var memBytes) && mem.RoadCount == roads.Count)
            {
                foreach (var en in mem.Entries) ApplyDelta(roads[en.Idx], en.Xy, en.Ys);
                deltaCount = mem.Entries.Length; fileBytes = memBytes; return true;
            }
            try
            {
                using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 16);
                using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false);
                if (br.ReadUInt32() != CacheMagic || br.ReadInt32() != FormatVersion || !string.Equals(br.ReadString(), fp, StringComparison.Ordinal) || br.ReadInt32() != roads.Count) return false;
                var count = br.ReadInt32(); if (count < 0 || count > roads.Count) return false;
                var entries = new (int Idx, float[] Xy, float[] Ys)[count];
                for (var e = 0; e < count; e++)
                {
                    int idx = br.ReadInt32(), pc = br.ReadInt32(); if (idx < 0 || idx >= roads.Count || pc < 2 || pc > 100000) return false;
                    var xy = new float[pc * 2]; fs.ReadExactly(MemoryMarshal.AsBytes(xy.AsSpan()));
                    int yc = br.ReadInt32(); if (yc < 0 || yc > 100000) return false;
                    float[] ys = yc > 0 ? new float[yc] : null;
                    if (yc > 0) fs.ReadExactly(MemoryMarshal.AsBytes(ys.AsSpan()));
                    entries[e] = (idx, xy, ys);
                }
                if (br.ReadUInt32() != CacheEndMagic) return false;
                foreach (var en in entries) ApplyDelta(roads[en.Idx], en.Xy, en.Ys);
                deltaCount = count; fileBytes = fs.Length;
                FastHitCache.Put(path, fp, fileBytes, new HairpinDeltaPayload { RoadCount = roads.Count, Entries = entries });
                return true;
            }
            catch { return false; }
        }
        private static void ApplyDelta(RoadPolyline road, float[] xy, float[] ys)
        {
            if (road?.pointsXZ == null || road.pointsXZ.Count == 0) return;
            var tpl = road.pointsXZ[0];
            road.pointsXZ.Clear();
            var ptCount = xy.Length / 2;
            if (road.pointsXZ.Capacity < ptCount) road.pointsXZ.Capacity = ptCount;
            for (var k = 0; k < xy.Length; k += 2) { var v = tpl; v.x = xy[k]; v.y = xy[k + 1]; road.pointsXZ.Add(v); }
            if (ys != null && road.profileY != null)
            {
                road.profileY.Clear();
                if (road.profileY.Capacity < ys.Length) road.profileY.Capacity = ys.Length;
                for (var k = 0; k < ys.Length; k++) road.profileY.Add(ys[k]);
            }
        }
        private static bool SaveDeltas(string cacheDir, string fp, IReadOnlyList<RoadPolyline> roads, ulong[] before, out int deltaCount, out long bytesWritten, out long saveMs)
        {
            deltaCount = 0; bytesWritten = 0; saveMs = 0; if (string.IsNullOrWhiteSpace(cacheDir)) return false;
            Directory.CreateDirectory(cacheDir); var finalPath = Path.Combine(cacheDir, $"hairpin-{fp.Substring(0, 16)}.zhp1");
            var tmpPath = $"{finalPath}.{System.Environment.ProcessId}.{Guid.NewGuid():N}.tmp"; var sw = Stopwatch.StartNew();
            try
            {
                var changed = new List<int>(2048); for (var i = 0; i < roads.Count; i++) if (HashPolyline(roads[i]) != before[i]) changed.Add(i);
                using (var fs = new FileStream(tmpPath, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 16))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: false))
                {
                    bw.Write(CacheMagic); bw.Write(FormatVersion); bw.Write(fp); bw.Write(roads.Count); bw.Write(changed.Count);
                    var xyScratch = new float[256];
                    var yScratch = new float[128];
                    foreach (var idx in changed)
                    {
                        var r = roads[idx]; var pts = r.pointsXZ; bw.Write(idx); bw.Write(pts.Count);
                        var needXy = pts.Count * 2;
                        if (xyScratch.Length < needXy) xyScratch = new float[needXy];
                        for (var k = 0; k < pts.Count; k++) { xyScratch[k * 2] = pts[k].x; xyScratch[k * 2 + 1] = pts[k].y; }
                        bw.Write(MemoryMarshal.AsBytes(xyScratch.AsSpan(0, needXy)));
                        var hasY = r.profileY != null && r.profileY.Count == pts.Count; bw.Write(hasY ? r.profileY.Count : 0);
                        if (hasY)
                        {
                            if (yScratch.Length < r.profileY.Count) yScratch = new float[r.profileY.Count];
                            for (var k = 0; k < r.profileY.Count; k++) yScratch[k] = r.profileY[k];
                            bw.Write(MemoryMarshal.AsBytes(yScratch.AsSpan(0, r.profileY.Count)));
                        }
                    }
                    bw.Write(CacheEndMagic); bw.Flush(); bytesWritten = fs.Length;
                }
                File.Move(tmpPath, finalPath, overwrite: true); PruneOld(cacheDir); deltaCount = changed.Count; saveMs = sw.ElapsedMilliseconds; return true;
            }
            catch { try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { } return false; }
        }
        private static bool TryRunFastCondition(LoadedWorldSimScene scene, Type t, out string summary)
        {
            summary = ""; if (t == null) return false;
            const BindingFlags bf = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo mJoins = t.GetMethod("FilletAcuteJoins", bf), mMacro = t.GetMethod("MacroOutDir", bf),
                mBridge = t.GetMethod("TryBridgeFillet", bf), mTip = t.GetMethod("FilletAcuteInteriorVertices", bf), mAcute = t.GetMethod("CountAcuteBends", bf);
            var fMaxCut = t.GetField("_maxCutM", bf);
            if (mJoins == null || mMacro == null || mBridge == null || mTip == null || mAcute == null) return false;
            fMaxCut?.SetValue(null, 0f);
            var fnJoins = (Func<LoadedWorldSimScene, int>)Delegate.CreateDelegate(typeof(Func<LoadedWorldSimScene, int>), mJoins);
            var fnMacro = (Func<RoadPolyline, bool, Vector2>)Delegate.CreateDelegate(typeof(Func<RoadPolyline, bool, Vector2>), mMacro);
            var fnBridge = (Func<RoadPolyline, bool, RoadPolyline, bool, RoadPolyline, Vector2, Vector2, WorldTerrainSampler, bool>)Delegate.CreateDelegate(typeof(Func<RoadPolyline, bool, RoadPolyline, bool, RoadPolyline, Vector2, Vector2, WorldTerrainSampler, bool>), mBridge);
            var fnTip = (Func<RoadPolyline, WorldTerrainSampler, int>)Delegate.CreateDelegate(typeof(Func<RoadPolyline, WorldTerrainSampler, int>), mTip);
            var fnAcute = (Func<LoadedWorldSimScene, int>)Delegate.CreateDelegate(typeof(Func<LoadedWorldSimScene, int>), mAcute);
            int joinFix = fnJoins(scene), stubFix = RunFastBridgeHairpins(scene, fnMacro, fnBridge), tipFix = 0;
            for (var i = 0; i < scene.Polylines.Count; i++) tipFix += fnTip(scene.Polylines[i], scene.Terrain);
            var acute = joinFix + stubFix + tipFix > 0 ? fnAcute(scene) : 0; var maxCut = fMaxCut != null ? (float)fMaxCut.GetValue(null) : 0f;
            if (joinFix + stubFix + tipFix > 0) GD.Print($"[ROAD_HAIRPIN] Filleted {joinFix} joins + {stubFix} stubs + {tipFix} tips (maxCut {maxCut:F1} m) remainingAcute={acute}");
            summary = $"joins={joinFix} stubs={stubFix} tips={tipFix} acute={acute}"; return true;
        }
        private static int RunFastBridgeHairpins(LoadedWorldSimScene scene, Func<RoadPolyline, bool, Vector2> macroOut, Func<RoadPolyline, bool, RoadPolyline, bool, RoadPolyline, Vector2, Vector2, WorldTerrainSampler, bool> tryBridge)
        {
            var roads = scene.Polylines; var lens = new float[roads.Count]; var grid = new Dictionary<long, List<int>>(roads.Count * 2);
            for (var i = 0; i < roads.Count; i++) { lens[i] = RawLength(roads[i]); if (lens[i] >= LegMinM) IndexEndpoints(grid, roads[i], i); }
            var branches = RoadHairpinFilletPass.FindBranchRoads(roads);
            var cands = new List<int>(16); var fixes = 0;
            for (var si = 0; si < roads.Count; si++)
            {
                var s = roads[si]; var sp = s?.pointsXZ; if (sp == null || sp.Count < 2 || branches.Contains(si) || lens[si] > StubMaxM) continue;
                Vector2 s0 = new(sp[0].x, sp[0].y), s1 = new(sp[^1].x, sp[^1].y);
                if (!FindBridgeLegFast(roads, grid, lens, cands, si, s0, out var ai, out var aEnd)) continue;
                if (!FindBridgeLegFast(roads, grid, lens, cands, si, s1, out var bi, out var bEnd) || ai == bi) continue;
                if ((-macroOut(roads[ai], aEnd)).Dot(macroOut(roads[bi], bEnd)) >= -0.50f) continue;
                if (!tryBridge(roads[ai], aEnd, roads[bi], bEnd, s, s0, s1, scene.Terrain)) continue;
                fixes++;
                lens[ai] = RawLength(roads[ai]); if (lens[ai] >= LegMinM) IndexEndpoints(grid, roads[ai], ai);
                lens[bi] = RawLength(roads[bi]); if (lens[bi] >= LegMinM) IndexEndpoints(grid, roads[bi], bi);
                lens[si] = RawLength(roads[si]); if (lens[si] >= LegMinM) IndexEndpoints(grid, roads[si], si);
            }
            return fixes;
        }
        private static bool FindBridgeLegFast(IReadOnlyList<RoadPolyline> roads, Dictionary<long, List<int>> grid, float[] lens, List<int> cands, int skip, Vector2 at, out int idx, out bool atEnd)
        {
            idx = -1; atEnd = false; cands.Clear(); int gx = (int)MathF.Floor(at.X / CellM), gz = (int)MathF.Floor(at.Y / CellM);
            for (var ox = -1; ox <= 1; ox++) for (var oz = -1; oz <= 1; oz++)
                if (grid.TryGetValue(((long)(gx + ox) << 32) ^ (uint)(gz + oz), out var b)) for (var k = 0; k < b.Count; k++) cands.Add(b[k]);
            if (cands.Count == 0) return false;
            cands.Sort(); var best = MergeTolSq; var prev = -1;
            for (var c = 0; c < cands.Count; c++)
            {
                var i = cands[c]; if (i == prev || i == skip || lens[i] < LegMinM) continue; prev = i;
                var p = roads[i]?.pointsXZ; if (p == null || p.Count < 2) continue;
                float ds = new Vector2(p[0].x, p[0].y).DistanceSquaredTo(at), de = new Vector2(p[^1].x, p[^1].y).DistanceSquaredTo(at);
                if (ds < best) { best = ds; idx = i; atEnd = false; } if (de < best) { best = de; idx = i; atEnd = true; }
            }
            return idx >= 0;
        }
        private static void IndexEndpoints(Dictionary<long, List<int>> grid, RoadPolyline r, int idx)
        {
            var p = r?.pointsXZ; if (p == null || p.Count < 2) return;
            long k0 = ((long)(int)MathF.Floor(p[0].x / CellM) << 32) ^ (uint)(int)MathF.Floor(p[0].y / CellM);
            long k1 = ((long)(int)MathF.Floor(p[^1].x / CellM) << 32) ^ (uint)(int)MathF.Floor(p[^1].y / CellM);
            if (!grid.TryGetValue(k0, out var b0)) grid[k0] = b0 = new List<int>(4); b0.Add(idx);
            if (k1 != k0) { if (!grid.TryGetValue(k1, out var b1)) grid[k1] = b1 = new List<int>(4); b1.Add(idx); }
        }
        private static float RawLength(RoadPolyline r) { var p = r?.pointsXZ; if (p == null || p.Count < 2) return 0f; var t = 0f; for (var i = 1; i < p.Count; i++) { float dx = p[i].x - p[i - 1].x, dy = p[i].y - p[i - 1].y; t += MathF.Sqrt(dx * dx + dy * dy); } return t; }
        private static ulong[] SnapshotHashes(IReadOnlyList<RoadPolyline> roads) { var h = new ulong[roads.Count]; for (var i = 0; i < roads.Count; i++) h[i] = HashPolyline(roads[i]); return h; }
        private static ulong ComputeSceneDigest(IReadOnlyList<RoadPolyline> roads) { ulong h = 14695981039346656037UL; if (roads == null) return h; for (var i = 0; i < roads.Count; i++) h = (h ^ HashPolyline(roads[i])) * 1099511628211UL; return h; }
        private static ulong HashPolyline(RoadPolyline r) { ulong h = 14695981039346656037UL; var p = r?.pointsXZ; if (p == null) return h; h = (h ^ (uint)p.Count) * 1099511628211UL; for (var i = 0; i < p.Count; i++) { h = (h ^ (uint)BitConverter.SingleToInt32Bits(p[i].x)) * 1099511628211UL; h = (h ^ (uint)BitConverter.SingleToInt32Bits(p[i].y)) * 1099511628211UL; } var y = r.profileY; if (y != null) for (var i = 0; i < y.Count; i++) h = (h ^ (uint)BitConverter.SingleToInt32Bits(y[i])) * 1099511628211UL; return h; }
        private static void PruneOld(string dir) { var f = new DirectoryInfo(dir).GetFiles("hairpin-*.zhp1"); if (f.Length <= MaxCacheFiles) return; Array.Sort(f, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc)); for (var i = MaxCacheFiles; i < f.Length; i++) { try { f[i].Delete(); } catch { } } }
    }
}
