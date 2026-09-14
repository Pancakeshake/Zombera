// TerrainSnapshotDiff.cs
// Compares two terrain paint snapshots and reports what moved: alphamap weight per layer, bbox of change, height deltas.
// Reads the gzipped payloads written by TerrainSnapshotCapture, so only changed terrains are loaded in full.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Zombera.Editor.TerrainSnapshot
{
    public static class TerrainSnapshotDiff
    {
        private const int ByteChangeThreshold = 1;
        private const float MinHeightDeltaMetres = 0.001f;

        /// <summary>Builds diff.json + diff.md (and change PNGs) next to the compare snapshot.</summary>
        public static string Run(string baselineLabel, string compareLabel, bool writeImages = true)
        {
            var baselineDir = TerrainSnapshotIO.SnapshotDir(baselineLabel);
            var compareDir = TerrainSnapshotIO.SnapshotDir(compareLabel);

            var baseline = TerrainSnapshotCapture.ReadManifest(baselineDir);
            if (baseline == null)
                return "diff failed: no baseline manifest at " + baselineDir;

            var compare = TerrainSnapshotCapture.ReadManifest(compareDir);
            if (compare == null)
                return "diff failed: no compare manifest at " + compareDir;

            var report = Build(baselineDir, compareDir, baseline, compare, writeImages);
            TerrainSnapshotIO.WriteText(Path.Combine(compareDir, "diff.json"), JsonUtility.ToJson(report, true));
            var reportPath = Path.Combine(compareDir, "diff.md");
            TerrainSnapshotIO.WriteText(reportPath, TerrainSnapshotDiffMarkdown.Render(report));
            return $"diff baseline={baselineLabel} compare={compareLabel} changed={report.terrainsChanged}/{report.terrainsCompared} report={reportPath}";
        }

        private static TerrainSnapshotDiffReport Build(
            string baselineDir,
            string compareDir,
            TerrainSnapshotManifest baseline,
            TerrainSnapshotManifest compare,
            bool writeImages)
        {
            var report = new TerrainSnapshotDiffReport
            {
                baselineLabel = baseline.label,
                compareLabel = compare.label,
                generatedUtc = DateTime.UtcNow.ToString("o"),
            };

            var before = IndexByName(baseline);
            var after = IndexByName(compare);
            CollectOneSided(before, after, report.terrainsOnlyInBaseline);
            CollectOneSided(after, before, report.terrainsOnlyInCompare);

            var layerNames = LayerNames(compare);
            foreach (var pair in after)
            {
                if (!before.TryGetValue(pair.Key, out var previous))
                    continue;
                report.terrainsCompared++;
                var change = CompareTerrain(baselineDir, compareDir, previous, pair.Value, layerNames, writeImages);
                if (change != null)
                    report.changes.Add(change);
            }

            report.changes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            report.terrainsChanged = report.changes.Count;
            return report;
        }

        private static TerrainChange CompareTerrain(
            string baselineDir,
            string compareDir,
            TerrainSnapshotEntry previous,
            TerrainSnapshotEntry current,
            string[] layerNames,
            bool writeImages)
        {
            var alphaChanged = !string.Equals(previous.alphaHash, current.alphaHash, StringComparison.Ordinal);
            var heightChanged = !string.Equals(previous.heightHash, current.heightHash, StringComparison.Ordinal);
            if (!alphaChanged && !heightChanged)
                return null;

            var change = new TerrainChange
            {
                name = current.name,
                posX = current.posX,
                posZ = current.posZ,
                sizeX = current.sizeX,
                sizeZ = current.sizeZ,
                alphamapChanged = alphaChanged,
                heightChanged = heightChanged,
            };

            var beforeAlpha = alphaChanged ? TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.AlphaPath(baselineDir, current.name)) : null;
            var afterAlpha = alphaChanged ? TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.AlphaPath(compareDir, current.name)) : null;
            var beforeHeight = heightChanged ? TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.HeightPath(baselineDir, current.name)) : null;
            var afterHeight = heightChanged ? TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.HeightPath(compareDir, current.name)) : null;

            AnalyzeAlphamaps(beforeAlpha, afterAlpha, current, layerNames, change);
            AnalyzeHeights(beforeHeight, afterHeight, current, change);

            if (writeImages)
            {
                change.deltaImage = TerrainSnapshotDeltaImage.Write(
                    compareDir, current, beforeAlpha, afterAlpha, beforeHeight, afterHeight);
            }

            return change;
        }

        private static void AnalyzeAlphamaps(
            byte[] before,
            byte[] after,
            TerrainSnapshotEntry terrain,
            string[] layerNames,
            TerrainChange change)
        {
            if (!TryResolveAlphaLayout(before, after, terrain, out var width, out var height, out var layers))
                return;

            var delta = new LayerDeltaAccumulator(layers, layerNames);
            var minX = width;
            var minZ = height;
            var maxX = -1;
            var maxZ = -1;
            var changedCells = 0;

            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (!delta.AddCell(before, after, TerrainSnapshotPacking.AlphaOffset(x, z, width, layers)))
                        continue;
                    changedCells++;
                    minX = Mathf.Min(minX, x);
                    maxX = Mathf.Max(maxX, x);
                    minZ = Mathf.Min(minZ, z);
                    maxZ = Mathf.Max(maxZ, z);
                }
            }

            change.alphaWidth = width;
            change.alphaHeight = height;
            change.alphaCellsTotal = width * height;
            change.alphaCellsChanged = changedCells;
            change.layers = delta.Build();
            if (maxX < 0)
                return;

            change.alphaMinX = minX;
            change.alphaMaxX = maxX;
            change.alphaMinZ = minZ;
            change.alphaMaxZ = maxZ;
        }

        private static void AnalyzeHeights(byte[] before, byte[] after, TerrainSnapshotEntry terrain, TerrainChange change)
        {
            var resolution = terrain.heightmapResolution;
            if (!TryResolveHeightLayout(before, after, resolution))
                return;

            var beforeHeights = TerrainSnapshotPacking.UnpackHeightmap(before, resolution);
            var afterHeights = TerrainSnapshotPacking.UnpackHeightmap(after, resolution);

            var cellArea = terrain.sizeX / (resolution - 1) * (terrain.sizeZ / (resolution - 1));
            var minX = resolution;
            var minZ = resolution;
            var maxX = -1;
            var maxZ = -1;
            var changedCells = 0;
            var maxRise = 0f;
            var maxDrop = 0f;
            var volume = 0d;

            for (var z = 0; z < resolution; z++)
            {
                for (var x = 0; x < resolution; x++)
                {
                    var deltaMetres = (afterHeights[z, x] - beforeHeights[z, x]) * terrain.sizeY;
                    if (Mathf.Abs(deltaMetres) < MinHeightDeltaMetres)
                        continue;
                    changedCells++;
                    volume += deltaMetres * cellArea;
                    maxRise = Mathf.Max(maxRise, deltaMetres);
                    maxDrop = Mathf.Min(maxDrop, deltaMetres);
                    minX = Mathf.Min(minX, x);
                    maxX = Mathf.Max(maxX, x);
                    minZ = Mathf.Min(minZ, z);
                    maxZ = Mathf.Max(maxZ, z);
                }
            }

            change.heightResolution = resolution;
            change.heightCellsTotal = resolution * resolution;
            change.heightCellsChanged = changedCells;
            change.heightMaxRise = maxRise;
            change.heightMaxDrop = maxDrop;
            change.heightVolumeDelta = (float)volume;
            if (maxX < 0)
                return;

            change.heightMinX = minX;
            change.heightMaxX = maxX;
            change.heightMinZ = minZ;
            change.heightMaxZ = maxZ;
        }

        private static bool TryResolveAlphaLayout(
            byte[] before,
            byte[] after,
            TerrainSnapshotEntry terrain,
            out int width,
            out int height,
            out int layers)
        {
            width = terrain.alphamapResolution;
            layers = terrain.layerCount;
            height = 0;
            if (before == null || after == null || before.Length != after.Length)
                return false;
            if (width <= 0 || layers <= 0 || before.Length % (width * layers) != 0)
                return false;
            height = before.Length / (width * layers);
            return true;
        }

        private static bool TryResolveHeightLayout(byte[] before, byte[] after, int resolution)
        {
            if (before == null || after == null || before.Length != after.Length || resolution <= 1)
                return false;
            return before.Length == resolution * resolution * sizeof(float);
        }

        private static void CollectOneSided(
            Dictionary<string, TerrainSnapshotEntry> primary,
            Dictionary<string, TerrainSnapshotEntry> other,
            List<string> sink)
        {
            foreach (var pair in primary)
            {
                if (!other.ContainsKey(pair.Key))
                    sink.Add(pair.Key);
            }
        }

        private static Dictionary<string, TerrainSnapshotEntry> IndexByName(TerrainSnapshotManifest manifest)
        {
            var index = new Dictionary<string, TerrainSnapshotEntry>(manifest.terrains.Count, StringComparer.Ordinal);
            foreach (var entry in manifest.terrains)
                index[entry.name] = entry;
            return index;
        }

        private static string[] LayerNames(TerrainSnapshotManifest manifest)
        {
            var names = new string[manifest.layers.Count];
            foreach (var layer in manifest.layers)
            {
                if (layer.index >= 0 && layer.index < names.Length)
                    names[layer.index] = layer.name;
            }
            return names;
        }

        /// <summary>Accumulates per-layer weight movement across an alphamap.</summary>
        private sealed class LayerDeltaAccumulator
        {
            private readonly int _layers;
            private readonly string[] _names;
            private readonly int[] _gained;
            private readonly int[] _lost;
            private readonly int[] _increased;
            private readonly int[] _decreased;
            private readonly int[] _maxWeight;
            private readonly double[] _weightGained;
            private readonly double[] _weightLost;

            internal LayerDeltaAccumulator(int layers, string[] names)
            {
                _layers = layers;
                _names = names;
                _gained = new int[layers];
                _lost = new int[layers];
                _increased = new int[layers];
                _decreased = new int[layers];
                _maxWeight = new int[layers];
                _weightGained = new double[layers];
                _weightLost = new double[layers];
            }

            /// <summary>Folds one pixel's channels; returns true when any channel moved past the noise threshold.</summary>
            internal bool AddCell(byte[] before, byte[] after, int offset)
            {
                var changed = false;
                for (var layer = 0; layer < _layers; layer++)
                {
                    int oldWeight = before[offset + layer];
                    int newWeight = after[offset + layer];
                    if (newWeight > _maxWeight[layer])
                        _maxWeight[layer] = newWeight;

                    var delta = newWeight - oldWeight;
                    if (delta > ByteChangeThreshold)
                    {
                        changed = true;
                        if (oldWeight == 0)
                            _gained[layer]++;
                        else
                            _increased[layer]++;
                        _weightGained[layer] += delta / 255.0;
                    }
                    else if (delta < -ByteChangeThreshold)
                    {
                        changed = true;
                        if (newWeight == 0)
                            _lost[layer]++;
                        else
                            _decreased[layer]++;
                        _weightLost[layer] += -delta / 255.0;
                    }
                }
                return changed;
            }

            internal List<TerrainLayerChange> Build()
            {
                var changes = new List<TerrainLayerChange>();
                for (var layer = 0; layer < _layers; layer++)
                {
                    if (_gained[layer] == 0 && _lost[layer] == 0 && _increased[layer] == 0 && _decreased[layer] == 0)
                        continue;
                    changes.Add(new TerrainLayerChange
                    {
                        index = layer,
                        name = _names != null && layer < _names.Length && !string.IsNullOrEmpty(_names[layer])
                            ? _names[layer]
                            : "layer_" + layer,
                        cellsGained = _gained[layer],
                        cellsLost = _lost[layer],
                        cellsIncreased = _increased[layer],
                        cellsDecreased = _decreased[layer],
                        weightGained = (float)_weightGained[layer],
                        weightLost = (float)_weightLost[layer],
                        maxWeightByte = _maxWeight[layer],
                    });
                }
                changes.Sort((a, b) => b.WeightMoved.CompareTo(a.WeightMoved));
                return changes;
            }
        }
    }
}
