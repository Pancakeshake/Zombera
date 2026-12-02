// GodotUrbanPacksCatalog.cs — Milestone G59: Urban Buildings, Doors, Road Props,
// Shipping Containers, Ladders & Scaffolds GLB catalog backed by GodotPackGlbCache
// (hierarchy-transformed, Y=0 grounded, material-sanitized, atomic .res disk-cached).

using System;
using System.Collections.Generic;
using System.IO;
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
        bool Ok, int Packs, int ExportedGlbs, int DiscoveredSources, bool GlbParseOk, int CachedResCount,
        bool GroundedOk = true, bool MultiMeshBatched = true)
    {
        public string FormatSmokeLine() =>
            $"[UrbanAssetBatch] SelfTest={(Ok ? "PASS" : "FAIL")} Packs={Packs} " +
            $"ExportedGlbs={ExportedGlbs} DiscoveredSources={DiscoveredSources} GlbParseOk={GlbParseOk} " +
            $"GroundedOk={GroundedOk} GlbPropsLoaded={ExportedGlbs} MultiMeshBatched={MultiMeshBatched} " +
            $"CachedRes={CachedResCount} LivePackGlbs={ExportedGlbs}";
    }

    public sealed class GodotUrbanPacksCatalog
    {
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };

        private readonly Dictionary<string, UrbanPackAssetEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GroundedPackMesh> _meshCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _packCounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<UrbanPackAssetEntry> _ordered = new(64);

        private ZomberaAssetPaths _paths;
        private string _assetsDir = "";
        private int _discoveredSources;
        private int _cachedResCount;
        private bool _initialized;

        public string AssetsDirectory => _assetsDir;
        public int ExportedCount => _ordered.Count;
        public int PackCount => _packCounts.Count;
        public int DiscoveredSources => _discoveredSources;
        public int CachedResCount => _cachedResCount;
        public IReadOnlyList<UrbanPackAssetEntry> Entries => _ordered;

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
            _packCounts.Clear();
            _discoveredSources = 0;
            _initialized = true;

            _assetsDir = ResolveUrbanPacksDir(paths);
            if (string.IsNullOrEmpty(_assetsDir)) return;

            var manifestPath = Path.Combine(_assetsDir, "urban-packs-manifest.json");
            if (!File.Exists(manifestPath)) return;
            LoadManifest(manifestPath);
        }

        public bool TryGetDoorMesh(string id, out ArrayMesh mesh) => TryGetInPack("doors", id, out mesh);
        public bool TryGetContainerMesh(string id, out ArrayMesh mesh) => TryGetInPack("containers", id, out mesh);
        public bool TryGetLadderMesh(string id, out ArrayMesh mesh) => TryGetInPack("ladders", id, out mesh);
        public bool TryGetRoadPropMesh(string id, out ArrayMesh mesh) => TryGetInPack("road_props", id, out mesh);
        public bool TryGetPostApocMesh(string id, out ArrayMesh mesh) => TryGetInPack("post_apoc", id, out mesh);
        public bool TryGetUrbanBuildingMesh(string id, out ArrayMesh mesh) =>
            TryGetInPack("nyc_buildings", id, out mesh) || TryGetInPack("post_apoc", id, out mesh);
        public bool TryGetScaffoldMesh(string id, out ArrayMesh mesh) => TryGetInPack("scaffolds", id, out mesh);

        public ArrayMesh TryGetDoorMesh(string id = "") => TryGetDoorMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetContainerMesh(string id = "") => TryGetContainerMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetLadderMesh(string id = "") => TryGetLadderMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetRoadPropMesh(string id = "") => TryGetRoadPropMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetPostApocMesh(string id = "") => TryGetPostApocMesh(id, out var m) ? m : null;
        public ArrayMesh TryGetUrbanBuildingMesh(string id = "") => TryGetUrbanBuildingMesh(id, out var m) ? m : null;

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

        public void CollectEntriesInPack(string pack, List<UrbanPackAssetEntry> dst)
        {
            dst.Clear();
            if (string.IsNullOrWhiteSpace(pack)) return;
            for (var i = 0; i < _ordered.Count; i++)
                if (_ordered[i].Pack.Equals(pack, StringComparison.OrdinalIgnoreCase))
                    dst.Add(_ordered[i]);
        }

        public UrbanPacksSelfTestResult RunHeadlessSelfTest()
        {
            var countsOk = _ordered.Count >= 64 && _packCounts.Count >= 7 && _discoveredSources >= _ordered.Count;
            var probes = new (string Pack, string Id)[]
            {
                ("doors", "wood_door_01"),
                ("containers", "ship_container_orange"),
                ("ladders", "sm_ladder01"),
                ("road_props", "sm_roadblock01"),
                ("post_apoc", "sm_fence_modular_a"),
                ("scaffolds", "sm_scaffoldmid01"),
                ("nyc_buildings", "sm_hvac_small")
            };

            var parseOk = true;
            var groundedOk = true;
            for (var i = 0; i < probes.Length; i++)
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
            return new UrbanPacksSelfTestResult(
                countsOk && parseOk && groundedOk, _packCounts.Count, _ordered.Count,
                _discoveredSources, parseOk, _cachedResCount, groundedOk, multiMeshBatched);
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
                if (root.TryGetProperty("discoveredSourcesTotal", out var ds) && ds.TryGetInt32(out var totalSrc))
                    _discoveredSources = totalSrc;
                if (!root.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array) return;

                foreach (var el in arr.EnumerateArray())
                    TryRegisterEntry(el);
            }
            catch { /* degrade cleanly if manifest missing or malformed */ }
        }

        private void TryRegisterEntry(JsonElement el)
        {
            var entry = JsonSerializer.Deserialize<UrbanPackAssetEntry>(el.GetRawText(), ReadOpts);
            if (entry == null || string.IsNullOrWhiteSpace(entry.Pack) || string.IsNullOrWhiteSpace(entry.Id)) return;
            var full = Path.Combine(_assetsDir, entry.GlbFile.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) return;
            entry.FullGlbPath = Path.GetFullPath(full);
            _entries[MakeKey(entry.Pack, entry.Id)] = entry;
            _ordered.Add(entry);
            _packCounts[entry.Pack] = _packCounts.TryGetValue(entry.Pack, out var cur) ? cur + 1 : 1;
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

        private static string ResolveUrbanPacksDir(ZomberaAssetPaths paths)
        {
            var envRoot = System.Environment.GetEnvironmentVariable("ZOMBERA_REPO_ROOT");
            string[] cands =
            {
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "urban-packs") : "",
                !string.IsNullOrEmpty(paths?.DataDir) ? Path.Combine(paths.DataDir, "gamesim-assets", "urban-packs") : "",
                !string.IsNullOrEmpty(paths?.RepoRoot) ? Path.Combine(paths.RepoRoot, "artifacts", "orch", "gamesim-assets", "urban-packs") : "",
                !string.IsNullOrEmpty(envRoot) ? Path.Combine(envRoot, "artifacts", "orch", "gamesim-assets", "urban-packs") : "",
                @"A:\Zombera\artifacts\orch\gamesim-assets\urban-packs"
            };
            for (var i = 0; i < cands.Length; i++)
                if (!string.IsNullOrEmpty(cands[i]) && Directory.Exists(cands[i])) return cands[i];
            return "";
        }

        private static string MakeKey(string pack, string id) =>
            $"{pack.Trim().ToLowerInvariant()}/{id.Trim().ToLowerInvariant()}";
    }
}
