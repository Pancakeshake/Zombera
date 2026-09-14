// TerrainPaintMarkerAudit.cs
// Finds terrain paint markers in the active scene, converts each marker's renderer bounds into an alphamap
// rectangle per overlapping tile, and samples what is actually painted + how high/steep the ground is there.
// Output: artifacts/terrain-markers/markers.json + markers.md

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.TerrainMarkers;

namespace Zombera.Editor.TerrainSnapshot
{
    public static class TerrainPaintMarkerAudit
    {
        public const string DefaultPrefix = "FIX_";
        public const string RootObjectName = "__PaintMarkers";
        public const float PaintedWeightThreshold = 0.05f;

        public static string Run(string prefix = DefaultPrefix, bool includeInactive = true)
        {
            var activePrefix = string.IsNullOrEmpty(prefix) ? DefaultPrefix : prefix;
            var markers = Discover(activePrefix, includeInactive);

            var report = new MarkerAuditReport
            {
                generatedUtc = DateTime.UtcNow.ToString("o"),
                scenePath = SceneManager.GetActiveScene().path,
                prefix = activePrefix,
                markerCount = markers.Count,
            };

            foreach (var marker in markers)
                report.findings.Add(Analyze(marker, report.warnings));

            var dir = TerrainSnapshotIO.MarkersDir;
            TerrainSnapshotIO.EnsureDirectory(dir);
            TerrainSnapshotIO.WriteText(Path.Combine(dir, "markers.json"), JsonUtility.ToJson(report, true));

            var markdownPath = Path.Combine(dir, "markers.md");
            TerrainSnapshotIO.WriteText(markdownPath, TerrainPaintMarkerReport.Render(report));
            return $"markers prefix={activePrefix} found={report.markerCount} warnings={report.warnings.Count} report={markdownPath}";
        }

        private static List<GameObject> Discover(string prefix, bool includeInactive)
        {
            var mode = includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude;
            var transforms = UnityEngine.Object.FindObjectsByType<Transform>(mode, FindObjectsSortMode.None);

            var markers = new List<GameObject>();
            foreach (var candidate in transforms)
            {
                if (IsMarker(candidate.gameObject, prefix))
                    markers.Add(candidate.gameObject);
            }
            markers.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return markers;
        }

