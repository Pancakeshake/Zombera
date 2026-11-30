// ZomberaWorldLocator.cs — Resolves Zombera repo root, best available world seed
// (scene.json + terrain.bin), and exported GLB character/vehicle assets.

using System;
using System.IO;
using System.Linq;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class ZomberaAssetPaths
    {
        public string RepoRoot { get; init; } = "";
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
        public string KitIndexPath { get; init; } = "";
        public string EdgeKitIndexPath { get; init; } = "";
        public bool HasWorldSeed => File.Exists(SceneJsonPath) && File.Exists(TerrainBinPath);
    }

    public static class ZomberaWorldLocator
    {
        private static readonly string[] PreferredSceneDirs =
        {
            @"artifacts\offline-world\road-kit\city-pad-mix\partial-production-profiles",
            @"artifacts\offline-world\road-kit\20261113-metropolis-unity-baseline\offline\scene",
            @"artifacts\offline-world\road-kit\20261113-first-slice\preview-final\scene",
            @"artifacts\offline-world\road-kit\city-grounding-review\scene"
        };

        public static ZomberaAssetPaths Resolve(string seedOverride = null)
        {
            var projectDir = ProjectSettings.GlobalizePath("res://");
            var repoRoot = FindRepoRoot(projectDir);
            var (label, scenePath, terrainPath) = FindBestWorldSeed(repoRoot, seedOverride);

            var assetsDir = Path.Combine(repoRoot, "artifacts", "orch", "gamesim-assets");
            var vehiclesDir = Path.Combine(assetsDir, "vehicles");
            var combatDir = Path.Combine(assetsDir, "combat");
            var playerGlb = FirstExisting(
                Path.Combine(assetsDir, "uma_male_animated.glb"),
                Path.Combine(assetsDir, "humanoid_animated.glb"));
            var femaleGlb = FirstExisting(Path.Combine(assetsDir, "uma_female_animated.glb"), playerGlb);
            var vehicleGlb = FirstExisting(
                Path.Combine(vehiclesDir, "svp_sedan1.glb"),
                Path.Combine(vehiclesDir, "svp_car1.glb"),
                Path.Combine(vehiclesDir, "mil_car1.glb"));
            var wbParViewer = ResolveWbParViewerDir(repoRoot);
            var kitIndex = !string.IsNullOrEmpty(wbParViewer)
                ? FirstExisting(Path.Combine(wbParViewer, "kit", "index.json")) : "";
            var edgeKitIndex = !string.IsNullOrEmpty(wbParViewer)
                ? FirstExisting(Path.Combine(wbParViewer, "edge-kit", "index.json")) : "";
            var interiorBindings = FirstExisting(
                Path.Combine(repoRoot, "scripts", "orch", "world-viewer", "interior-lab", "interior-prop-bindings.json"),
                Path.Combine(repoRoot, "Assets", "Resources", "Interiors", "interior-prop-bindings.json"));

            return new ZomberaAssetPaths
            {
                RepoRoot = repoRoot,
                SeedLabel = label,
                SceneJsonPath = scenePath,
                TerrainBinPath = terrainPath,
                PlayerGlbPath = playerGlb,
                FemaleGlbPath = femaleGlb,
                MaleGarmentsGlbPath = FirstExisting(Path.Combine(assetsDir, "uma_garments_male.glb")),
                FemaleGarmentsGlbPath = FirstExisting(Path.Combine(assetsDir, "uma_garments_female.glb")),
                GarmentsManifestPath = FirstExisting(Path.Combine(assetsDir, "uma_garments_manifest.json")),
                VehicleGlbPath = vehicleGlb,
                VehiclesDir = Directory.Exists(vehiclesDir) ? vehiclesDir : "",
                CombatAssetsDir = Directory.Exists(combatDir) ? combatDir : "",
                InteriorBindingsPath = interiorBindings,
                KitIndexPath = kitIndex,
                EdgeKitIndexPath = edgeKitIndex
            };
        }

        private static string ResolveWbParViewerDir(string repoRoot)
        {
            var env = System.Environment.GetEnvironmentVariable("ORCH_WB_PAR_ROOT");
            if (!string.IsNullOrWhiteSpace(env))
            {
                var p = Path.Combine(env, "viewer-current");
                if (Directory.Exists(p)) return p;
            }
            var parent = Directory.GetParent(repoRoot)?.FullName;
            if (!string.IsNullOrEmpty(parent))
            {
                var p = Path.Combine(parent, "ZomberaTemp", "wb-par", "viewer-current");
                if (Directory.Exists(p)) return p;
            }
            const string fallback = @"A:\ZomberaTemp\wb-par\viewer-current";
            return Directory.Exists(fallback) ? fallback : "";
        }

        private static string FindRepoRoot(string startDir)
        {
            var dir = new DirectoryInfo(startDir);
            for (var i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Assets")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "tools")) &&
                    // a git worktree has Assets/tools but not the gitignored world data; keep walking to the main checkout
                    Directory.Exists(Path.Combine(dir.FullName, "artifacts", "offline-world")))
                {
                    return dir.FullName;
                }
            }
            return @"A:\Zombera";
        }

        private static (string Label, string Scene, string Terrain) FindBestWorldSeed(string repoRoot, string seedOverride)
        {
            // The latest Orch iter48 seed (wb-par viewer-current\seed-1) is the default world.
            var wbParSeed = FindWbParSeed(ResolveWbParViewerDir(repoRoot),
                string.IsNullOrWhiteSpace(seedOverride) ? DefaultWbParSeed : seedOverride.Trim());
            if (wbParSeed.Scene != null) return wbParSeed;
            if (!string.IsNullOrWhiteSpace(seedOverride))
            {
                if (Directory.Exists(seedOverride))
                {
                    var s = Path.Combine(seedOverride, "scene.json");
                    var t = Path.Combine(seedOverride, "terrain.bin");
                    if (File.Exists(s) && File.Exists(t))
                        return (Path.GetFileName(seedOverride), s, t);
                }
            }

            foreach (var rel in PreferredSceneDirs)
            {
                var full = Path.Combine(repoRoot, rel);
                var scene = Path.Combine(full, "scene.json");
                var terrain = Path.Combine(full, "terrain.bin");
                if (File.Exists(scene) && File.Exists(terrain))
                    return (Path.GetFileName(full), scene, terrain);
            }

            var offlineRoot = Path.Combine(repoRoot, "artifacts", "offline-world");
            if (!Directory.Exists(offlineRoot))
                return ("none", "", "");

            var candidate = Directory.EnumerateFiles(offlineRoot, "scene.json", SearchOption.AllDirectories)
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault(f => File.Exists(Path.Combine(f.DirectoryName ?? "", "terrain.bin")));

            if (candidate == null)
                return ("none", "", "");

            var dir = candidate.DirectoryName ?? "";
            return (Path.GetFileName(dir), candidate.FullName, Path.Combine(dir, "terrain.bin"));
        }

        private const string DefaultWbParSeed = "seed-1";

        // viewer-current\seed-N keeps scene.json + terrain.bin under scene\ (older layouts had them at the top).
        private static (string Label, string Scene, string Terrain) FindWbParSeed(string wbParViewer, string seed)
        {
            if (string.IsNullOrEmpty(wbParViewer)) return (null, null, null);
            var root = Path.Combine(wbParViewer, seed);
            foreach (var d in new[] { Path.Combine(root, "scene"), root })
            {
                var s = Path.Combine(d, "scene.json");
                var t = Path.Combine(d, "terrain.bin");
                if (File.Exists(s) && File.Exists(t)) return ("wb-par-" + seed, s, t);
            }
            return (null, null, null);
        }

        private static string FirstExisting(params string[] paths)
        {
            foreach (var p in paths)
            {
                if (File.Exists(p)) return p;
            }
            return "";
        }
    }
}
