// TerrainSnapshotPacking.cs
// Converts Unity TerrainData alphamaps/heightmaps into compact byte buffers and back.
// Alphamap layout: index = (z * width + x) * layerCount + layer, quantised to 1/255 (Unity's own control-texture precision).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor.TerrainSnapshot
{
    internal static class TerrainSnapshotPacking
    {
        internal static int AlphaEntryCount(int width, int height, int layers) => width * height * layers;

        internal static int AlphaOffset(int x, int z, int width, int layers) => (z * width + x) * layers;

        internal static float[,] UnpackHeightmap(byte[] packed, int resolution)
        {
            var heights = new float[resolution, resolution];
            Buffer.BlockCopy(packed, 0, heights, 0, packed.Length);
            return heights;
        }

        /// <summary>Quantises a terrain alphamap and accumulates per-layer paint statistics in one pass.</summary>
        internal static byte[] PackAlphamap(
            TerrainData data,
            out int width,
            out int height,
            out int layers,
            out List<TerrainLayerStat> stats)
        {
            width = data.alphamapWidth;
            height = data.alphamapHeight;
            layers = data.alphamapLayers;

            var map = data.GetAlphamaps(0, 0, width, height);
            var packed = new byte[AlphaEntryCount(width, height, layers)];
            var accumulator = new LayerAccumulator(layers, data.terrainLayers);

            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                    accumulator.AddCell(map, x, z, width, height, packed, AlphaOffset(x, z, width, layers));
            }

            stats = accumulator.BuildStats();
            return packed;
        }

        /// <summary>Packs the normalised heightmap as raw little-endian float32, row-major (z, x).</summary>
        internal static byte[] PackHeightmap(TerrainData data, out int resolution)
        {
            resolution = data.heightmapResolution;
            var heights = data.GetHeights(0, 0, resolution, resolution);
            var packed = new byte[heights.Length * sizeof(float)];
            Buffer.BlockCopy(heights, 0, packed, 0, packed.Length);
            return packed;
        }

        /// <summary>Expands a packed alphamap back into the float[,,] layout SetAlphamaps expects.</summary>
        internal static float[,,] UnpackAlphamap(byte[] packed, int width, int height, int layers)
        {
            var map = new float[height, width, layers];
            var index = 0;
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    for (var layer = 0; layer < layers; layer++)
                        map[z, x, layer] = packed[index++] / 255f;
                }
            }
            return map;
        }

        internal static byte ToByte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value * 255f), 0, 255);

        private sealed class LayerAccumulator
        {
            private readonly int _layers;
            private readonly TerrainLayer[] _terrainLayers;
            private readonly int[] _painted;
            private readonly int[] _maxWeight;
            private readonly double[] _sumU;
            private readonly double[] _sumV;

            internal LayerAccumulator(int layers, TerrainLayer[] terrainLayers)
            {
                _layers = layers;
                _terrainLayers = terrainLayers;
                _painted = new int[layers];
                _maxWeight = new int[layers];
                _sumU = new double[layers];
                _sumV = new double[layers];
            }

            internal void AddCell(float[,,] map, int x, int z, int width, int height, byte[] packed, int offset)
            {
                var u = (x + 0.5f) / width;
                var v = (z + 0.5f) / height;
                for (var layer = 0; layer < _layers; layer++)
                {
                    var value = ToByte(map[z, x, layer]);
                    packed[offset + layer] = value;
                    if (value == 0)
                        continue;

                    _painted[layer]++;
                    if (value > _maxWeight[layer])
                        _maxWeight[layer] = value;
                    _sumU[layer] += u;
                    _sumV[layer] += v;
                }
            }

            internal List<TerrainLayerStat> BuildStats()
            {
                var stats = new List<TerrainLayerStat>(_layers);
                for (var layer = 0; layer < _layers; layer++)
                {
                    var painted = _painted[layer];
                    stats.Add(new TerrainLayerStat
                    {
                        index = layer,
                        name = ResolveLayerName(layer),
                        paintedCells = painted,
                        maxWeightByte = _maxWeight[layer],
                        centroidU = painted > 0 ? (float)(_sumU[layer] / painted) : 0f,
                        centroidV = painted > 0 ? (float)(_sumV[layer] / painted) : 0f,
                    });
                }
                return stats;
            }

            private string ResolveLayerName(int layer)
            {
                if (_terrainLayers == null || layer >= _terrainLayers.Length || _terrainLayers[layer] == null)
                    return "layer_" + layer;
                return _terrainLayers[layer].name;
            }
        }
    }
}