        private static bool IsMarker(GameObject candidate, string prefix)
        {
            if (candidate.GetComponent<TerrainPaintMarker>() != null)
                return true;
            return candidate.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static MarkerFinding Analyze(GameObject marker, List<string> warnings)
        {
            var position = marker.transform.position;
            var finding = new MarkerFinding
            {
                name = marker.name,
                path = PathOf(marker),
                posX = position.x,
                posY = position.y,
                posZ = position.z,
            };

            ReadDescriptor(marker, finding, warnings);

            if (!TryResolveBounds(marker, out var bounds))
            {
                warnings.Add($"{marker.name}: no Renderer or Collider — area unknown, sampling a 10 m fallback box");
                bounds = new Bounds(position, new Vector3(10f, 1f, 10f));
                finding.hasBounds = false;
            }
            else
            {
                finding.hasBounds = true;
            }

            finding.markerSizeX = bounds.size.x;
            finding.markerSizeZ = bounds.size.z;

            foreach (var terrain in TerrainSnapshotCapture.CollectTerrains())
            {
                var sample = SampleTerrain(terrain, bounds);
                if (sample != null)
                    finding.tiles.Add(sample);
            }

            if (finding.tiles.Count == 0)
                warnings.Add($"{marker.name}: does not overlap any terrain tile");
            return finding;
        }

        private static void ReadDescriptor(GameObject marker, MarkerFinding finding, List<string> warnings)
        {
            var descriptor = marker.GetComponent<TerrainPaintMarker>();
            if (descriptor == null)
            {
                warnings.Add($"{marker.name}: name-only marker (no TerrainPaintMarker component)");
                return;
            }

            finding.issue = descriptor.issue;
            finding.expected = descriptor.expected;
            finding.layerHint = descriptor.layerHint;
            finding.notes = descriptor.notes;
            finding.severity = descriptor.severity;
        }

        private static bool TryResolveBounds(GameObject marker, out Bounds bounds)
        {
            var renderer = marker.GetComponentInChildren<Renderer>();
            if (renderer != null)
            {
                bounds = renderer.bounds;
                return true;
            }

            var collider = marker.GetComponentInChildren<Collider>();
            if (collider != null)
            {
                bounds = collider.bounds;
                return true;
            }

            bounds = default;
            return false;
        }

        private static MarkerTileSample SampleTerrain(Terrain terrain, Bounds bounds)
        {
            var data = terrain.terrainData;
            if (data == null)
                return null;

            var origin = terrain.transform.position;
            var size = data.size;
            var minX = Mathf.Max(bounds.min.x, origin.x);
            var maxX = Mathf.Min(bounds.max.x, origin.x + size.x);
            var minZ = Mathf.Max(bounds.min.z, origin.z);
            var maxZ = Mathf.Min(bounds.max.z, origin.z + size.z);
            if (minX >= maxX || minZ >= maxZ)
                return null;

            var sample = new MarkerTileSample
            {
                terrainName = terrain.name,
                worldMinX = minX,
                worldMaxX = maxX,
                worldMinZ = minZ,
                worldMaxZ = maxZ,
            };

            SampleAlphamap(data, origin, size, minX, maxX, minZ, maxZ, sample);
            SampleHeights(data, origin, size, minX, maxX, minZ, maxZ, sample);
            return sample;
        }

        private static void SampleAlphamap(
            TerrainData data,
            Vector3 origin,
            Vector3 size,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            MarkerTileSample sample)
        {
            var width = data.alphamapWidth;
            var height = data.alphamapHeight;
            var layers = data.alphamapLayers;

            var x0 = CellIndex(minX, origin.x, size.x, width);
            var x1 = CellIndex(maxX, origin.x, size.x, width);
            var z0 = CellIndex(minZ, origin.z, size.z, height);
            var z1 = CellIndex(maxZ, origin.z, size.z, height);
            var cellsX = x1 - x0 + 1;
            var cellsZ = z1 - z0 + 1;

            sample.alphaMinX = x0;
            sample.alphaMaxX = x1;
            sample.alphaMinZ = z0;
            sample.alphaMaxZ = z1;
            sample.cellsX = cellsX;
            sample.cellsZ = cellsZ;

            var map = data.GetAlphamaps(x0, z0, cellsX, cellsZ);
            var sums = new double[layers];
            var maxes = new float[layers];
            var painted = new int[layers];

            for (var z = 0; z < cellsZ; z++)
            {
                for (var x = 0; x < cellsX; x++)
                    AccumulateLayers(map, z, x, layers, sums, maxes, painted);
            }

            var cellCount = cellsX * cellsZ;
            var terrainLayers = data.terrainLayers;
            for (var layer = 0; layer < layers; layer++)
            {
                sample.layers.Add(new MarkerLayerWeight
                {
                    index = layer,
                    name = LayerName(terrainLayers, layer),
                    meanWeight = (float)(sums[layer] / cellCount),
                    maxWeight = maxes[layer],
                    coverage = painted[layer] / (float)cellCount,
                });
            }

            sample.layers.Sort((a, b) => b.meanWeight.CompareTo(a.meanWeight));
            sample.dominantLayer = sample.layers.Count > 0 && sample.layers[0].meanWeight > 0f
                ? $"#{sample.layers[0].index} {sample.layers[0].name} ({sample.layers[0].meanWeight:F2})"
                : "none";
        }

        private static void AccumulateLayers(
            float[,,] map,
            int z,
            int x,
            int layers,
            double[] sums,
            float[] maxes,
            int[] painted)
        {
            for (var layer = 0; layer < layers; layer++)
            {
                var weight = map[z, x, layer];
                sums[layer] += weight;
                if (weight > maxes[layer])
                    maxes[layer] = weight;
                if (weight >= PaintedWeightThreshold)
                    painted[layer]++;
            }
        }

        private static void SampleHeights(
            TerrainData data,
            Vector3 origin,
            Vector3 size,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            MarkerTileSample sample)
        {
            var resolution = data.heightmapResolution;
            if (resolution < 2)
                return;

            var x0 = CellIndex(minX, origin.x, size.x, resolution);
            var x1 = CellIndex(maxX, origin.x, size.x, resolution);
            var z0 = CellIndex(minZ, origin.z, size.z, resolution);
            var z1 = CellIndex(maxZ, origin.z, size.z, resolution);
            var cellsX = x1 - x0 + 1;
            var cellsZ = z1 - z0 + 1;

            var heights = data.GetHeights(x0, z0, cellsX, cellsZ);
            var spacingX = size.x / (resolution - 1);
            var spacingZ = size.z / (resolution - 1);

            var minHeight = float.MaxValue;
            var maxHeight = float.MinValue;
            var maxSlope = 0f;
            var sum = 0d;

            for (var z = 0; z < cellsZ; z++)
            {
                for (var x = 0; x < cellsX; x++)
                {
                    var metres = origin.y + heights[z, x] * size.y;
                    minHeight = Mathf.Min(minHeight, metres);
                    maxHeight = Mathf.Max(maxHeight, metres);
                    sum += metres;
                    maxSlope = Mathf.Max(maxSlope,
                        SlopeDegrees(heights, z, x, cellsX, cellsZ, size.y, spacingX, spacingZ));
                }
            }

            sample.heightMin = minHeight;
            sample.heightMax = maxHeight;
            sample.heightMean = (float)(sum / (cellsX * cellsZ));
            sample.maxSlopeDegrees = maxSlope;
        }

        private static float SlopeDegrees(
            float[,] heights,
            int z,
            int x,
            int cellsX,
            int cellsZ,
            float sizeY,
            float spacingX,
            float spacingZ)
        {
            var xa = x > 0 ? x - 1 : x;
            var xb = x < cellsX - 1 ? x + 1 : x;
            var za = z > 0 ? z - 1 : z;
            var zb = z < cellsZ - 1 ? z + 1 : z;

            var dx = (heights[z, xb] - heights[z, xa]) * sizeY / Mathf.Max(0.0001f, (xb - xa) * spacingX);
            var dz = (heights[zb, x] - heights[za, x]) * sizeY / Mathf.Max(0.0001f, (zb - za) * spacingZ);
            return Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
        }

        private static int CellIndex(float world, float origin, float size, int resolution)
        {
            if (size <= 0f)
                return 0;
            var normalized = (world - origin) / size;
            return Mathf.Clamp(Mathf.FloorToInt(normalized * resolution), 0, resolution - 1);
        }

        private static string LayerName(TerrainLayer[] layers, int index)
        {
            if (layers == null || index >= layers.Length || layers[index] == null)
                return "layer_" + index;
            return layers[index].name;
        }

        private static string PathOf(GameObject target)
        {
            var path = target.name;
            var parent = target.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }
            return path;
        }
    }
}
