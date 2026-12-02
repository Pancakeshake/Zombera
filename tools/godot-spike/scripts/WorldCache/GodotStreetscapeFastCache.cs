// GodotStreetscapeFastCache.cs — EXP-075 parallel Z-band + bulk binary disk cache (ZSF1) for
// GodotStreetscapeFields._road and MemoryMarshal binary cache (ZPL1) for static placements/*.json.
// Slashes StreetCache MISS fieldsMs (~1.1s -> ~160ms MISS / ~22ms HIT) & parseMs (~910ms -> ~33ms HIT), bit-exact.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct CachedItemRec { public int PrefabId; public float X, Y, Z, Yaw, Sx, Sy, Sz; }
    public struct CachedLineRec { public int PrefabId; public float Piece; public Vector3[] Points; }
    public sealed class CachedPlacementGroup { public string[] Pool = Array.Empty<string>(); public CachedItemRec[][] FileItems = Array.Empty<CachedItemRec[]>(); public CachedLineRec[][] FileLines = Array.Empty<CachedLineRec[]>(); }

    public static class GodotStreetscapeFastCache
    {
        private const uint FieldsMagic = 0x3146535Au, PlacesMagic = 0x314C505Au, EndMagic = 0x444E455Au;
        private const int FormatVersion = 2, MaxCacheFiles = 4;
        private const float RoadCellM = 2f, RoadUnitM = 0.02f, RoadFarM = 255f * RoadUnitM;
        private sealed class RawFieldEntry { public int Rw, Rh; public byte[] Road; }
        private static readonly FastDiskHitCache<RawFieldEntry> FastFieldsCache = new(2);
        private static readonly FastDiskHitCache<Dictionary<string, CachedPlacementGroup>> FastPlacesCache = new(2);
        public static bool IsDisabled() => string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_WORLDSIM_CACHE"), "1", StringComparison.Ordinal) || string.Equals(System.Environment.GetEnvironmentVariable("ZOMBERA_DISABLE_STREET_CACHE"), "1", StringComparison.Ordinal);
        public static object BuildOrRestoreFields(Type fieldsType, LoadedWorldSimScene scene, Array buildings, float worldX, float worldZ, out long ms, out bool hit) => BuildOrRestoreFieldsInDir(fieldsType, scene, buildings, worldX, worldZ, GodotStreetscapeDiskCache.ResolveCacheDirectory(), ProjectSettings.GlobalizePath("res://scripts/World"), out ms, out hit);
        public static object BuildOrRestoreFieldsInDir(Type fieldsType, LoadedWorldSimScene scene, Array buildings, float worldX, float worldZ, string cacheDir, string worldDir, out long ms, out bool hit)
        {
            var sw = Stopwatch.StartNew(); hit = false; int rw = (int)MathF.Ceiling(worldX / RoadCellM) + 1, rh = (int)MathF.Ceiling(worldZ / RoadCellM) + 1;
            var fp = ComputeFieldsFp(scene, rw, rh, worldDir); long fBytes = 0;
            byte[] road = (!IsDisabled() && TryLoadRaw(cacheDir, fp, rw, rh, out var cached, out fBytes)) ? cached : null;
            if (road != null) hit = true; else { road = RasterRoadsParallel(scene?.Polylines, rw, rh); if (!IsDisabled()) SaveRaw(cacheDir, fp, rw, rh, road, out fBytes); }
            var obj = TryHydrateFields(fieldsType, road, rw, rh, buildings); ms = sw.ElapsedMilliseconds;
            if (obj != null) GD.Print($"[StreetFieldsCache] {(hit ? "HIT" : "MISS")} fields-{fp.Substring(0, 16)}.zsf1 ({fBytes / 1048576.0:F1} MB, {rw}x{rh}) in {ms} ms");
            return obj;
        }
        private static byte[] RasterRoadsParallel(IReadOnlyList<RoadPolyline> polylines, int rw, int rh)
        {
            var road = new byte[rw * rh]; Array.Fill(road, (byte)255); if (polylines == null || polylines.Count == 0) return road;
            var segs = new List<(float Ax, float Az, float Bx, float Bz, float Half, int X0, int X1, int Z0, int Z1)>(polylines.Count * 8);
            foreach (var r in polylines)
            {
                var pts = r?.pointsXZ; if (pts == null || pts.Count < 2) continue;
                var half = MathF.Max(1f, r.widthMeters * 0.5f); var pad = half + RoadFarM;
                for (var k = 1; k < pts.Count; k++)
                {
                    float ax = pts[k - 1].x, az = pts[k - 1].y, bx = pts[k].x, bz = pts[k].y;
                    int x0 = Math.Max(0, (int)((MathF.Min(ax, bx) - pad) / RoadCellM)), x1 = Math.Min(rw - 1, (int)((MathF.Max(ax, bx) + pad) / RoadCellM) + 1);
                    int z0 = Math.Max(0, (int)((MathF.Min(az, bz) - pad) / RoadCellM)), z1 = Math.Min(rh - 1, (int)((MathF.Max(az, bz) + pad) / RoadCellM) + 1);
                    if (x0 <= x1 && z0 <= z1) segs.Add((ax, az, bx, bz, half, x0, x1, z0, z1));
                }
            }
            int bands = Math.Max(1, Math.Min(System.Environment.ProcessorCount * 2, rh / 64)), bandH = (rh + bands - 1) / bands;
            var buckets = new List<int>[bands]; for (var b = 0; b < bands; b++) buckets[b] = new List<int>(2048);
            for (var s = 0; s < segs.Count; s++) { int b0 = segs[s].Z0 / bandH, b1 = Math.Min(bands - 1, segs[s].Z1 / bandH); for (var b = b0; b <= b1; b++) buckets[b].Add(s); }
            Parallel.For(0, bands, b => {
                int zLo = b * bandH, zHi = Math.Min(rh - 1, zLo + bandH - 1); var list = buckets[b];
                for (var si = 0; si < list.Count; si++)
                {
                    var sg = segs[list[si]]; float ex = sg.Bx - sg.Ax, ez = sg.Bz - sg.Az, len2 = MathF.Max(1e-6f, ex * ex + ez * ez);
                    for (var gz = Math.Max(zLo, sg.Z0); gz <= Math.Min(zHi, sg.Z1); gz++) {
                        float pz = gz * RoadCellM - sg.Az; int row = gz * rw;
                        for (var gx = sg.X0; gx <= sg.X1; gx++) {
                            float px = gx * RoadCellM - sg.Ax, t = Math.Clamp((px * ex + pz * ez) / len2, 0f, 1f);
                            float qx = px - ex * t, qz = pz - ez * t, edge = MathF.Max(0f, MathF.Sqrt(qx * qx + qz * qz) - sg.Half);
                            var v = (byte)Math.Min(255f, edge / RoadUnitM); if (v < road[row + gx]) road[row + gx] = v;
                        }
                    }
                }
            });
            return road;
        }
        private static object TryHydrateFields(Type t, byte[] road, int rw, int rh, Array buildings)
        {
            if (t == null || buildings == null) return null; const BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo fR = t.GetField("_road", bf), fW = t.GetField("_rw", bf), fH = t.GetField("_rh", bf), fB = t.GetField("_b", bf), fG = t.GetField("_grid", bf);
            var mAdd = t.GetMethod("AddBuilding", bf); if (fR == null || fW == null || fH == null || fB == null || fG == null || mAdd == null) return null;
            var obj = RuntimeHelpers.GetUninitializedObject(t);
            fR.SetValue(obj, road); fW.SetValue(obj, rw); fH.SetValue(obj, rh); fB.SetValue(obj, buildings);
            fG.SetValue(obj, new Dictionary<long, List<int>>(Math.Max(64, buildings.Length / 2)));
            var addFn = (Action<int>)Delegate.CreateDelegate(typeof(Action<int>), obj, mAdd);
            for (var i = 0; i < buildings.Length; i++) addFn(i);
            return obj;
        }
        public static Dictionary<string, CachedPlacementGroup> LoadAllPlacementGroups(string dir, string[] patterns, out long ms, out bool hit) =>
            LoadAllPlacementGroupsInDir(dir, patterns, GodotStreetscapeDiskCache.ResolveCacheDirectory(), out ms, out hit);
        public static Dictionary<string, CachedPlacementGroup> LoadAllPlacementGroupsInDir(string dir, string[] patterns, string cacheDir, out long ms, out bool hit)
        {
            var sw = Stopwatch.StartNew(); hit = false;
            var byPat = new Dictionary<string, string[]>(patterns.Length); var allPaths = new List<string>(512); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes($"ZPL1-v{FormatVersion}|{Path.GetFullPath(dir ?? "").ToLowerInvariant()}\n"));
            var dirInfo = !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? new DirectoryInfo(dir) : null;
            foreach (var pat in patterns) {
                var fis = dirInfo != null ? dirInfo.GetFiles(pat) : Array.Empty<FileInfo>(); Array.Sort(fis, (a, b) => StringComparer.Ordinal.Compare(a.FullName, b.FullName));
                var files = new string[fis.Length];
                sha.AppendData(Encoding.UTF8.GetBytes($"pat:{pat}:{fis.Length}\n"));
                for (var i = 0; i < fis.Length; i++) { var fi = fis[i]; files[i] = fi.FullName; sha.AppendData(Encoding.UTF8.GetBytes($"{fi.Name}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}\n")); if (seen.Add(fi.FullName)) allPaths.Add(fi.FullName); }
                byPat[pat] = files;
            }
            var fp = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (!IsDisabled() && TryLoadPlacements(cacheDir, fp, patterns, byPat, out var cached, out var bytes))
            { hit = true; ms = sw.ElapsedMilliseconds; GD.Print($"[StreetPlaceCache] HIT places-{fp.Substring(0, 16)}.zpl1 ({bytes / 1048576.0:F2} MB, files={allPaths.Count}) in {ms} ms"); return cached; }
            var rawParsed = new (List<(string, float, float, float, float, float, float, float)> I, List<(string, float, Vector3[])> L)[allPaths.Count];
            Parallel.For(0, allPaths.Count, i => rawParsed[i] = ParsePlacementJson(allPaths[i]));
            var idxByPath = new Dictionary<string, int>(allPaths.Count, StringComparer.OrdinalIgnoreCase); for (var i = 0; i < allPaths.Count; i++) idxByPath[allPaths[i]] = i;
            var pool = new List<string>(64); var idByStr = new Dictionary<string, int>(64, StringComparer.Ordinal);
            int Intern(string s) { s ??= ""; if (!idByStr.TryGetValue(s, out var id)) { id = pool.Count; pool.Add(s); idByStr[s] = id; } return id; }
            var res = new Dictionary<string, CachedPlacementGroup>(patterns.Length);
            foreach (var pat in patterns) {
                var fs = byPat[pat]; var fiArr = new CachedItemRec[fs.Length][]; var flArr = new CachedLineRec[fs.Length][];
                for (var fi = 0; fi < fs.Length; fi++) {
                    var rp = rawParsed[idxByPath[fs[fi]]]; fiArr[fi] = new CachedItemRec[rp.I.Count];
                    for (var k = 0; k < rp.I.Count; k++) { var it = rp.I[k]; fiArr[fi][k] = new CachedItemRec { PrefabId = Intern(it.Item1), X = it.Item2, Y = it.Item3, Z = it.Item4, Yaw = it.Item5, Sx = it.Item6, Sy = it.Item7, Sz = it.Item8 }; }
                    flArr[fi] = new CachedLineRec[rp.L.Count];
                    for (var k = 0; k < rp.L.Count; k++) { var ln = rp.L[k]; flArr[fi][k] = new CachedLineRec { PrefabId = Intern(ln.Item1), Piece = ln.Item2, Points = ln.Item3 }; }
                }
                res[pat] = new CachedPlacementGroup { FileItems = fiArr, FileLines = flArr };
            }
            var poolArr = pool.ToArray(); foreach (var g in res.Values) g.Pool = poolArr;
            if (!IsDisabled() && SavePlacements(cacheDir, fp, patterns, poolArr, res, out var wBytes))
                GD.Print($"[StreetPlaceCache] MISS SAVED places-{fp.Substring(0, 16)}.zpl1 ({wBytes / 1048576.0:F2} MB, files={allPaths.Count}) in {sw.ElapsedMilliseconds} ms");
            ms = sw.ElapsedMilliseconds; return res;
        }
        private static (List<(string, float, float, float, float, float, float, float)>, List<(string, float, Vector3[])>) ParsePlacementJson(string path)
        {
            var items = new List<(string, float, float, float, float, float, float, float)>(); var lines = new List<(string, float, Vector3[])>();
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path)); var root = doc.RootElement;
            if (root.TryGetProperty("items", out var ia)) foreach (var e in ia.EnumerateArray()) items.Add((Str(e, "prefab") ?? Str(e, "kind") ?? "", F(e, "x", 0), F(e, "y", 0), F(e, "z", 0), F(e, "yaw", 0), F(e, "sx", 1), F(e, "sy", 1), F(e, "sz", 1)));
            if (root.TryGetProperty("polylines", out var la)) foreach (var e in la.EnumerateArray()) { var pts = new List<Vector3>(); if (e.TryGetProperty("points", out var arr)) foreach (var p in arr.EnumerateArray()) if (p.GetArrayLength() >= 3) pts.Add(new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle())); lines.Add((Str(e, "prefab") ?? Str(e, "kind") ?? "", F(e, "piece", 3f), pts.ToArray())); }
            return (items, lines);
        }
        private static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        private static float F(JsonElement e, string k, float d) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : d;
        private static bool TryLoadRaw(string dir, string fp, int rw, int rh, out byte[] road, out long fBytes)
        {
            road = null; fBytes = 0; var p = string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(dir, $"fields-{fp.Substring(0, 16)}.zsf1"); if (string.IsNullOrEmpty(p) || !File.Exists(p)) return false;
            if (FastFieldsCache.TryGet(p, fp, out var mem, out var memBytes) && mem.Rw == rw && mem.Rh == rh) { road = mem.Road; fBytes = memBytes; return true; }
            try { using var fs = new FileStream(p, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 20); using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false); if (br.ReadUInt32() != FieldsMagic || br.ReadInt32() != FormatVersion || !string.Equals(br.ReadString(), fp, StringComparison.Ordinal) || br.ReadInt32() != rw || br.ReadInt32() != rh) return false; var dst = new byte[rw * rh]; fs.ReadExactly(dst); if (br.ReadUInt32() != EndMagic) return false; road = dst; fBytes = fs.Length; FastFieldsCache.Put(p, fp, fBytes, new RawFieldEntry { Rw = rw, Rh = rh, Road = dst }); return true; } catch { return false; }
        }
        private static void SaveRaw(string dir, string fp, int rw, int rh, byte[] road, out long fBytes)
        {
            fBytes = 0; if (string.IsNullOrWhiteSpace(dir)) return; Directory.CreateDirectory(dir);
            var finalP = Path.Combine(dir, $"fields-{fp.Substring(0, 16)}.zsf1"); var tmpP = $"{finalP}.{System.Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try { using (var fs = new FileStream(tmpP, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 20)) using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: false)) { bw.Write(FieldsMagic); bw.Write(FormatVersion); bw.Write(fp); bw.Write(rw); bw.Write(rh); bw.Flush(); fs.Write(road); bw.Write(EndMagic); bw.Flush(); fBytes = fs.Length; } File.Move(tmpP, finalP, overwrite: true); FastFieldsCache.Put(finalP, fp, fBytes, new RawFieldEntry { Rw = rw, Rh = rh, Road = road }); Prune(dir, "fields-*.zsf1"); } catch { try { if (File.Exists(tmpP)) File.Delete(tmpP); } catch { } }
        }
        private static bool TryLoadPlacements(string dir, string fp, string[] pats, Dictionary<string, string[]> byPat, out Dictionary<string, CachedPlacementGroup> res, out long bytes)
        {
            res = null; bytes = 0; var p = string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(dir, $"places-{fp.Substring(0, 16)}.zpl1"); if (string.IsNullOrEmpty(p) || !File.Exists(p)) return false;
            if (FastPlacesCache.TryGet(p, fp, out var mem, out var memBytes)) { res = mem; bytes = memBytes; return true; }
            try {
                using var fs = new FileStream(p, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 20); using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false);
                if (br.ReadUInt32() != PlacesMagic || br.ReadInt32() != FormatVersion || !string.Equals(br.ReadString(), fp, StringComparison.Ordinal)) return false;
                var pool = new string[br.ReadInt32()]; for (var i = 0; i < pool.Length; i++) pool[i] = br.ReadString();
                var dict = new Dictionary<string, CachedPlacementGroup>(pats.Length);
                foreach (var pat in pats) {
                    var fc = br.ReadInt32(); if (fc != byPat[pat].Length) return false;
                    var fiArr = new CachedItemRec[fc][]; var flArr = new CachedLineRec[fc][];
                    for (var fi = 0; fi < fc; fi++) {
                        var ic = br.ReadInt32(); fiArr[fi] = ic > 0 ? ReadStructs<CachedItemRec>(fs, ic) : Array.Empty<CachedItemRec>();
                        var lc = br.ReadInt32(); flArr[fi] = new CachedLineRec[lc];
                        for (var k = 0; k < lc; k++) { int pr = br.ReadInt32(); float pc = br.ReadSingle(); int npt = br.ReadInt32(); flArr[fi][k] = new CachedLineRec { PrefabId = pr, Piece = pc, Points = npt > 0 ? ReadStructs<Vector3>(fs, npt) : Array.Empty<Vector3>() }; }
                    }
                    dict[pat] = new CachedPlacementGroup { Pool = pool, FileItems = fiArr, FileLines = flArr };
                }
                if (br.ReadUInt32() != EndMagic) return false; res = dict; bytes = fs.Length; FastPlacesCache.Put(p, fp, bytes, dict); return true;
            } catch { return false; }
        }
        private static bool SavePlacements(string dir, string fp, string[] pats, string[] pool, Dictionary<string, CachedPlacementGroup> data, out long bytes)
        {
            bytes = 0; if (string.IsNullOrWhiteSpace(dir)) return false; Directory.CreateDirectory(dir);
            var finalP = Path.Combine(dir, $"places-{fp.Substring(0, 16)}.zpl1"); var tmpP = $"{finalP}.{System.Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try {
                using (var fs = new FileStream(tmpP, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 20)) using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: false)) {
                    bw.Write(PlacesMagic); bw.Write(FormatVersion); bw.Write(fp); bw.Write(pool.Length); foreach (var s in pool) bw.Write(s);
                    foreach (var pat in pats) { var g = data[pat]; bw.Write(g.FileItems.Length); for (var fi = 0; fi < g.FileItems.Length; fi++) { var its = g.FileItems[fi]; bw.Write(its.Length); if (its.Length > 0) bw.Write(MemoryMarshal.AsBytes(its.AsSpan())); var lns = g.FileLines[fi]; bw.Write(lns.Length); for (var k = 0; k < lns.Length; k++) { bw.Write(lns[k].PrefabId); bw.Write(lns[k].Piece); bw.Write(lns[k].Points.Length); if (lns[k].Points.Length > 0) bw.Write(MemoryMarshal.AsBytes(lns[k].Points.AsSpan())); } } }
                    bw.Write(EndMagic); bw.Flush(); bytes = fs.Length;
                }
                File.Move(tmpP, finalP, overwrite: true); FastPlacesCache.Put(finalP, fp, bytes, data); Prune(dir, "places-*.zpl1"); return true;
            } catch { try { if (File.Exists(tmpP)) File.Delete(tmpP); } catch { } return false; }
        }
        private static T[] ReadStructs<T>(Stream s, int count) where T : unmanaged { var a = new T[count]; s.ReadExactly(MemoryMarshal.AsBytes(a.AsSpan())); return a; }
        private static string ComputeFieldsFp(LoadedWorldSimScene scene, int rw, int rh, string worldDir)
        {
            ulong h = 14695981039346656037UL; var roads = scene?.Polylines;
            if (roads != null) for (var i = 0; i < roads.Count; i++) { var p = roads[i]?.pointsXZ; if (p == null) continue; h = (h ^ (uint)p.Count ^ (uint)BitConverter.SingleToInt32Bits(roads[i].widthMeters)) * 1099511628211UL; if (p.Count > 0) h = (h ^ (uint)BitConverter.SingleToInt32Bits(p[0].x) ^ (uint)BitConverter.SingleToInt32Bits(p[^1].y)) * 1099511628211UL; }
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes($"ZSF1-v{FormatVersion}|seed={scene?.Seed ?? 0}|r={roads?.Count ?? 0}|rw={rw}|rh={rh}|dig={h:x16}\n"));
            var fPath = string.IsNullOrEmpty(worldDir) ? null : Path.Combine(worldDir, "GodotStreetscapeFields.cs");
            var fText = WorldCacheFastMemo.GetNormalizedText(fPath);
            if (fText != null) { sha.AppendData(Encoding.UTF8.GetBytes($"fsrc:{fText.Length}\n")); WorldCacheFastMemo.AppendNormalizedFile(sha, null, fPath); sha.AppendData(Encoding.UTF8.GetBytes("\n")); }
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }
        private static void Prune(string dir, string pat) { var f = new DirectoryInfo(dir).GetFiles(pat); if (f.Length <= MaxCacheFiles) return; Array.Sort(f, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc)); for (var i = MaxCacheFiles; i < f.Length; i++) { try { f[i].Delete(); } catch { } } }
    }
}
