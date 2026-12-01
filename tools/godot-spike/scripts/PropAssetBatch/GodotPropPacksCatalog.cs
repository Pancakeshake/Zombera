// GodotPropPacksCatalog.cs — Milestone G60 Blender-exported prop/workbench/tool/weapon GLB catalog
// (disk-cached .res ArrayMesh loader under worldsim-cache/prop-packs-res/). Zero-GPU: headless safe.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class PropPackEntry
    {
        public string Pack { get; set; } = "";
        public string Id { get; set; } = "";
        public string GlbFile { get; set; } = "";
        public int Verts { get; set; }
        public int Tris { get; set; }
        public float[] BoundsM { get; set; } = Array.Empty<float>();
        public bool HasTextures { get; set; }
        public string FullGlbPath { get; set; } = "";
    }

    public readonly record struct PropPacksStats(int TotalGlbs, int Packs, int DiscoveredSources, int CachedResCount);

    public readonly record struct PropPacksSelfTestResult(bool Ok, int TotalGlbs, int Packs, int DiscoveredSources, bool GlbParseOk, int CachedResCount)
    {
        public string FormatSmokeLine() =>
            $"[PropAssetBatch] SelfTest={(Ok ? "PASS" : "FAIL")} Packs={Packs} ExportedGlbs={TotalGlbs} " +
            $"DiscoveredSources={DiscoveredSources} GlbParseOk={GlbParseOk} CachedRes={CachedResCount} LivePackGlbs={TotalGlbs}";
    }

    public sealed class GodotPropPacksCatalog
    {
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };
        private readonly Dictionary<string, PropPackEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ArrayMesh> _meshCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<PropPackEntry> _ordered = new(48);
        private readonly HashSet<string> _packSet = new(StringComparer.OrdinalIgnoreCase);
        private string _packsDir = "";
        private string _resCacheDir = "";
        private int _discovered, _cachedResCount;

        public string PacksDirectory => _packsDir;
        public int TotalCount => _ordered.Count;
        public int PackCount => _packSet.Count;
        public IReadOnlyList<PropPackEntry> Entries => _ordered;

        public void Initialize(ZomberaAssetPaths paths)
        {
            _entries.Clear(); _ordered.Clear(); _packSet.Clear();
            _discovered = 0;
            _packsDir = ResolvePacksDir(paths);
            _resCacheDir = ResolveResCacheDir(paths);
            if (string.IsNullOrEmpty(_packsDir)) return;
            var manifestPath = Path.Combine(_packsDir, "prop-packs-manifest.json");
            if (!File.Exists(manifestPath)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var root = doc.RootElement;
                if (root.TryGetProperty("discoveredSources", out var ds) && ds.ValueKind == JsonValueKind.Number)
                    _discovered = ds.GetInt32();
                if (!root.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
                foreach (var el in arr.EnumerateArray())
                {
                    var entry = JsonSerializer.Deserialize<PropPackEntry>(el.GetRawText(), ReadOpts);
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Pack) || string.IsNullOrWhiteSpace(entry.Id))
                        continue;
                    var full = Path.Combine(_packsDir, entry.GlbFile.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(full)) continue;
                    entry.FullGlbPath = full;
                    _entries[MakeKey(entry.Pack, entry.Id)] = entry;
                    _ordered.Add(entry);
                    _packSet.Add(entry.Pack);
                }
            }
            catch { /* degrade cleanly if manifest is malformed */ }
        }

        public PropPacksStats GetStats() => new(_ordered.Count, _packSet.Count, _discovered, _cachedResCount);

        public bool TryGetWorkbenchMesh(string id, out ArrayMesh mesh) => TryGetMesh("WorkbenchPack", id, out mesh);
        public bool TryGetToolMesh(string id, out ArrayMesh mesh) => TryGetMesh("HandToolsPack", id, out mesh);
        public bool TryGetFurnitureMesh(string id, out ArrayMesh mesh) => TryGetMesh("Furniture Mega Pack", id, out mesh);
        public bool TryGetExtraWeaponMesh(string id, out ArrayMesh mesh) => TryGetMesh("Low Poly Weapons VOL.1", id, out mesh);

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
                    { _meshCache[key] = cached; _cachedResCount++; mesh = cached; return true; }
                }
                catch { /* fall through to GLB parse */ }
            }
            var parsed = ParseGlbToArrayMesh(entry.FullGlbPath);
            if (parsed == null || parsed.GetSurfaceCount() == 0) return false;
            SaveCachedRes(parsed, resPath);
            _meshCache[key] = parsed; _cachedResCount++; mesh = parsed; return true;
        }

        public PropPacksSelfTestResult RunHeadlessSelfTest()
        {
            var hasEnough = _ordered.Count >= 40 && _packSet.Count >= 6;
            var parseOk = true;
            int sampled = 0;
            foreach (var e in _ordered)
            {
                if (sampled >= 3) break;
                var m = ParseGlbToArrayMesh(e.FullGlbPath);
                if (m == null || m.GetSurfaceCount() == 0) { parseOk = false; break; }
                sampled++;
            }
            if (_ordered.Count == 0) parseOk = false;
            return new PropPacksSelfTestResult(hasEnough && parseOk, _ordered.Count, _packSet.Count, _discovered, parseOk, _cachedResCount);
        }

        public void Dispose() => _meshCache.Clear();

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
                CollectMeshesRecursive(scene, Transform3D.Identity, merged);
                return merged.GetSurfaceCount() > 0 ? merged : null;
            }
            finally { scene.Free(); }
        }

        private static void CollectMeshesRecursive(Node node, Transform3D parentXform, ArrayMesh dst)
        {
            var cur = node is Node3D n3 ? parentXform * n3.Transform : parentXform;
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var src = mi.Mesh;
                for (var s = 0; s < src.GetSurfaceCount(); s++)
                {
                    var srcArr = src.SurfaceGetArrays(s);
                    if (srcArr == null || srcArr.Count < (int)Mesh.ArrayType.Max) continue;
                    var verts = srcArr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                    if (verts == null || verts.Length == 0) continue;
                    var clean = new Godot.Collections.Array();
                    clean.Resize((int)Mesh.ArrayType.Max);
                    clean[(int)Mesh.ArrayType.Vertex] = verts;
                    CopyChannel(srcArr, clean, Mesh.ArrayType.Normal);
                    CopyChannel(srcArr, clean, Mesh.ArrayType.TexUV);
                    CopyChannel(srcArr, clean, Mesh.ArrayType.Color);
                    CopyChannel(srcArr, clean, Mesh.ArrayType.Index);
                    var idx = dst.GetSurfaceCount();
                    dst.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, clean);
                    var mat = mi.GetActiveMaterial(s) ?? src.SurfaceGetMaterial(s);
                    if (mat != null && dst.GetSurfaceCount() > idx) dst.SurfaceSetMaterial(idx, mat);
                }
            }
            for (var i = 0; i < node.GetChildCount(); i++)
                CollectMeshesRecursive(node.GetChild(i), cur, dst);
        }

        private static void CopyChannel(Godot.Collections.Array src, Godot.Collections.Array dst, Mesh.ArrayType slot)
        {
            var v = src[(int)slot];
            if (v.VariantType != Variant.Type.Nil) dst[(int)slot] = v;
        }

        private string ComputeResCachePath(PropPackEntry entry)
        {
            if (string.IsNullOrEmpty(_resCacheDir) || !File.Exists(entry.FullGlbPath)) return "";
            var fi = new FileInfo(entry.FullGlbPath);
            var sig = $"{entry.Pack}|{entry.Id}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig))).ToLowerInvariant().Substring(0, 12);
            return Path.Combine(_resCacheDir, $"{MakeKey(entry.Pack, entry.Id).Replace('/', '_')}_{hash}.res");
        }

        private static void SaveCachedRes(ArrayMesh mesh, string cachePath)
        {
            if (mesh == null || string.IsNullOrEmpty(cachePath)) return;
            try
            {
                var dir = Path.GetDirectoryName(cachePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = $"{cachePath}.{System.Environment.ProcessId}.tmp.res";
                if (ResourceSaver.Save(mesh, tmp) == Error.Ok && File.Exists(tmp))
                    File.Move(tmp, cachePath, overwrite: true);
                else if (File.Exists(tmp)) File.Delete(tmp);
            }
            catch { /* non-fatal cache save */ }
        }

        private static string ResolvePacksDir(ZomberaAssetPaths paths)
        {
            string[] cands =
            {
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "gamesim-assets", "prop-packs") : "",
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets", "prop-packs") : "",
                @"A:\Zombera\artifacts\orch\gamesim-assets\prop-packs",
            };
            for (var i = 0; i < cands.Length; i++)
                if (!string.IsNullOrEmpty(cands[i]) && Directory.Exists(cands[i])) return cands[i];
            return @"A:\Zombera\artifacts\orch\gamesim-assets\prop-packs";
        }

        private static string ResolveResCacheDir(ZomberaAssetPaths paths) => Path.Combine(
            !string.IsNullOrEmpty(paths?.WorldSimCacheDir) ? paths.WorldSimCacheDir :
            (Directory.Exists(@"A:\ZomberaTemp") ? @"A:\ZomberaTemp\worldsim-cache" : Path.GetTempPath()),
            "prop-packs-res");

        private static string MakeKey(string pack, string id) =>
            $"{pack.Trim().ToLowerInvariant()}/{id.Trim().ToLowerInvariant()}";
    }
}
