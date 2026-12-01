// ZomberaWorldLocator.cs — Resolves standalone data/ or dev repo root, world seeds
// (scene.json + terrain.bin), exported GLB character/vehicle/interior/UI assets, and ZWS1 cache dir.

using System;
using System.IO;
using System.Linq;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class ZomberaAssetPaths
    {
        public bool IsStandalone { get; init; }
        public string DataDir { get; init; } = "";
        public string RepoRoot { get; init; } = "";
        public string WorldSimCacheDir { get; init; } = "";
        public string UiToolkitDir { get; init; } = "";
        public string SeedLabel { get; init; } = "";
        public string SceneJsonPath { get; init; } = "";
        public string TerrainBinPath { get; init; } = "";
        public string PlayerGlbPath { get; init; } = "";
        public string FemaleGlbPath { get; init; } = "";
        public string MaleGarmentsGlbPath { get; init; } = "";
        public string FemaleGarmentsGlbPath { get; init; } = "";
        public string GarmentsManifestPath { get; init; } = "";
        public string VehicleGlbPath { get; init; } = "";
        public string VehiclesDir { get; init; } = "";
        public string CombatAssetsDir { get; init; } = "";
        public string InteriorBindingsPath { get; init; } = "";
        public string InteriorPropsDir { get; init; } = "";
        public string KitIndexPath { get; init; } = "";
        public string EdgeKitIndexPath { get; init; } = "";
        public bool HasWorldSeed => File.Exists(SceneJsonPath) && File.Exists(TerrainBinPath);
    }

    public sealed record PathResolutionSelfTestResult(
        bool Ok, string Mode, bool StandaloneProbeOk, bool CacheIsolatedOk, bool AssetsOk, string SeedLabel)
    {
        public string FormatSmokeLine() =>
            $"[Paths] SelfTest={(Ok ? "PASS" : "FAIL")} Mode={Mode} StandaloneProbeOk={StandaloneProbeOk} CacheIsolatedOk={CacheIsolatedOk} AssetsOk={AssetsOk} Seed={SeedLabel}";
    }

    public static class ZomberaWorldLocator
    {
        private static readonly string[] PreferredSeedNames = { "wb-par-seed-1", "seed-1", "default" };
        private static readonly string[] PreferredSceneDirs =
        {
            @"artifacts\offline-world\road-kit\city-pad-mix\partial-production-profiles",
            @"artifacts\offline-world\road-kit\20261113-metropolis-unity-baseline\offline\scene",
            @"artifacts\offline-world\road-kit\20261113-first-slice\preview-final\scene",
            @"artifacts\offline-world\road-kit\city-grounding-review\scene"
        };

        private static string _activeUiToolkitDir = "";

        public static ZomberaAssetPaths Resolve(string seedOverride = null)
        {
            var projectDir = ProjectSettings.GlobalizePath("res://");
            var exePath = OS.GetExecutablePath() ?? "";
            var exeDir = !string.IsNullOrWhiteSpace(exePath) ? Path.GetDirectoryName(exePath) ?? "" : "";
            var envData = System.Environment.GetEnvironmentVariable("ZOMBERA_DATA_DIR");
            var envRepo = System.Environment.GetEnvironmentVariable("ZOMBERA_REPO_ROOT");
            var envCache = System.Environment.GetEnvironmentVariable("ZOMBERA_WORLDSIM_CACHE_DIR");
            var isExported = OS.HasFeature("standalone");

            var resolved = ResolveCore(seedOverride, projectDir, exeDir, envData, envRepo, envCache, isExported);
            _activeUiToolkitDir = resolved.UiToolkitDir;

            if (resolved.IsStandalone && string.IsNullOrWhiteSpace(envCache) && !string.IsNullOrEmpty(resolved.WorldSimCacheDir))
                System.Environment.SetEnvironmentVariable("ZOMBERA_WORLDSIM_CACHE_DIR", resolved.WorldSimCacheDir);

            return resolved;
        }

        public static string ResolveUiToolkitDir(string repoRoot = null)
        {
            if (!string.IsNullOrEmpty(_activeUiToolkitDir) && Directory.Exists(_activeUiToolkitDir))
                return _activeUiToolkitDir;
            var envData = System.Environment.GetEnvironmentVariable("ZOMBERA_DATA_DIR");
            var dataTk = ExistingDir(PathCombineSafe(envData, "ui-toolkit"));
            if (!string.IsNullOrEmpty(dataTk)) return dataTk;
            return ExistingDir(PathCombineSafe(repoRoot, "Assets", "01_Game", "08_UI", "Toolkit"));
        }

        public static ZomberaAssetPaths ResolveCore(
            string seedOverride, string projectDir, string exeDir,
            string envDataDir, string envRepoRoot, string envCacheDir, bool isExportedBinary)
        {
            var dataDir = ResolveDataDir(envDataDir, exeDir, projectDir);
            var isStandalone = isExportedBinary || !string.IsNullOrEmpty(dataDir);
            var repoRoot = FindRepoRoot(projectDir, envRepoRoot, isExportedBinary);
            var cacheDir = ResolveCacheDir(isStandalone, repoRoot, envCacheDir);
            var (label, scenePath, terrainPath) = FindBestWorldSeed(dataDir, repoRoot, seedOverride);

            var dataAssets = PathCombineSafe(dataDir, "gamesim-assets");
            var repoAssets = PathCombineSafe(repoRoot, "artifacts", "orch", "gamesim-assets");
            var playerGlb = FirstExisting(
                PathCombineSafe(dataAssets, "uma_male_animated.glb"),
                PathCombineSafe(dataAssets, "humanoid_animated.glb"),
                PathCombineSafe(repoAssets, "uma_male_animated.glb"),
                PathCombineSafe(repoAssets, "humanoid_animated.glb"));
            var femaleGlb = FirstExisting(
                PathCombineSafe(dataAssets, "uma_female_animated.glb"),
                PathCombineSafe(repoAssets, "uma_female_animated.glb"),
                playerGlb);
            var vehiclesDir = FirstExistingDir(PathCombineSafe(dataAssets, "vehicles"), PathCombineSafe(repoAssets, "vehicles"));
            var combatDir = FirstExistingDir(PathCombineSafe(dataAssets, "combat"), PathCombineSafe(repoAssets, "combat"));
            var interiorPropsDir = FirstExistingDir(PathCombineSafe(dataAssets, "interior-props"), PathCombineSafe(repoAssets, "interior-props"));
            var vehicleGlb = FirstExisting(
                PathCombineSafe(vehiclesDir, "svp_sedan1.glb"),
                PathCombineSafe(vehiclesDir, "svp_car1.glb"),
                PathCombineSafe(vehiclesDir, "mil_car1.glb"));

            var wbParViewer = ResolveWbParViewerDir(repoRoot);
            var kitIndex = FirstExisting(PathCombineSafe(dataDir, "kit", "index.json"), PathCombineSafe(wbParViewer, "kit", "index.json"));
            var edgeKitIndex = FirstExisting(PathCombineSafe(dataDir, "edge-kit", "index.json"), PathCombineSafe(wbParViewer, "edge-kit", "index.json"));
            var interiorBindings = FirstExisting(
                PathCombineSafe(dataDir, "interiors", "interior-prop-bindings.json"),
                PathCombineSafe(repoRoot, "scripts", "orch", "world-viewer", "interior-lab", "interior-prop-bindings.json"),
                PathCombineSafe(repoRoot, "Assets", "Resources", "Interiors", "interior-prop-bindings.json"));
            var uiToolkitDir = FirstExistingDir(
                PathCombineSafe(dataDir, "ui-toolkit"),
                PathCombineSafe(repoRoot, "Assets", "01_Game", "08_UI", "Toolkit"));

            return new ZomberaAssetPaths
            {
                IsStandalone = isStandalone,
                DataDir = dataDir,
                RepoRoot = repoRoot,
                WorldSimCacheDir = cacheDir,
                UiToolkitDir = uiToolkitDir,
                SeedLabel = label,
                SceneJsonPath = scenePath,
                TerrainBinPath = terrainPath,
                PlayerGlbPath = playerGlb,
                FemaleGlbPath = femaleGlb,
                MaleGarmentsGlbPath = FirstExisting(PathCombineSafe(dataAssets, "uma_garments_male.glb"), PathCombineSafe(repoAssets, "uma_garments_male.glb")),
                FemaleGarmentsGlbPath = FirstExisting(PathCombineSafe(dataAssets, "uma_garments_female.glb"), PathCombineSafe(repoAssets, "uma_garments_female.glb")),
                GarmentsManifestPath = FirstExisting(PathCombineSafe(dataAssets, "uma_garments_manifest.json"), PathCombineSafe(repoAssets, "uma_garments_manifest.json")),
                VehicleGlbPath = vehicleGlb,
                VehiclesDir = vehiclesDir,
                CombatAssetsDir = combatDir,
                InteriorBindingsPath = interiorBindings,
                InteriorPropsDir = interiorPropsDir,
                KitIndexPath = kitIndex,
                EdgeKitIndexPath = edgeKitIndex
            };
        }

        public static string ResolveCacheDir(bool isStandalone, string repoRoot, string envCacheDir)
        {
            if (!string.IsNullOrWhiteSpace(envCacheDir)) return envCacheDir.Trim();
            if (!isStandalone && !string.IsNullOrEmpty(repoRoot) && Directory.Exists(@"A:\ZomberaTemp"))
                return Path.Combine(@"A:\ZomberaTemp", "worldsim-cache");
            var localApp = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            return !string.IsNullOrWhiteSpace(localApp)
                ? Path.Combine(localApp, "Zombera", "worldsim-cache")
                : Path.Combine(Path.GetTempPath(), "zombera-worldsim-cache");
        }

        public static PathResolutionSelfTestResult RunPathResolutionSelfTest(ZomberaAssetPaths live)
        {
            var assetsOk = live != null && live.HasWorldSeed && File.Exists(live.PlayerGlbPath)
                && Directory.Exists(live.VehiclesDir) && File.Exists(live.InteriorBindingsPath)
                && Directory.Exists(live.UiToolkitDir) && !string.IsNullOrWhiteSpace(live.WorldSimCacheDir);
            var isolatedCache = ResolveCacheDir(isStandalone: true, repoRoot: "", envCacheDir: null);
            var cacheIsolatedOk = !string.IsNullOrWhiteSpace(isolatedCache)
                && !isolatedCache.StartsWith(@"A:\ZomberaTemp", StringComparison.OrdinalIgnoreCase);

            var probeRoot = Path.Combine(Path.GetTempPath(), "zombera_path_probe_" + Guid.NewGuid().ToString("N")[..8]);
            var standaloneOk = false;
            try
            {
                var d = Path.Combine(probeRoot, "data");
                Directory.CreateDirectory(Path.Combine(d, "seeds", "wb-par-seed-1"));
                Directory.CreateDirectory(Path.Combine(d, "gamesim-assets", "vehicles"));
                Directory.CreateDirectory(Path.Combine(d, "interiors"));
                Directory.CreateDirectory(Path.Combine(d, "ui-toolkit"));
                File.WriteAllText(Path.Combine(d, "seeds", "wb-par-seed-1", "scene.json"), "{}");
                File.WriteAllBytes(Path.Combine(d, "seeds", "wb-par-seed-1", "terrain.bin"), new byte[4]);
                File.WriteAllBytes(Path.Combine(d, "gamesim-assets", "uma_male_animated.glb"), new byte[4]);
                File.WriteAllText(Path.Combine(d, "interiors", "interior-prop-bindings.json"), "{}");

                var p = ResolveCore(null, probeRoot, probeRoot, null, null, null, isExportedBinary: true);
                standaloneOk = p.IsStandalone && p.HasWorldSeed && p.SeedLabel == "wb-par-seed-1"
                    && p.PlayerGlbPath.StartsWith(d, StringComparison.OrdinalIgnoreCase)
                    && p.InteriorBindingsPath.StartsWith(d, StringComparison.OrdinalIgnoreCase)
                    && p.UiToolkitDir.StartsWith(d, StringComparison.OrdinalIgnoreCase)
                    && !p.WorldSimCacheDir.StartsWith(@"A:\ZomberaTemp", StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                if (Directory.Exists(probeRoot)) Directory.Delete(probeRoot, recursive: true);
            }

            var mode = live?.IsStandalone == true ? "Standalone" : "Dev";
            return new PathResolutionSelfTestResult(assetsOk && cacheIsolatedOk && standaloneOk, mode, standaloneOk, cacheIsolatedOk, assetsOk, live?.SeedLabel ?? "none");
        }

        private static string ResolveDataDir(string envDataDir, string exeDir, string projectDir) =>
            FirstExistingDir(
                envDataDir?.Trim(),
                PathCombineSafe(exeDir, "data"),
                PathCombineSafe(projectDir, "data"));

        private static string ResolveWbParViewerDir(string repoRoot)
        {
            var env = System.Environment.GetEnvironmentVariable("ORCH_WB_PAR_ROOT");
            var fromEnv = ExistingDir(PathCombineSafe(env, "viewer-current"));
            if (!string.IsNullOrEmpty(fromEnv)) return fromEnv;
            var parent = !string.IsNullOrEmpty(repoRoot) ? Directory.GetParent(repoRoot)?.FullName : null;
            var sibling = ExistingDir(PathCombineSafe(parent, "ZomberaTemp", "wb-par", "viewer-current"));
            if (!string.IsNullOrEmpty(sibling)) return sibling;
            return !string.IsNullOrEmpty(repoRoot) ? ExistingDir(@"A:\ZomberaTemp\wb-par\viewer-current") : "";
        }

        private static string FindRepoRoot(string startDir, string envRepoRoot, bool isExportedBinary)
        {
            var fromEnv = ExistingDir(envRepoRoot?.Trim());
            if (!string.IsNullOrEmpty(fromEnv)) return fromEnv;
            if (isExportedBinary) return "";

            var dir = !string.IsNullOrWhiteSpace(startDir) && Directory.Exists(startDir) ? new DirectoryInfo(startDir) : null;
            for (var i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "Assets"))
                    && Directory.Exists(Path.Combine(dir.FullName, "tools"))
                    && Directory.Exists(Path.Combine(dir.FullName, "artifacts", "orch", "gamesim-assets")))
                    return dir.FullName;

            return ExistingDir(@"A:\Zombera");
        }

        private static (string Label, string Scene, string Terrain) FindBestWorldSeed(string dataDir, string repoRoot, string seedOverride)
        {
            if (!string.IsNullOrWhiteSpace(seedOverride))
            {
                var ov = seedOverride.Trim();
                if (TrySeedDir(PathCombineSafe(dataDir, "seeds", ov), ov, out var r1)) return r1;
                if (TrySeedDir(PathCombineSafe(dataDir, ov), ov, out var r2)) return r2;
                if (TrySeedDir(PathCombineSafe(ResolveWbParViewerDir(repoRoot), ov), ov, out var r3)) return r3;
                if (TrySeedDir(ov, Path.GetFileName(ov), out var r4)) return r4;
            }

            if (!string.IsNullOrEmpty(dataDir))
            {
                foreach (var name in PreferredSeedNames)
                    if (TrySeedDir(Path.Combine(dataDir, "seeds", name), name, out var r)) return r;
                if (TrySeedDir(Path.Combine(dataDir, "world"), "world", out var rw)) return rw;
                if (TrySeedDir(dataDir, "bundled", out var rd)) return rd;
                var seedsRoot = Path.Combine(dataDir, "seeds");
                if (Directory.Exists(seedsRoot))
                    foreach (var sub in Directory.EnumerateDirectories(seedsRoot))
                        if (TrySeedDir(sub, Path.GetFileName(sub), out var rs)) return rs;
            }

            if (!string.IsNullOrEmpty(repoRoot))
            {
                if (TrySeedDir(PathCombineSafe(ResolveWbParViewerDir(repoRoot), "seed-1"), "wb-par-seed-1", out var rWb)) return rWb;
                foreach (var rel in PreferredSceneDirs)
                    if (TrySeedDir(Path.Combine(repoRoot, rel), Path.GetFileName(rel), out var rp)) return rp;
                var offlineRoot = Path.Combine(repoRoot, "artifacts", "offline-world");
                if (Directory.Exists(offlineRoot))
                {
                    var candidate = Directory.EnumerateFiles(offlineRoot, "scene.json", SearchOption.AllDirectories)
                        .Select(p => new FileInfo(p))
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault(f => File.Exists(Path.Combine(f.DirectoryName ?? "", "terrain.bin")));
                    if (candidate?.DirectoryName != null)
                        return (Path.GetFileName(candidate.DirectoryName), candidate.FullName, Path.Combine(candidate.DirectoryName, "terrain.bin"));
                }
            }
            return ("none", "", "");
        }

        private static bool TrySeedDir(string dir, string label, out (string Label, string Scene, string Terrain) hit)
        {
            hit = default;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
            var sub = Path.Combine(dir, "scene");
            foreach (var cand in new[] { sub, dir })
            {
                var s = Path.Combine(cand, "scene.json");
                var t = Path.Combine(cand, "terrain.bin");
                if (File.Exists(s) && File.Exists(t))
                {
                    hit = (string.IsNullOrWhiteSpace(label) ? Path.GetFileName(dir) : label, s, t);
                    return true;
                }
            }
            return false;
        }

        private static string PathCombineSafe(string root, params string[] parts)
        {
            if (string.IsNullOrWhiteSpace(root)) return "";
            var cur = root;
            for (var i = 0; i < parts.Length; i++) cur = Path.Combine(cur, parts[i]);
            return cur;
        }

        private static string ExistingDir(string dir) => !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : "";

        private static string FirstExisting(params string[] paths)
        {
            for (var i = 0; i < paths.Length; i++)
                if (!string.IsNullOrWhiteSpace(paths[i]) && File.Exists(paths[i])) return paths[i];
            return "";
        }

        private static string FirstExistingDir(params string[] dirs)
        {
            for (var i = 0; i < dirs.Length; i++)
                if (!string.IsNullOrWhiteSpace(dirs[i]) && Directory.Exists(dirs[i])) return dirs[i];
            return "";
        }
    }
}
