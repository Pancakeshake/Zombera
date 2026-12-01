// GodotBoughtAssetCatalog.cs — Milestone G42 licensed Unity asset GLB catalog &
// disk-cached (.res under worldsim-cache/bought-assets-res/) ArrayMesh loader for
// Horses (LPHorse_Version_2_9), Animals (Animal pack deluxe), Weapons, and Military Outposts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class BoughtAssetEntry
    {
        public string Category { get; set; } = ""; public string Id { get; set; } = "";
        public string GlbFile { get; set; } = ""; public string SourceFbx { get; set; } = "";
        public int Verts { get; set; } public int Tris { get; set; }
        public float[] BoundsM { get; set; } = Array.Empty<float>();
        public bool HasTextures { get; set; } public long Bytes { get; set; }
        public string FullGlbPath { get; set; } = "";
    }

    public readonly record struct BoughtAssetCatalogStats(
        int TotalGlbs, int Horses, int Animals, int Weapons, int Military, int CachedResCount);

    public sealed record BoughtAssetsSelfTestResult(
        bool Ok, int TotalGlbs, int Horses, int Animals, int Weapons, int Military, bool GlbParseOk, int LiveGlbs = 0)
    {
        public string FormatSmokeLine() =>
            $"[BoughtAssets] SelfTest={(Ok ? "PASS" : "FAIL")} TotalGlbs={TotalGlbs} " +
            $"Horses={Horses} Animals={Animals} Weapons={Weapons} Military={Military} GlbParseOk={GlbParseOk} LiveGlbs={LiveGlbs}";
    }

    public sealed class GodotBoughtAssetCatalog
    {
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };

        private readonly Dictionary<string, BoughtAssetEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ArrayMesh> _meshCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<BoughtAssetEntry> _ordered = new(48);

        private string _assetsDir = "";
        private string _resCacheDir = "";
        private int _horses, _animals, _weapons, _military, _cachedResCount;

        public string AssetsDirectory => _assetsDir;
        public int TotalCount => _ordered.Count;
        public IReadOnlyList<BoughtAssetEntry> Entries => _ordered;

        public void Initialize(ZomberaAssetPaths paths)
        {
            _entries.Clear();
            _ordered.Clear();
            _horses = _animals = _weapons = _military = 0;

            _assetsDir = ResolveBoughtAssetsDir(paths);
            _resCacheDir = ResolveResCacheDir(paths);
            if (string.IsNullOrEmpty(_assetsDir)) return;

            var manifestPath = Path.Combine(_assetsDir, "bought-assets-manifest.json");
            if (!File.Exists(manifestPath)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (!doc.RootElement.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
                foreach (var el in arr.EnumerateArray())
                {
                    var entry = JsonSerializer.Deserialize<BoughtAssetEntry>(el.GetRawText(), ReadOpts);
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Category) || string.IsNullOrWhiteSpace(entry.Id)) continue;
                    var full = Path.Combine(_assetsDir, entry.GlbFile.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(full)) continue;
                    entry.FullGlbPath = full;
                    var key = MakeKey(entry.Category, entry.Id);
                    _entries[key] = entry;
                    _ordered.Add(entry);
                    CountCategory(entry.Category);
                }
            }
            catch { /* degrade cleanly if manifest is malformed */ }
        }

        public BoughtAssetCatalogStats GetCatalogStats() =>
            new(_ordered.Count, _horses, _animals, _weapons, _military, _cachedResCount);

        public bool TryGetHorseMesh(out ArrayMesh mesh, string id = "lp_horse") =>
            TryGetMesh("horses", id, out mesh) || TryGetFirstInCategory("horses", out mesh);

        public bool TryGetAnimalMesh(string species, out ArrayMesh mesh) =>
            TryGetMesh("animals", species, out mesh);

        public bool TryGetWeaponMesh(string weaponId, out ArrayMesh mesh) =>
            TryGetMesh("weapons", weaponId, out mesh);

        public bool TryGetMilitaryPropMesh(string propId, out ArrayMesh mesh) =>
            TryGetMesh("military", propId, out mesh);

        public bool TryGetEntry(string category, string id, out BoughtAssetEntry entry) =>
            _entries.TryGetValue(MakeKey(category, id), out entry);

        public bool TryGetMesh(string category, string id, out ArrayMesh mesh)
        {
            mesh = null;
            if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(id)) return false;
            var key = MakeKey(category, id);
            if (_meshCache.TryGetValue(key, out var mem) && mem != null) { mesh = mem; return true; }
            if (!_entries.TryGetValue(key, out var entry) || !File.Exists(entry.FullGlbPath)) return false;

            var resPath = ComputeResCachePath(entry);
            if (!string.IsNullOrEmpty(resPath) && File.Exists(resPath))
            {
                try
                {
                    var cached = ResourceLoader.Load<ArrayMesh>(resPath, "", ResourceLoader.CacheMode.Ignore);
                    if (cached != null && cached.GetSurfaceCount() > 0) { _meshCache[key] = cached; _cachedResCount++; mesh = cached; return true; }
                }
                catch { /* fall through to GLB parse */ }
            }

            var parsed = ParseGlbToArrayMesh(entry.FullGlbPath);
            if (parsed == null || parsed.GetSurfaceCount() == 0) return false;
            SaveCachedRes(parsed, resPath);
            _meshCache[key] = parsed; _cachedResCount++; mesh = parsed;
            return true;
        }

        public BoughtAssetsSelfTestResult RunHeadlessSelfTest()
        {
            var hasAllCats = _ordered.Count >= 30 && _horses >= 2 && _animals >= 10 && _weapons >= 14 && _military >= 7;
            var horseOk = TryGetHorseMesh(out var hm) && hm != null && hm.GetSurfaceCount() > 0;
            var animalOk = TryGetAnimalMesh("wolf", out var am) && am != null && am.GetSurfaceCount() > 0;
            var weaponOk = TryGetWeaponMesh("glock", out var wm) && wm != null && wm.GetSurfaceCount() > 0;
            var milOk = TryGetMilitaryPropMesh("angar", out var mm) && mm != null && mm.GetSurfaceCount() > 0;
            var parseOk = horseOk && animalOk && weaponOk && milOk;
            var liveGlbs = GodotBoughtGlbLoader.LoadedUniqueGlbCount;
            return new BoughtAssetsSelfTestResult(hasAllCats && parseOk, _ordered.Count, _horses, _animals, _weapons, _military, parseOk, liveGlbs);
        }

        public void Dispose()
        {
            _meshCache.Clear();
            GodotBoughtGlbLoader.ClearCache();
        }

        private bool TryGetFirstInCategory(string category, out ArrayMesh mesh)
        {
            mesh = null;
            for (var i = 0; i < _ordered.Count; i++)
                if (_ordered[i].Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                    return TryGetMesh(category, _ordered[i].Id, out mesh);
            return false;
        }

        private void CountCategory(string cat)
        {
            switch (cat.ToLowerInvariant())
            {
                case "horses": _horses++; break;
                case "animals": _animals++; break;
                case "weapons": _weapons++; break;
                case "military": _military++; break;
            }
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
                CollectMeshesRecursive(scene, Transform3D.Identity, merged);
                return merged.GetSurfaceCount() > 0 ? merged : null;
            }
            finally
            {
                scene.Free();
            }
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

        private string ComputeResCachePath(BoughtAssetEntry entry)
        {
            if (string.IsNullOrEmpty(_resCacheDir) || !File.Exists(entry.FullGlbPath)) return "";
            var fi = new FileInfo(entry.FullGlbPath);
            var sig = $"{entry.Category}|{entry.Id}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig))).ToLowerInvariant().Substring(0, 12);
            return Path.Combine(_resCacheDir, $"{entry.Category}_{entry.Id}_{hash}.res");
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

        private static string ResolveBoughtAssetsDir(ZomberaAssetPaths paths)
        {
            string[] cands =
            {
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "gamesim-assets", "bought-assets") : "",
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets", "bought-assets") : "",
                @"A:\Zombera\artifacts\orch\gamesim-assets\bought-assets"
            };
            for (var i = 0; i < cands.Length; i++) if (!string.IsNullOrEmpty(cands[i]) && Directory.Exists(cands[i])) return cands[i];
            return "";
        }

        private static string ResolveResCacheDir(ZomberaAssetPaths paths) =>
            Path.Combine(!string.IsNullOrEmpty(paths?.WorldSimCacheDir) ? paths.WorldSimCacheDir
                : (Directory.Exists(@"A:\ZomberaTemp") ? @"A:\ZomberaTemp\worldsim-cache" : Path.GetTempPath()), "bought-assets-res");

        private static string MakeKey(string cat, string id) => $"{cat.Trim().ToLowerInvariant()}/{id.Trim().ToLowerInvariant()}";
    }
}
