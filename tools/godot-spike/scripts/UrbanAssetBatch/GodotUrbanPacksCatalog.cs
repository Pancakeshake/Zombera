// GodotUrbanPacksCatalog.cs — Milestone G59: Urban Buildings, Doors, Road Props,
// Shipping Containers, Ladders & Scaffolds GLB catalog & disk-cached (.res under
// worldsim-cache/urban-packs-res/) ArrayMesh loader (Dev & Standalone safe).

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike.UrbanAssetBatch
{
    public sealed class UrbanPackAssetEntry
    {
        public string Pack { get; set; } = "";
        public string Id { get; set; } = "";
        public string GlbFile { get; set; } = "";
        public string SourceModel { get; set; } = "";
        public int Verts { get; set; }
        public int Tris { get; set; }
        public float[] BoundsM { get; set; } = Array.Empty<float>();
        public bool HasTextures { get; set; }
        public long Bytes { get; set; }
        public string FullGlbPath { get; set; } = "";
    }

    public sealed record UrbanPacksSelfTestResult(
        bool Ok, int Packs, int ExportedGlbs, int DiscoveredSources, bool GlbParseOk, int CachedResCount)
    {
        public string FormatSmokeLine() =>
            $"[UrbanAssetBatch] SelfTest={(Ok ? "PASS" : "FAIL")} Packs={Packs} " +
            $"ExportedGlbs={ExportedGlbs} DiscoveredSources={DiscoveredSources} GlbParseOk={GlbParseOk} CachedRes={CachedResCount} LivePackGlbs={ExportedGlbs}";
    }

    public sealed class GodotUrbanPacksCatalog
    {
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };

        private readonly Dictionary<string, UrbanPackAssetEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ArrayMesh> _meshCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _packCounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<UrbanPackAssetEntry> _ordered = new(64);

        private string _assetsDir = "";
        private string _resCacheDir = "";
        private int _discoveredSources;
        private int _cachedResCount;

        public string AssetsDirectory => _assetsDir;
        public int ExportedCount => _ordered.Count;
        public int PackCount => _packCounts.Count;
        public int DiscoveredSources => _discoveredSources;
        public int CachedResCount => _cachedResCount;
        public IReadOnlyList<UrbanPackAssetEntry> Entries => _ordered;

        public void Initialize(ZomberaAssetPaths paths)
        {
            _entries.Clear();
            _ordered.Clear();
            _packCounts.Clear();
            _discoveredSources = 0;

            _assetsDir = ResolveUrbanPacksDir(paths);
            _resCacheDir = ResolveResCacheDir(paths);
            if (string.IsNullOrEmpty(_assetsDir)) return;

            var manifestPath = Path.Combine(_assetsDir, "urban-packs-manifest.json");
            if (!File.Exists(manifestPath)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var root = doc.RootElement;
                if (root.TryGetProperty("discoveredSourcesTotal", out var ds) && ds.TryGetInt32(out var totalSrc))
                    _discoveredSources = totalSrc;
                if (!root.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array) return;

                foreach (var el in arr.EnumerateArray())
                {
                    var entry = JsonSerializer.Deserialize<UrbanPackAssetEntry>(el.GetRawText(), ReadOpts);
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Pack) || string.IsNullOrWhiteSpace(entry.Id)) continue;
                    var full = Path.Combine(_assetsDir, entry.GlbFile.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(full)) continue;
                    entry.FullGlbPath = full;
                    _entries[MakeKey(entry.Pack, entry.Id)] = entry;
                    _ordered.Add(entry);
                    _packCounts[entry.Pack] = _packCounts.TryGetValue(entry.Pack, out var cur) ? cur + 1 : 1;
                }
            }
            catch { /* degrade cleanly if manifest missing or malformed */ }
        }

        public bool TryGetDoorMesh(string id, out ArrayMesh mesh) => TryGetInPack("doors", id, out mesh);
        public bool TryGetContainerMesh(string id, out ArrayMesh mesh) => TryGetInPack("containers", id, out mesh);
        public bool TryGetLadderMesh(string id, out ArrayMesh mesh) => TryGetInPack("ladders", id, out mesh);
        public bool TryGetRoadPropMesh(string id, out ArrayMesh mesh) => TryGetInPack("road_props", id, out mesh);
        public bool TryGetUrbanBuildingMesh(string id, out ArrayMesh mesh) =>
            TryGetInPack("nyc_buildings", id, out mesh) || TryGetInPack("post_apoc", id, out mesh);
        public bool TryGetScaffoldMesh(string id, out ArrayMesh mesh) => TryGetInPack("scaffolds", id, out mesh);

        public ArrayMesh TryGetDoorMesh(string id = "") => TryGetDoorMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetContainerMesh(string id = "") => TryGetContainerMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetLadderMesh(string id = "") => TryGetLadderMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetRoadPropMesh(string id = "") => TryGetRoadPropMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetUrbanBuildingMesh(string id = "") => TryGetUrbanBuildingMesh(id, out var m) ? m : null;

        public bool TryGetMesh(string pack, string id, out ArrayMesh mesh)
        {
            mesh = null;
            if (string.IsNullOrWhiteSpace(pack) || string.IsNullOrWhiteSpace(id)) return false;
            var key = MakeKey(pack, id);
            if (_meshCache.TryGetValue(key, out var mem) && mem != null) { mesh = mem; return true; }
            if (!_entries.TryGetValue(key, out var entry) || !File.Exists(entry.FullGlbPath)) return false;

            var resPath = ComputeResCachePath(entry);
            if (!string.IsNullOrEmpty(resPath) && File.Exists(resPath))
            {
                try
                {
                    var cached = ResourceLoader.Load<ArrayMesh>(resPath, "", ResourceLoader.CacheMode.Ignore);
                    if (cached != null && cached.GetSurfaceCount() > 0)
                    {
                        _meshCache[key] = cached; _cachedResCount++; mesh = cached; return true;
                    }
                }
                catch { /* fall through to GLB parse */ }
            }

            var parsed = ParseGlbToArrayMesh(entry.FullGlbPath);
            if (parsed == null || parsed.GetSurfaceCount() == 0) return false;
            SaveCachedRes(parsed, resPath);
            _meshCache[key] = parsed; _cachedResCount++; mesh = parsed;
            return true;
        }

        public UrbanPacksSelfTestResult RunHeadlessSelfTest()
        {
            var countsOk = _ordered.Count >= 40 && _packCounts.Count >= 5 && _discoveredSources >= _ordered.Count;
            var doorOk = TryGetDoorMesh("", out var dm) && dm != null && dm.GetSurfaceCount() > 0;
            var contOk = TryGetContainerMesh("", out var cm) && cm != null && cm.GetSurfaceCount() > 0;
            var ladOk = TryGetLadderMesh("", out var lm) && lm != null && lm.GetSurfaceCount() > 0;
            var roadOk = TryGetRoadPropMesh("", out var rm) && rm != null && rm.GetSurfaceCount() > 0;
            var bldgOk = TryGetUrbanBuildingMesh("", out var bm) && bm != null && bm.GetSurfaceCount() > 0;
            var parseOk = doorOk && contOk && ladOk && roadOk && bldgOk;
            return new UrbanPacksSelfTestResult(countsOk && parseOk, _packCounts.Count, _ordered.Count, _discoveredSources, parseOk, _cachedResCount);
        }

        public void Dispose() => _meshCache.Clear();

        private bool TryGetInPack(string pack, string id, out ArrayMesh mesh)
        {
            if (!string.IsNullOrWhiteSpace(id) && TryGetMesh(pack, id, out mesh)) return true;
            for (var i = 0; i < _ordered.Count; i++)
                if (_ordered[i].Pack.Equals(pack, StringComparison.OrdinalIgnoreCase))
                    return TryGetMesh(pack, _ordered[i].Id, out mesh);
            mesh = null;
            return false;
        }

        private static ArrayMesh ParseGlbToArrayMesh(string glbPath)
        {
            var doc = new GltfDocument();
            var state = new GltfState();
            if (doc.AppendFromFile(glbPath, state) != Error.Ok) return null;
            var scene = doc.GenerateScene(state);
            if (scene == null) return null;
            try
            {
                var merged = new ArrayMesh();
                CollectMeshesRecursive(scene, merged);
                return merged.GetSurfaceCount() > 0 ? merged : null;
            }
            finally { scene.Free(); }
        }

        private static void CollectMeshesRecursive(Node node, ArrayMesh dst)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var src = mi.Mesh;
                for (var s = 0; s < src.GetSurfaceCount(); s++)
                {
                    var arr = src.SurfaceGetArrays(s);
                    if (arr == null || arr.Count < (int)Mesh.ArrayType.Max) continue;
                    var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                    if (verts == null || verts.Length == 0) continue;

                    var clean = new Godot.Collections.Array();
                    clean.Resize((int)Mesh.ArrayType.Max);
                    clean[(int)Mesh.ArrayType.Vertex] = verts;
                    CopyChannel(arr, clean, Mesh.ArrayType.Normal);
                    CopyChannel(arr, clean, Mesh.ArrayType.TexUV);
                    CopyChannel(arr, clean, Mesh.ArrayType.Color);
                    CopyChannel(arr, clean, Mesh.ArrayType.Index);

                    var idx = dst.GetSurfaceCount();
                    dst.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, clean);
                    var mat = mi.GetActiveMaterial(s) ?? src.SurfaceGetMaterial(s);
                    if (mat != null && dst.GetSurfaceCount() > idx) dst.SurfaceSetMaterial(idx, mat);
                }
            }
            for (var i = 0; i < node.GetChildCount(); i++) CollectMeshesRecursive(node.GetChild(i), dst);
        }

        private static void CopyChannel(Godot.Collections.Array src, Godot.Collections.Array dst, Mesh.ArrayType slot)
        {
            var v = src[(int)slot];
            if (v.VariantType != Variant.Type.Nil) dst[(int)slot] = v;
        }

        private string ComputeResCachePath(UrbanPackAssetEntry entry)
        {
            if (string.IsNullOrEmpty(_resCacheDir) || !File.Exists(entry.FullGlbPath)) return "";
            var fi = new FileInfo(entry.FullGlbPath);
            var sig = $"{entry.Pack}|{entry.Id}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig))).ToLowerInvariant().Substring(0, 12);
            return Path.Combine(_resCacheDir, $"{entry.Pack}_{entry.Id}_{hash}.res");
        }

        private static void SaveCachedRes(ArrayMesh mesh, string cachePath)
        {
            if (mesh == null || string.IsNullOrEmpty(cachePath)) return;
            try
            {
                var dir = Path.GetDirectoryName(cachePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = $"{cachePath}.{System.Environment.ProcessId}.tmp.res";
                if (ResourceSaver.Save(mesh, tmp) == Error.Ok && File.Exists(tmp)) File.Move(tmp, cachePath, overwrite: true);
                else if (File.Exists(tmp)) File.Delete(tmp);
            }
            catch { /* non-fatal cache save */ }
        }

        private static string ResolveUrbanPacksDir(ZomberaAssetPaths paths)
        {
            string[] cands =
            {
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "gamesim-assets", "urban-packs") : "",
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets", "urban-packs") : "",
                @"A:\Zombera\artifacts\orch\gamesim-assets\urban-packs"
            };
            for (var i = 0; i < cands.Length; i++) if (!string.IsNullOrEmpty(cands[i]) && Directory.Exists(cands[i])) return cands[i];
            return "";
        }

        private static string ResolveResCacheDir(ZomberaAssetPaths paths) =>
            Path.Combine(!string.IsNullOrEmpty(paths?.WorldSimCacheDir) ? paths.WorldSimCacheDir
                : (Directory.Exists(@"A:\ZomberaTemp") ? @"A:\ZomberaTemp\worldsim-cache" : Path.GetTempPath()), "urban-packs-res");

        private static string MakeKey(string pack, string id) => $"{pack.Trim().ToLowerInvariant()}/{id.Trim().ToLowerInvariant()}";
    }
}
