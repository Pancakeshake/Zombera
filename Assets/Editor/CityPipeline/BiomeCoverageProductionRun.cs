#if UNITY_EDITOR
// BiomeCoverageProductionRun.cs
// One-shot production verification for biome coverage: runs the Hub pipeline on the Large tier for a
// fixed seed through natural surface painting, then writes the durable coverage report, a terrain
// layer histogram, and gameplay-distance screenshots.
//
// Everything is written to disk inside the call, because any domain reload drops the live BiomeField
// held by WorldBuilderService. The scene is never saved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    public static class BiomeCoverageProductionRun
    {
        public const int ProductionSeed = 12345;

        private const string SurfacePalettePath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/WorldSurfacePalette.asset";

        private const int LayerSamplesPerAxis = 32;
        private const int ScreenshotWidth = 1600;
        private const int ScreenshotHeight = 900;

        [MenuItem("Tools/World/Biome Coverage — Run Production Large (seed 12345)")]
        private static void RunProductionFromMenu() => Debug.Log("[BiomeCoverageRun] " + RunProduction(ProductionSeed));

        /// <summary>Runs the production Large pipeline and immediately writes every artifact.</summary>
        public static string RunProduction(int seed)
        {
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
                return "FAILED: CityPrefabRoadNetworkBuilder was not found in the open scene(s).";

            var window = ScriptableObject.CreateInstance<CityPipelineRunnerWindow>();
            try
            {
                window.SetBuilder(builder);
                window.SetVerificationWorldConfig(WorldMapSizeTier.Large, seed);
                window.DisableFastIterationMode();

                var ok = window.TryRunPipelineStageRangeSynchronously(
                    WorldBuildStageId.ResetGeneratedWorld,
                    WorldBuildStageId.PaintNaturalSurfaces,
                    out var error,
                    7200f);
                if (!ok)
                    return "FAILED: " + error + "\n" + window.GetLastPipelineStageLog();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }

            var artifacts = WriteArtifacts(seed);
            return "PIPELINE_OK -> " + artifacts;
        }

        /// <summary>Writes the coverage report, layer histogram, and screenshots for the live field.</summary>
        public static string WriteArtifacts(int seed)
        {
            var label = $"large-seed-{seed}";
            var report = BiomeCoverageReport.Run(label);
            var dir = Path.Combine(BiomeCoverageReport.RootDir, label);

            var layers = WriteLayerCoverage(dir);
            var coast = BiomeCoastCoverage.Write(dir, SurfacePalettePath);
            var shots = WriteScreenshots(dir);
            return $"{report} | layers=({layers}) | coast=({coast}) | screenshots={shots}";
        }

        // ---------------------------------------------------------------- terrain layers

        private static string WriteLayerCoverage(string dir)
        {
            var palette = AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePalettePath);
            var names = BuildSemanticNames(palette);
            var counts = new int[WorldSurfacePalette.MaxLayerIndex + 1];
            var terrains = Terrain.activeTerrains;
            var samples = 0;

            for (var i = 0; i < terrains.Length; i++)
                samples += SampleTerrain(terrains[i], counts);

            Directory.CreateDirectory(dir);
            var builder = new StringBuilder();
            builder.AppendLine("# Terrain surface layer coverage — production Large");
            builder.AppendLine();
            builder.AppendLine($"- Terrains sampled: {terrains.Length}");
            builder.AppendLine($"- Alphamap samples: {samples:N0} ({LayerSamplesPerAxis}x{LayerSamplesPerAxis} per terrain)");
            builder.AppendLine();
            builder.AppendLine("| Layer | Semantic | Dominant samples | Share |");
            builder.AppendLine("|---|---|---|---|");
            for (var layer = 0; layer < counts.Length; layer++)
            {
                if (counts[layer] == 0)
                    continue;
                var share = samples > 0 ? counts[layer] / (float)samples : 0f;
                builder.AppendLine(
                    $"| {layer} | {names[layer]} | {counts[layer]:N0} | {share * 100f:0.0}% |");
            }

            builder.AppendLine();
            builder.AppendLine("Layers never dominant: " + string.Join(", ", NeverDominant(counts, names)));
            var path = Path.Combine(dir, "terrain-layers.md");
            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
            return $"terrains={terrains.Length} samples={samples} report={path}";
        }

        internal static string[] BuildSemanticNames(WorldSurfacePalette palette)
        {
            var names = new string[WorldSurfacePalette.MaxLayerIndex + 1];
            for (var i = 0; i < names.Length; i++)
                names[i] = "layer_" + i;
            var mappings = palette != null ? palette.Mappings : null;
            if (mappings == null)
                return names;

            for (var i = 0; i < mappings.Count; i++)
            {
                var mapping = mappings[i];
                if (mapping == null || mapping.LayerIndex < 0 || mapping.LayerIndex >= names.Length)
                    continue;
                names[mapping.LayerIndex] = mapping.SemanticName;
            }

            return names;
        }

        private static List<string> NeverDominant(int[] counts, string[] names)
        {
            var missing = new List<string>();
            for (var layer = 0; layer < counts.Length; layer++)
            {
                if (counts[layer] == 0)
                    missing.Add($"{layer}:{names[layer]}");
            }

            return missing;
        }

        private static int SampleTerrain(Terrain terrain, int[] counts)
        {
            var data = terrain != null ? terrain.terrainData : null;
            if (data == null)
                return 0;

            var width = data.alphamapWidth;
            var height = data.alphamapHeight;
            var layers = Mathf.Min(data.alphamapLayers, counts.Length);
            if (width <= 0 || height <= 0 || layers <= 0)
                return 0;

            var samples = 0;
            for (var sy = 0; sy < LayerSamplesPerAxis; sy++)
            {
                var y = Mathf.Clamp(sy * height / LayerSamplesPerAxis, 0, height - 1);
                var row = data.GetAlphamaps(0, y, width, 1);
                for (var sx = 0; sx < LayerSamplesPerAxis; sx++)
                {
                    var x = Mathf.Clamp(sx * width / LayerSamplesPerAxis, 0, width - 1);
                    var best = 0;
                    var bestWeight = -1f;
                    for (var layer = 0; layer < layers; layer++)
                    {
                        var weight = row[0, x, layer];
                        if (weight <= bestWeight)
                            continue;
                        bestWeight = weight;
                        best = layer;
                    }

                    counts[best]++;
                    samples++;
                }
            }

            return samples;
        }

        // ---------------------------------------------------------------- screenshots

        /// <summary>Re-captures the gameplay-distance screenshots for the already-painted world.</summary>
        [MenuItem("Tools/World/Biome Coverage — Re-capture Screenshots")]
        public static string CaptureScreenshots()
        {
            var dir = Path.Combine(BiomeCoverageReport.RootDir, $"large-seed-{ProductionSeed}");
            var result = WriteScreenshots(dir);
            Debug.Log("[BiomeCoverageRun] screenshots: " + result);
            return result;
        }

        private static string WriteScreenshots(string dir)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains.Length == 0)
                return "none (no active terrain)";

            var bounds = TerrainBounds(terrains);
            var centre = bounds.center;
            var pivot = centre + Vector3.up * 40f;
            Directory.CreateDirectory(dir);

            var shots = new (string name, Vector3 position)[]
            {
                ("gameplay-distance-centre", centre + new Vector3(-900f, 760f, -1900f)),
                ("gameplay-distance-northwest", centre + new Vector3(-4200f, 980f, 4200f)),
                ("gameplay-distance-southeast", centre + new Vector3(4500f, 980f, -4500f)),
                ("gameplay-distance-low", centre + new Vector3(-260f, 150f, -430f))
            };

            var written = new List<string>();
            for (var i = 0; i < shots.Length; i++)
            {
                var path = Path.Combine(dir, shots[i].name + ".png");
                if (Capture(shots[i].position, pivot, path))
                    written.Add(shots[i].name);
            }

            return written.Count == 0 ? "failed" : string.Join(",", written);
        }

        private static Bounds TerrainBounds(Terrain[] terrains)
        {
            var first = terrains[0];
            var bounds = new Bounds(
                first.transform.position + first.terrainData.size * 0.5f, Vector3.zero);
            for (var i = 1; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                bounds.Encapsulate(terrain.transform.position + terrain.terrainData.size * 0.5f);
            }

            return bounds;
        }

        private static bool Capture(Vector3 position, Vector3 lookAt, string path)
        {
            var cameraObject = new GameObject("BiomeCoverageCaptureCamera");
            RenderTexture target = null;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = position;
                camera.transform.LookAt(lookAt);
                camera.fieldOfView = 60f;
                camera.nearClipPlane = 1f;
                camera.farClipPlane = 30000f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.52f, 0.68f, 0.86f, 1f);

                target = new RenderTexture(ScreenshotWidth, ScreenshotHeight, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = target;
                camera.Render();

                var previous = RenderTexture.active;
                RenderTexture.active = target;
                var texture = new Texture2D(ScreenshotWidth, ScreenshotHeight, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, ScreenshotWidth, ScreenshotHeight), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;

                File.WriteAllBytes(path, texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[BiomeCoverageRun] screenshot '{path}' failed: {exception.Message}");
                return false;
            }
            finally
            {
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }

                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }
    }
}
#endif
