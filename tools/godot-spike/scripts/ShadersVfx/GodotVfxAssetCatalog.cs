// GodotVfxAssetCatalog.cs — Licensed texture discovery & TGA/PNG ImageTexture cache for G48 (Dev & Standalone safe).
// Discovers real textures from Vefects, KriptoFX, WarFX (Bullet Holes, MuzzleFlashes, Flames, Smoke, Debris), and MicroSplat terrain.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike.ShadersVfx
{
    public readonly record struct FlipbookPreset(
        int Cols, int Rows, float Fps, Color Tint, float EmissionBoost, float SoftFade, string Category);

    public sealed class GodotVfxAssetCatalog : IDisposable
    {
        internal const string FireTextureName = "WFX_T_FlamesSmall 4frm.tga";
        internal const string SmokeTextureName = "T_VFX_Smoke_01.tga";
        internal const string MuzzleTextureName = "WFX_T_MF FrontRear RIFLE1 A8.png";

        public static FlipbookPreset ResolveFlipbookPreset(string effectKind) =>
            (effectKind ?? "fire").Trim().ToLowerInvariant() switch
            {
                "explosion" or "blast" => new(4, 4, 28f, new Color(1.0f, 0.58f, 0.22f, 1.0f), 3.6f, 0.85f, "explosion"),
                "smoke" or "dust" => new(1, 1, 16f, new Color(0.55f, 0.54f, 0.52f, 0.88f), 0.15f, 1.15f, "smoke"),
                "zap" or "lightning" => new(4, 4, 34f, new Color(0.52f, 0.86f, 1.0f, 1.0f), 4.8f, 0.45f, "zap"),
                "water" or "splash" => new(4, 4, 24f, new Color(0.84f, 0.94f, 0.98f, 0.85f), 0.35f, 0.60f, "water"),
                "blood" or "gore" => new(2, 2, 18f, new Color(0.58f, 0.05f, 0.05f, 0.95f), 0.10f, 0.35f, "blood"),
                "muzzleflash" or "muzzle" => new(1, 1, 42f, new Color(1.0f, 0.82f, 0.42f, 1.0f), 5.2f, 0.25f, "muzzleflash"),
                "debris" => new(2, 2, 14f, new Color(0.52f, 0.48f, 0.44f, 0.92f), 0.10f, 0.40f, "debris"),
                "sparks" => new(2, 2, 36f, new Color(1.0f, 0.78f, 0.32f, 1.0f), 4.5f, 0.30f, "sparks"),
                _ => new(2, 2, 24f, new Color(1.0f, 0.46f, 0.14f, 1.0f), 3.1f, 0.65f, "fire"),
            };
        public static readonly string[] RequiredBulletHoleSurfaces = { "concrete", "metal", "wood", "generic" };
        public static readonly string[] CoreFlipbookCategories = { "fire", "explosion", "smoke", "muzzleflash", "blood", "water" };
        private static readonly string[] TextureExtensions = { ".tga", ".png", ".jpg", ".jpeg" };

        private readonly Dictionary<string, List<string>> _effectBuckets = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _preferredFlipbookByCategory = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _bulletHoleBySurface = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ImageTexture> _textureCache = new(StringComparer.OrdinalIgnoreCase);

        private readonly List<string> _vefectsTextures = new();
        private readonly List<string> _kriptoFxTextures = new();
        private readonly List<string> _warFxTextures = new();
        private readonly List<string> _terrainTextures = new();

        private bool _isHeadless;

        public IReadOnlyList<string> VefectsTextures => _vefectsTextures;
        public IReadOnlyList<string> KriptoFxTextures => _kriptoFxTextures;
        public IReadOnlyList<string> WarFxTextures => _warFxTextures;
        public IReadOnlyList<string> TerrainTextures => _terrainTextures;
        public int VerifiedBulletHoleSurfaceCount { get; private set; }
        public int VerifiedFlipbookCategoryCount { get; private set; }

        public void Discover(ZomberaAssetPaths assetPaths, bool isHeadless)
        {
            _isHeadless = isHeadless;
            _vefectsTextures.Clear();
            _kriptoFxTextures.Clear();
            _warFxTextures.Clear();
            _terrainTextures.Clear();
            _effectBuckets.Clear();
            _preferredFlipbookByCategory.Clear();
            _bulletHoleBySurface.Clear();

            var roots = ResolveSearchRoots(assetPaths);
            ScanFirstExisting(roots, new[] { @"Assets\Vefects", @"vfx\vefects" }, _vefectsTextures);
            ScanFirstExisting(roots, new[] { @"Assets\03_ThirdParty\KriptoFX", @"vfx\kriptofx" }, _kriptoFxTextures);
            ScanFirstExisting(roots, new[] { @"Assets\JMO Assets\WarFX\Desktop\Textures", @"vfx\warfx" }, _warFxTextures);
            ScanFirstExisting(roots, new[] { @"Assets\01_Game\02_World\Terrain\Textures", @"terrain\textures" }, _terrainTextures);

            IndexTextures(_vefectsTextures);
            IndexTextures(_kriptoFxTextures);
            IndexTextures(_warFxTextures);
            IndexBulletHoles(_warFxTextures);
            CachePreferredFlipbooks();
            VerifyDiscoveredAssets();
        }

        public bool HasVerifiedBulletHoleSurface(string surfaceKind)
        {
            var key = NormalizeSurfaceKind(surfaceKind);
            return _bulletHoleBySurface.TryGetValue(key, out var path) &&
                   !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        public bool HasVerifiedFlipbookCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return false;
            return _preferredFlipbookByCategory.TryGetValue(category, out var picked) &&
                   !string.IsNullOrEmpty(picked) && File.Exists(picked);
        }

        private void CachePreferredFlipbooks()
        {
            // Each fire/smoke shader expects its author's specific channel packing and frame layout.
            _preferredFlipbookByCategory["fire"] = FindNamedTexture(_warFxTextures, FireTextureName);
            _preferredFlipbookByCategory["smoke"] = FindNamedTexture(_vefectsTextures, SmokeTextureName);
            // The front-facing rifle flash is a single grayscale coverage sprite.
            _preferredFlipbookByCategory["muzzleflash"] = FindNamedTexture(_warFxTextures, MuzzleTextureName);
            foreach (var kv in _effectBuckets)
            {
                if (kv.Value.Count == 0 || _preferredFlipbookByCategory.ContainsKey(kv.Key)) continue;
                var best = PickPreferredFlipbook(kv.Value);
                _preferredFlipbookByCategory[kv.Key] = !string.IsNullOrEmpty(best) ? best : kv.Value[0];
            }
        }

        private static string FindNamedTexture(List<string> textures, string name) =>
            textures.Find(path => name.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) ?? "";

        internal static bool RejectsUnrelatedFireAndSmokeSources()
        {
            using var partialCatalog = new GodotVfxAssetCatalog();
            partialCatalog._vefectsTextures.Add("Free Fire VFX URP/_ Extra/Vefects_Flipbook_VFX_Extra_01.tga");
            partialCatalog._warFxTextures.Add("Smoke/WFX_T_SmokeLoopAlpha.tga");
            partialCatalog.IndexTextures(partialCatalog._vefectsTextures);
            partialCatalog.IndexTextures(partialCatalog._warFxTextures);
            partialCatalog.CachePreferredFlipbooks();
            return partialCatalog.PickEffectTexture("fire") == "" && partialCatalog.PickEffectTexture("smoke") == "";
        }

        private void VerifyDiscoveredAssets()
        {
            var holes = 0;
            foreach (var surface in RequiredBulletHoleSurfaces)
                if (HasVerifiedBulletHoleSurface(surface)) holes++;
            VerifiedBulletHoleSurfaceCount = holes;

            var flips = 0;
            foreach (var category in CoreFlipbookCategories)
                if (HasVerifiedFlipbookCategory(category)) flips++;
            VerifiedFlipbookCategoryCount = flips;
        }

        public string PickEffectTexture(string category)
        {
            if (!string.IsNullOrEmpty(category) && _preferredFlipbookByCategory.TryGetValue(category, out var cached))
                return cached;
            if (_vefectsTextures.Count > 0) return _vefectsTextures[0];
            if (_warFxTextures.Count > 0) return _warFxTextures[0];
            return _kriptoFxTextures.Count > 0 ? _kriptoFxTextures[0] : "";
        }

        private static string PickPreferredFlipbook(List<string> candidates)
        {
            var bestPath = "";
            var bestScore = int.MinValue;
            for (var i = 0; i < candidates.Count; i++)
            {
                var p = candidates[i];
                var l = p.ToLowerInvariant();
                var score = 0;
                if (l.Contains("flipbook") || l.Contains(@"\flips\") || l.Contains("/flips/")) score += 40;
                if (l.Contains("loop") || l.Contains("4frm")) score += 25;
                if (l.Contains("noise") || l.Contains("lut") || l.Contains("normal") || l.Contains("metrics")) score -= 35;
                if (score > bestScore) { bestScore = score; bestPath = p; }
            }
            return bestPath;
        }

        public string PickBulletHoleTexture(string surfaceKind)
        {
            var key = NormalizeSurfaceKind(surfaceKind);
            if (_bulletHoleBySurface.TryGetValue(key, out var exact)) return exact;
            if (_bulletHoleBySurface.TryGetValue("generic", out var generic)) return generic;
            return _warFxTextures.Count > 0 ? _warFxTextures[0] : "";
        }

        public static string NormalizeSurfaceKind(string surfaceKind) =>
            (surfaceKind ?? "generic").Trim().ToLowerInvariant() switch
            {
                "concrete" or "stone" or "asphalt" or "brick" => "concrete",
                "metal" or "steel" or "iron" or "vehicle" => "metal",
                "wood" or "timber" or "plank" => "wood",
                _ => "generic",
            };

        public ImageTexture TryLoadTexture(string path)
        {
            if (_isHeadless || string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            if (_textureCache.TryGetValue(path, out var cached)) return cached;

            var img = new Image();
            var err = img.Load(path);
            if (err != Error.Ok && path.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
                err = img.LoadTgaFromBuffer(File.ReadAllBytes(path));
            if (err != Error.Ok) return null;

            var tex = ImageTexture.CreateFromImage(img);
            _textureCache[path] = tex;
            return tex;
        }

        public void Dispose()
        {
            _textureCache.Clear();
            _effectBuckets.Clear();
            _preferredFlipbookByCategory.Clear();
            _bulletHoleBySurface.Clear();
        }

        private static List<string> ResolveSearchRoots(ZomberaAssetPaths assetPaths)
        {
            var roots = new List<string>(6);
            void AddRoot(string dir)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
                var full = Path.GetFullPath(dir);
                if (!roots.Exists(r => r.Equals(full, StringComparison.OrdinalIgnoreCase))) roots.Add(full);
            }

            AddRoot(assetPaths?.DataDir);
            AddRoot(assetPaths?.RepoRoot);
            AddRoot(System.Environment.GetEnvironmentVariable("ZOMBERA_REPO_ROOT"));
            AddRoot(@"A:\Zombera");
            AddRoot(AppContext.BaseDirectory);
            return roots;
        }

        private static void ScanFirstExisting(List<string> roots, string[] relDirs, List<string> target)
        {
            foreach (var root in roots)
            {
                foreach (var rel in relDirs)
                {
                    var dir = Path.Combine(root, rel);
                    if (!Directory.Exists(dir)) continue;
                    CollectTextures(dir, target);
                    if (target.Count > 0) return;
                }
            }
        }

        private static void CollectTextures(string dir, List<string> target)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file);
                if (!Array.Exists(TextureExtensions, e => e.Equals(ext, StringComparison.OrdinalIgnoreCase)))
                    continue;
                target.Add(file);
            }
            target.Sort(StringComparer.OrdinalIgnoreCase);
        }

        private void IndexTextures(List<string> files)
        {
            foreach (var path in files)
            {
                var lower = path.ToLowerInvariant();
                if (lower.Contains("explos") || lower.Contains("shockwave") || lower.Contains("nuke")) AddBucket("explosion", path);
                if (lower.Contains("zap") || lower.Contains("lightning")) AddBucket("zap", path);
                if (lower.Contains("water") || lower.Contains("splash") || lower.Contains("ring")) AddBucket("water", path);
                if (lower.Contains("blood") || lower.Contains("decal")) AddBucket("blood", path);
                if (lower.Contains("muzzleflash") || lower.Contains("_mf ")) AddBucket("muzzleflash", path);
                if (lower.Contains("debris")) AddBucket("debris", path);
                if (lower.Contains("spark")) AddBucket("sparks", path);
            }
        }

        private void IndexBulletHoles(List<string> warFxFiles)
        {
            foreach (var path in warFxFiles)
            {
                var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                if (!name.Contains("bullethole")) continue;
                if (name.Contains("concrete")) _bulletHoleBySurface["concrete"] = path;
                else if (name.Contains("metal")) _bulletHoleBySurface["metal"] = path;
                else if (name.Contains("wood")) _bulletHoleBySurface["wood"] = path;
                else if (name.Contains("generic")) _bulletHoleBySurface["generic"] = path;
            }
        }

        private void AddBucket(string category, string path)
        {
            if (!_effectBuckets.TryGetValue(category, out var list))
            {
                list = new List<string>();
                _effectBuckets[category] = list;
            }
            list.Add(path);
        }
    }
}
