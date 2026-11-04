// Unity shell for one 1 km terrain tile. World metres <-> TerrainData normalised
// heights (using the terrain transform Y and TerrainData.size.y), guarded Dirt
// alphamap paint, and one treeInstances read-filter-write per call.
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Landscaping
{
    public sealed class TerrainTileSurface : ITerrainTileSurface
    {
        public const int DefaultDirtLayer = 12;

        private const int MaxCachedScratchShapes = 8;

        private readonly Terrain _terrain;
        private readonly TerrainData _data;
        private readonly int _dirtLayer;
        private readonly Dictionary<int, float[,]> _writeScratch = new(MaxCachedScratchShapes);

        /// <summary>
        ///     When true the two halves of WriteHeightsDelayLod are timed separately. The probe turns this on
        ///     for its own surface so the report can split SetHeightsDelayLOD from the conversion; production
        ///     runs with it off, so the hot path pays no Stopwatch calls.
        /// </summary>
        public bool ProfileWrites;

        public float LastSetHeightsMs { get; private set; }

        public float LastConvertMs { get; private set; }

        public TerrainTileSurface(Terrain terrain, WorldSurfacePalette palette = null)
        {
            _terrain = terrain;
            _data = terrain != null ? terrain.terrainData : null;
            _dirtLayer = ResolveDirtLayer(palette);
        }

        public int Resolution => _data != null ? _data.heightmapResolution : 0;

        public bool CanPaintDirt
        {
            get
            {
                if (_data == null || _data.alphamapLayers <= 0)
                {
                    return false;
                }

                return _dirtLayer >= 0 && _dirtLayer < _data.alphamapLayers;
            }
        }

        public void ReadHeights(int x0, int z0, int width, int height, float[] metres)
        {
            if (_data == null || metres == null)
            {
                return;
            }

            float[,] normalized = _data.GetHeights(x0, z0, width, height);
            float baseY = _terrain.transform.position.y;
            float vertical = _data.size.y;
            for (int z = 0; z < height; z++)
            {
                int row = z * width;
                for (int x = 0; x < width; x++)
                {
                    metres[row + x] = baseY + normalized[z, x] * vertical;
                }
            }
        }

        public void WriteHeightsDelayLod(int x0, int z0, int width, int height, float[] metres)
        {
            if (_data == null || metres == null)
            {
                return;
            }

            float[,] scratch = GetWriteScratch(width, height);
            if (scratch == null)
            {
                return;
            }

            long start = ProfileWrites ? Stopwatch.GetTimestamp() : 0L;
            float baseY = _terrain.transform.position.y;
            float inverse = _data.size.y > 0.0001f ? 1f / _data.size.y : 1f;
            for (int z = 0; z < height; z++)
            {
                int row = z * width;
                for (int x = 0; x < width; x++)
                {
                    scratch[z, x] = (metres[row + x] - baseY) * inverse;
                }
            }

            long converted = ProfileWrites ? Stopwatch.GetTimestamp() : 0L;
            _data.SetHeightsDelayLOD(x0, z0, scratch);
            if (ProfileWrites)
            {
                LastConvertMs = ElapsedMs(start, converted);
                LastSetHeightsMs = ElapsedMs(converted, Stopwatch.GetTimestamp());
            }
        }

        /// <summary>
        ///     One normalized buffer per rect SHAPE, not per call: a dig alternates between a few cell sizes,
        ///     and re-allocating the scratch on every shape flip was pure garbage inside the measured commit.
        /// </summary>
        private float[,] GetWriteScratch(int width, int height)
        {
            int key = (height << 16) | (width & 0xFFFF);
            if (_writeScratch.TryGetValue(key, out float[,] scratch) && scratch != null &&
                scratch.GetLength(0) == height && scratch.GetLength(1) == width)
            {
                return scratch;
            }

            if (_writeScratch.Count >= MaxCachedScratchShapes)
            {
                _writeScratch.Clear();
            }

            scratch = new float[height, width];
            _writeScratch[key] = scratch;
            return scratch;
        }

        private static float ElapsedMs(long startTicks, long endTicks) =>
            (float)((endTicks - startTicks) * 1000.0 / Stopwatch.Frequency);

        public void SyncHeightmap()
        {
            _data?.SyncHeightmap();
        }

        public void PaintDirt(int x0, int z0, int width, int height)
        {
            if (!CanPaintDirt || width <= 0 || height <= 0)
            {
                return;
            }

            int alphaWidth = _data.alphamapWidth;
            int alphaHeight = _data.alphamapHeight;
            float scaleX = alphaWidth / (float)_data.heightmapResolution;
            float scaleZ = alphaHeight / (float)_data.heightmapResolution;
            int ax = Mathf.Clamp(Mathf.FloorToInt(x0 * scaleX), 0, alphaWidth - 1);
            int az = Mathf.Clamp(Mathf.FloorToInt(z0 * scaleZ), 0, alphaHeight - 1);
            int aw = Mathf.Clamp(Mathf.CeilToInt((x0 + width) * scaleX) - ax, 1, alphaWidth - ax);
            int ah = Mathf.Clamp(Mathf.CeilToInt((z0 + height) * scaleZ) - az, 1, alphaHeight - az);
            float[,,] alpha = _data.GetAlphamaps(ax, az, aw, ah);
            for (int z = 0; z < ah; z++)
            {
                for (int x = 0; x < aw; x++)
                {
                    for (int layer = 0; layer < _data.alphamapLayers; layer++)
                    {
                        alpha[z, x, layer] = layer == _dirtLayer ? 1f : 0f;
                    }
                }
            }

            _data.SetAlphamaps(ax, az, alpha);
        }

        public int RemoveTreesInside(WorldRectXZ rect)
        {
            if (_data == null)
            {
                return 0;
            }

            TreeInstance[] trees = _data.treeInstances;
            if (trees == null || trees.Length == 0)
            {
                return 0;
            }

            Vector3 origin = _terrain.transform.position;
            Vector3 size = _data.size;
            var kept = new List<TreeInstance>(trees.Length);
            int removed = 0;
            for (int i = 0; i < trees.Length; i++)
            {
                TreeInstance tree = trees[i];
                float worldX = origin.x + tree.position.x * size.x;
                float worldZ = origin.z + tree.position.z * size.z;
                if (rect.Contains(worldX, worldZ))
                {
                    removed++;
                }
                else
                {
                    kept.Add(tree);
                }
            }

            if (removed > 0)
            {
                _data.treeInstances = kept.ToArray();
            }

            return removed;
        }

        private static int ResolveDirtLayer(WorldSurfacePalette palette)
        {
            if (palette != null && palette.TryGetLayerIndex("Dirt", out int layer))
            {
                return layer;
            }

            return DefaultDirtLayer;
        }
    }
}
