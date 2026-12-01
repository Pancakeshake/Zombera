// GodotTopographicMapCache.cs — Milestone G28 pad-free topographic relief loader &
// dynamic terrain.bin (801x801 float32) hill-shader with disk caching.
// Priority: (1) pad-free wb-par/viewer-current/<seed>/terrain.png or standalone data/seeds/<seed>/terrain.png,
// (2) dynamic 512x512 hill-shaded relief generated from terrain.bin & cached to disk,
// (3) legacy Art/SeedMaps/<seed>-relief.png fallback ONLY when neither exists.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct ReliefResolutionResult(
        Texture2D Texture, string SourceKind, string SourcePath, string CanonicalSeedId);

    public static class GodotTopographicMapCache
    {
        private const int HillshadeSize = 512;
        private static readonly Dictionary<string, ReliefResolutionResult> Cache = new(StringComparer.OrdinalIgnoreCase);

        public static string NormalizeSeedId(string rawSeedId)
        {
            if (string.IsNullOrWhiteSpace(rawSeedId)) return "seed-1";
            var s = rawSeedId.Trim();
            if (s.StartsWith("wb-par-", StringComparison.OrdinalIgnoreCase))
                s = s.Substring("wb-par-".Length);
            if (s.StartsWith("wb_", StringComparison.OrdinalIgnoreCase))
                s = s.Substring("wb_".Length);
            return string.IsNullOrWhiteSpace(s) ? "seed-1" : s.ToLowerInvariant();
        }

        public static string ResolveSeedJsonPath(string repoRoot, string rawSeedId)
        {
            var canonical = NormalizeSeedId(rawSeedId);
            var tk = GodotCrimsonTheme.ResolveToolkitRoot(repoRoot);
            string[] candidates =
            {
                PathCombineSafe(tk, "Art", "SeedMaps", $"{canonical}.json"),
                PathCombineSafe(tk, "Art", "SeedMaps", $"{rawSeedId?.Trim()}.json"),
                PathCombineSafe(repoRoot, "Assets", "01_Game", "08_UI", "Toolkit", "Art", "SeedMaps", $"{canonical}.json"),
                Path.Combine(@"A:\Zombera\Assets\01_Game\08_UI\Toolkit\Art\SeedMaps", $"{canonical}.json")
            };
            for (var i = 0; i < candidates.Length; i++)
                if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i])) return candidates[i];
            return "";
        }

        public static ReliefResolutionResult LoadPadFreeRelief(
            string repoRoot, string rawSeedId, string explicitTerrainBinPath = null)
        {
            var canonical = NormalizeSeedId(rawSeedId);
            var cacheKey = $"{repoRoot ?? ""}|{canonical}|{explicitTerrainBinPath ?? ""}";
            if (Cache.TryGetValue(cacheKey, out var hit) && hit.Texture != null) return hit;

            // Priority 1: Pad-free terrain.png from standalone data dir or wb-par/viewer-current/<canonical>/terrain.png
            var terrainPng = FindPadFreeTerrainPng(repoRoot, rawSeedId, canonical);
            if (!string.IsNullOrEmpty(terrainPng))
            {
                var tex = LoadTextureFromFile(terrainPng);
                if (tex != null)
                {
                    var res = new ReliefResolutionResult(tex, "terrain-png-padfree", terrainPng, canonical);
                    Cache[cacheKey] = res;
                    return res;
                }
            }

            // Priority 2: Dynamic hill-shaded topographic relief directly from terrain.bin (zero pads!)
            var terrainBin = FindTerrainBin(repoRoot, rawSeedId, canonical, explicitTerrainBinPath);
            if (!string.IsNullOrEmpty(terrainBin))
            {
                var tex = LoadOrGenerateHillshadeFromBin(terrainBin, canonical);
                if (tex != null)
                {
                    var res = new ReliefResolutionResult(tex, "terrain-bin-hillshade", terrainBin, canonical);
                    Cache[cacheKey] = res;
                    return res;
                }
            }

            // Priority 3: Legacy Art/SeedMaps/<canonical>-relief.png fallback (only if neither terrain.png nor terrain.bin exists)
            var fallbackTex = GodotCrimsonTheme.LoadArt(repoRoot, $"SeedMaps/{canonical}-relief.png");
            var fallbackPath = PathCombineSafe(GodotCrimsonTheme.ResolveToolkitRoot(repoRoot), "Art", "SeedMaps", $"{canonical}-relief.png");
            var fb = new ReliefResolutionResult(fallbackTex, fallbackTex != null ? "art-fallback" : "none", fallbackPath, canonical);
            if (fallbackTex != null) Cache[cacheKey] = fb;
            return fb;
        }

        public static string FindPadFreeTerrainPng(string repoRoot, string rawSeedId, string canonical)
        {
            var envData = System.Environment.GetEnvironmentVariable("ZOMBERA_DATA_DIR");
            var wbPar = ResolveWbParViewerDir(repoRoot);
            string[] candidates =
            {
                PathCombineSafe(envData, "seeds", rawSeedId?.Trim(), "terrain.png"),
                PathCombineSafe(envData, "seeds", canonical, "terrain.png"),
                PathCombineSafe(wbPar, canonical, "terrain.png"),
                PathCombineSafe(wbPar, rawSeedId?.Trim(), "terrain.png"),
                Path.Combine(@"A:\ZomberaTemp\wb-par\viewer-current", canonical, "terrain.png")
            };
            for (var i = 0; i < candidates.Length; i++)
                if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i])) return candidates[i];
            return "";
        }

        private static string FindTerrainBin(string repoRoot, string rawSeedId, string canonical, string explicitPath)
        {
            if (!string.IsNullOrEmpty(explicitPath) && File.Exists(explicitPath)) return explicitPath;
            var envData = System.Environment.GetEnvironmentVariable("ZOMBERA_DATA_DIR");
            var wbPar = ResolveWbParViewerDir(repoRoot);
            string[] candidates =
            {
                PathCombineSafe(envData, "seeds", rawSeedId?.Trim(), "terrain.bin"),
                PathCombineSafe(envData, "seeds", canonical, "terrain.bin"),
                PathCombineSafe(wbPar, canonical, "scene", "terrain.bin"),
                Path.Combine(@"A:\ZomberaTemp\wb-par\viewer-current", canonical, "scene", "terrain.bin")
            };
            for (var i = 0; i < candidates.Length; i++)
                if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i])) return candidates[i];
            return "";
        }

        public static Texture2D LoadOrGenerateHillshadeFromBin(string terrainBinPath, string canonicalSeed)
        {
            try
            {
                var fi = new FileInfo(terrainBinPath);
                if (!fi.Exists || fi.Length < 16) return null;
                var cacheDir = ResolveReliefCacheDir();
                var cacheFile = Path.Combine(cacheDir, $"topo-relief-{canonicalSeed}-{fi.Length}-{fi.LastWriteTimeUtc.Ticks}.png");
                if (File.Exists(cacheFile))
                {
                    var cachedTex = LoadTextureFromFile(cacheFile);
                    if (cachedTex != null) return cachedTex;
                }

                var bytes = File.ReadAllBytes(terrainBinPath);
                var count = bytes.Length / 4;
                var gridN = (int)MathF.Round(MathF.Sqrt(count));
                if (gridN < 4 || gridN * gridN != count) return null;

                var heights = new float[count];
                Buffer.BlockCopy(bytes, 0, heights, 0, count * 4);
                var img = RenderHillshadeImage(heights, gridN);
                try { Directory.CreateDirectory(cacheDir); img.SavePng(cacheFile); } catch { /* ignore cache write err */ }
                return ImageTexture.CreateFromImage(img);
            }
            catch { return null; }
        }

        private static Image RenderHillshadeImage(float[] heights, int gridN)
        {
            var rgb = new byte[HillshadeSize * HillshadeSize * 3];
            var cellM = 12000f / MathF.Max(1f, gridN - 1);
            const float lx = -0.60f, ly = 0.56f, lz = 0.57f; // Crisp NW alpine illumination

            for (var py = 0; py < HillshadeSize; py++)
            {
                // py=0 is North (iz = gridN - 1), matching terrain.png & NormToScreen(nx, nz)
                var fz = (1f - py / (float)(HillshadeSize - 1)) * (gridN - 1);
                var iz = Math.Clamp((int)fz, 1, gridN - 2);
                for (var px = 0; px < HillshadeSize; px++)
                {
                    var fx = (px / (float)(HillshadeSize - 1)) * (gridN - 1);
                    var ix = Math.Clamp((int)fx, 1, gridN - 2);
                    var row = iz * gridN;
                    var h = heights[row + ix];
                    var dhdx = (heights[row + ix + 1] - heights[row + ix - 1]) / (2f * cellM);
                    var dhdz = (heights[(iz + 1) * gridN + ix] - heights[(iz - 1) * gridN + ix]) / (2f * cellM);

                    var nx = -dhdx * 2.4f; var ny = 1f; var nz = -dhdz * 2.4f;
                    var invLen = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                    var shade = h <= 0f ? 1f : Math.Clamp(0.60f + 0.52f * (nx * lx + ny * ly + nz * lz) * invLen, 0.42f, 1.18f);
                    var (r, g, b) = HypsometricTint(h);
                    if (h > 4f && MathF.Abs((h % 60f) - 30f) > 28.6f) shade *= 0.93f;

                    var idx = (py * HillshadeSize + px) * 3;
                    rgb[idx] = (byte)Math.Clamp((int)(r * shade), 0, 255);
                    rgb[idx + 1] = (byte)Math.Clamp((int)(g * shade), 0, 255);
                    rgb[idx + 2] = (byte)Math.Clamp((int)(b * shade), 0, 255);
                }
            }
            return Image.CreateFromData(HillshadeSize, HillshadeSize, false, Image.Format.Rgb8, rgb);
        }

        private static (float R, float G, float B) HypsometricTint(float h)
        {
            if (h < -18f) return (36f, 76f, 106f);
            if (h < 0f) return LerpRgb((46f, 98f, 124f), (86f, 152f, 166f), (h + 18f) / 18f);
            if (h < 4.5f) return LerpRgb((198f, 186f, 142f), (124f, 152f, 92f), h / 4.5f);
            if (h < 85f) return LerpRgb((118f, 148f, 88f), (144f, 152f, 94f), (h - 4.5f) / 80.5f);
            if (h < 220f) return LerpRgb((144f, 152f, 94f), (154f, 138f, 102f), (h - 85f) / 135f);
            if (h < 520f) return LerpRgb((132f, 126f, 118f), (112f, 110f, 112f), (h - 220f) / 300f);
            return LerpRgb((152f, 154f, 160f), (222f, 228f, 235f), Math.Clamp((h - 520f) / 320f, 0f, 1f));
        }

        private static (float R, float G, float B) LerpRgb((float R, float G, float B) a, (float R, float G, float B) b, float t)
        {
            var u = Math.Clamp(t, 0f, 1f);
            return (a.R + (b.R - a.R) * u, a.G + (b.G - a.G) * u, a.B + (b.B - a.B) * u);
        }

        private static Texture2D LoadTextureFromFile(string fullPath)
        {
            var img = new Image();
            return img.Load(fullPath) == Error.Ok ? ImageTexture.CreateFromImage(img) : null;
        }

        private static string ResolveWbParViewerDir(string repoRoot)
        {
            var env = System.Environment.GetEnvironmentVariable("ORCH_WB_PAR_ROOT");
            var fromEnv = PathCombineSafe(env, "viewer-current");
            if (!string.IsNullOrEmpty(fromEnv) && Directory.Exists(fromEnv)) return fromEnv;
            var parent = !string.IsNullOrEmpty(repoRoot) ? Directory.GetParent(repoRoot)?.FullName : null;
            var sibling = PathCombineSafe(parent, "ZomberaTemp", "wb-par", "viewer-current");
            if (!string.IsNullOrEmpty(sibling) && Directory.Exists(sibling)) return sibling;
            return Directory.Exists(@"A:\ZomberaTemp\wb-par\viewer-current") ? @"A:\ZomberaTemp\wb-par\viewer-current" : "";
        }

        private static string ResolveReliefCacheDir()
        {
            var envCache = System.Environment.GetEnvironmentVariable("ZOMBERA_WORLDSIM_CACHE_DIR");
            if (!string.IsNullOrWhiteSpace(envCache)) return envCache.Trim();
            if (Directory.Exists(@"A:\ZomberaTemp")) return @"A:\ZomberaTemp\worldsim-cache";
            var local = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(string.IsNullOrEmpty(local) ? Path.GetTempPath() : local, "Zombera", "worldsim-cache");
        }

        private static string PathCombineSafe(params string[] parts)
        {
            for (var i = 0; i < parts.Length; i++)
                if (string.IsNullOrWhiteSpace(parts[i])) return "";
            return Path.Combine(parts);
        }
    }
}
