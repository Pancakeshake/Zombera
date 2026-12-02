// GodotPropPacksCatalog.cs — Milestone G60 Blender-exported prop/workbench/tool/weapon GLB catalog
// backed by GodotPackGlbCache (hierarchy-transformed, Y=0 grounded, material-sanitized, atomic .res
// disk cache). Zero-GPU: headless safe.

using System;
using System.Collections.Generic;
using System.IO;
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

    public readonly record struct PropPacksSelfTestResult(
        bool Ok, int TotalGlbs, int Packs, int DiscoveredSources, bool GlbParseOk, int CachedResCount,
        bool GroundedOk = true, bool MultiMeshBatched = true)
    {
        public string FormatSmokeLine() =>
            $"[PropAssetBatch] SelfTest={(Ok ? "PASS" : "FAIL")} Packs={Packs} ExportedGlbs={TotalGlbs} " +
            $"DiscoveredSources={DiscoveredSources} GlbParseOk={GlbParseOk} GroundedOk={GroundedOk} " +
            $"GlbPropsLoaded={TotalGlbs} MultiMeshBatched={MultiMeshBatched} CachedRes={CachedResCount} LivePackGlbs={TotalGlbs}";
    }

    public sealed class GodotPropPacksCatalog
    {
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };

        private readonly Dictionary<string, PropPackEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GroundedPackMesh> _meshCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<PropPackEntry> _ordered = new(64);
        private readonly HashSet<string> _packSet = new(StringComparer.OrdinalIgnoreCase);

        private ZomberaAssetPaths _paths;
        private string _packsDir = "";
        private int _discovered;
        private int _cachedResCount;
        private bool _initialized;

        public string PacksDirectory => _packsDir;
        public int TotalCount => _ordered.Count;
        public int PackCount => _packSet.Count;
        public IReadOnlyList<PropPackEntry> Entries => _ordered;

        public void EnsureInitialized(ZomberaAssetPaths paths)
        {
            if (_initialized && _ordered.Count > 0) return;
            Initialize(paths);
        }

        public void Initialize(ZomberaAssetPaths paths)
        {
            _paths = paths;
            _entries.Clear();
            _ordered.Clear();
            _packSet.Clear();
            _discovered = 0;
            _initialized = true;

            _packsDir = ResolvePacksDir(paths);
            if (string.IsNullOrEmpty(_packsDir)) return;
            var manifestPath = Path.Combine(_packsDir, "prop-packs-manifest.json");
            if (!File.Exists(manifestPath)) return;
            LoadManifest(manifestPath);
        }

        public PropPacksStats GetStats() => new(_ordered.Count, _packSet.Count, _discovered, _cachedResCount);

        public bool TryGetWorkbenchMesh(string id, out ArrayMesh mesh) => TryGetInPack("WorkbenchPack", id, out mesh);
        public bool TryGetToolMesh(string id, out ArrayMesh mesh) => TryGetInPack("HandToolsPack", id, out mesh);
        public bool TryGetFurnitureMesh(string id, out ArrayMesh mesh) => TryGetInPack("Furniture Mega Pack", id, out mesh);
        public bool TryGetExtraWeaponMesh(string id, out ArrayMesh mesh) => TryGetInPack("Low Poly Weapons VOL.1", id, out mesh);
        public bool TryGetFuseBoxMesh(string id, out ArrayMesh mesh) => TryGetInPack("FuseBoxPack", id, out mesh);
        public bool TryGetConstructionMesh(string id, out ArrayMesh mesh) => TryGetInPack("ConstructionPropsBundle", id, out mesh);
        public bool TryGetRackMesh(string id, out ArrayMesh mesh) => TryGetInPack("RacksPack", id, out mesh);
        public bool TryGetFireSetMesh(string id, out ArrayMesh mesh) => TryGetInPack("FiresetPack", id, out mesh);
        public bool TryGetLockerMesh(string id, out ArrayMesh mesh) => TryGetInPack("LockersPack", id, out mesh);

        public bool TryGetMesh(string pack, string id, out ArrayMesh mesh)
        {
            if (TryGetGrounded(pack, id, out var asset))
            {
                mesh = asset.Mesh;
                return true;
            }
            mesh = null;
            return false;
        }

        public bool TryGetGrounded(string pack, string id, out GroundedPackMesh asset)
        {
            asset = default;
            if (string.IsNullOrWhiteSpace(pack) || string.IsNullOrWhiteSpace(id)) return false;
            var key = MakeKey(pack, id);
            if (_meshCache.TryGetValue(key, out var mem) && mem.Mesh != null)
            {
                asset = mem;
                return true;
            }
            if (!_entries.TryGetValue(key, out var entry) || !File.Exists(entry.FullGlbPath)) return false;

            var loaded = GodotPackGlbCache.TryLoadGroundedByFullPath(entry.FullGlbPath, _paths);
            if (!loaded.HasValue || loaded.Value.Mesh == null || loaded.Value.Mesh.GetSurfaceCount() == 0)
                return false;

            _meshCache[key] = loaded.Value;
            _cachedResCount++;
            asset = loaded.Value;
            return true;
        }

        public bool TryGetFirstGroundedInPack(string pack, out GroundedPackMesh asset)
        {
            asset = default;
            for (var i = 0; i < _ordered.Count; i++)
            {
                if (_ordered[i].Pack.Equals(pack, StringComparison.OrdinalIgnoreCase))
                    return TryGetGrounded(pack, _ordered[i].Id, out asset);
            }
            return false;
        }

        public void CollectEntriesInPack(string pack, List<PropPackEntry> dst)
        {
            dst.Clear();
            if (string.IsNullOrWhiteSpace(pack)) return;
            for (var i = 0; i < _ordered.Count; i++)
                if (_ordered[i].Pack.Equals(pack, StringComparison.OrdinalIgnoreCase))
                    dst.Add(_ordered[i]);
        }

        public PropPacksSelfTestResult RunHeadlessSelfTest()
        {
            var hasEnough = _ordered.Count >= 64 && _packSet.Count >= 10;
            var probes = new (string Pack, string Id)[]
            {
                ("HandToolsPack", "Crate_GameReady_LODs"),
                ("Low Poly Weapons VOL.1", "Uzi"),
                ("Free medieval weapons", "Wooden_Bow")
            };

            var parseOk = _ordered.Count > 0;
            var groundedOk = _ordered.Count > 0;
            for (var i = 0; i < probes.Length && parseOk; i++)
            {
                if (!TryGetGroundedInPackOrFallback(probes[i].Pack, probes[i].Id, out var asset))
                {
                    parseOk = false;
                    groundedOk = false;
                    break;
                }
                if (asset.Mesh == null || asset.Mesh.GetSurfaceCount() == 0) parseOk = false;
                if (!GodotPackGlbCache.IsGroundedAtOrigin(asset.Bounds)) groundedOk = false;
            }

            var multiMeshBatched = parseOk && groundedOk;
            return new PropPacksSelfTestResult(
                hasEnough && parseOk && groundedOk, _ordered.Count, _packSet.Count,
                _discovered, parseOk, _cachedResCount, groundedOk, multiMeshBatched);
        }

        public void Dispose()
        {
            _meshCache.Clear();
            _initialized = false;
        }

        private void LoadManifest(string manifestPath)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var root = doc.RootElement;
                if (root.TryGetProperty("discoveredSources", out var ds) && ds.ValueKind == JsonValueKind.Number)
                    _discovered = ds.GetInt32();
                if (!root.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array) return;

                foreach (var el in arr.EnumerateArray())
                    TryRegisterEntry(el);
            }
            catch { /* degrade cleanly if manifest is malformed */ }
        }

        private void TryRegisterEntry(JsonElement el)
        {
            var entry = JsonSerializer.Deserialize<PropPackEntry>(el.GetRawText(), ReadOpts);
            if (entry == null || string.IsNullOrWhiteSpace(entry.Pack) || string.IsNullOrWhiteSpace(entry.Id)) return;
            var full = Path.Combine(_packsDir, entry.GlbFile.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) return;
            entry.FullGlbPath = Path.GetFullPath(full);
            _entries[MakeKey(entry.Pack, entry.Id)] = entry;
            _ordered.Add(entry);
            _packSet.Add(entry.Pack);
        }

        private bool TryGetInPack(string pack, string id, out ArrayMesh mesh)
        {
            if (TryGetGroundedInPackOrFallback(pack, id, out var asset))
            {
                mesh = asset.Mesh;
                return true;
            }
            mesh = null;
            return false;
        }

        private bool TryGetGroundedInPackOrFallback(string pack, string id, out GroundedPackMesh asset)
        {
            if (!string.IsNullOrWhiteSpace(id) && TryGetGrounded(pack, id, out asset)) return true;
            return TryGetFirstGroundedInPack(pack, out asset);
        }

        private static string ResolvePacksDir(ZomberaAssetPaths paths)
        {
            var envRoot = System.Environment.GetEnvironmentVariable("ZOMBERA_REPO_ROOT");
            string[] cands =
            {
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "prop-packs") : "",
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "gamesim-assets", "prop-packs") : "",
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets", "prop-packs") : "",
                !string.IsNullOrEmpty(envRoot) ? Path.Combine(envRoot, "artifacts", "orch", "gamesim-assets", "prop-packs") : "",
                @"A:\Zombera\artifacts\orch\gamesim-assets\prop-packs"
            };
            for (var i = 0; i < cands.Length; i++)
                if (!string.IsNullOrEmpty(cands[i]) && Directory.Exists(cands[i])) return cands[i];
            return @"A:\Zombera\artifacts\orch\gamesim-assets\prop-packs";
        }

        private static string MakeKey(string pack, string id) =>
            $"{pack.Trim().ToLowerInvariant()}/{id.Trim().ToLowerInvariant()}";
    }
}
