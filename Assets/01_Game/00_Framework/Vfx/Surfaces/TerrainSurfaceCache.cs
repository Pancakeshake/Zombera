using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Per-terrain half-resolution dominant-layer map, built lazily through 64×64 GetAlphamaps blocks.
    ///     The map is a byte[] and is queried without allocating.
    /// </summary>
    public sealed class TerrainSurfaceCache
    {
        private const int BlockSize = 64;
        private const int MaxTerrains = 64;

        private sealed class TerrainMap
        {
            public int Width;
            public int Height;
            public byte[] Kinds;
        }

        private readonly Dictionary<Terrain, TerrainMap> _maps = new Dictionary<Terrain, TerrainMap>();
        private readonly Terrain[] _purgeScratch = new Terrain[MaxTerrains];

        public SurfaceKind Sample(Terrain terrain, Vector3 worldPosition)
        {
            if (terrain == null) return SurfaceKind.Unknown;

            if (!_maps.TryGetValue(terrain, out var map))
            {
                map = Build(terrain);
                if (map == null) return SurfaceKind.Unknown;
                if (_maps.Count >= MaxTerrains) _maps.Clear();
                _maps.Add(terrain, map);
            }

            var data = terrain.terrainData;
            var origin = terrain.transform.position;
            var size = data.size;
            if (size.x <= 0f || size.z <= 0f) return SurfaceKind.Unknown;

            var nx = Mathf.Clamp01((worldPosition.x - origin.x) / size.x);
            var nz = Mathf.Clamp01((worldPosition.z - origin.z) / size.z);
            var x = (int)(nx * map.Width);
            var y = (int)(nz * map.Height);
            if (x >= map.Width) x = map.Width - 1;
            if (y >= map.Height) y = map.Height - 1;
            return (SurfaceKind)map.Kinds[y * map.Width + x];
        }

        public void Clear()
        {
            _maps.Clear();
        }

        /// <summary>Drops maps whose Terrain was destroyed by a tile unload. No allocation.</summary>
        public void PurgeDestroyed()
        {
            var count = 0;
            foreach (var terrain in _maps.Keys)
            {
                if (terrain != null || count >= _purgeScratch.Length) continue;
                _purgeScratch[count++] = terrain;
            }

            for (var i = 0; i < count; i++) _maps.Remove(_purgeScratch[i]);
        }

        private static TerrainMap Build(Terrain terrain)
        {
            var data = terrain.terrainData;
            if (data == null) return null;

            var alphaWidth = data.alphamapWidth;
            var alphaHeight = data.alphamapHeight;
            if (alphaWidth < 1 || alphaHeight < 1) return null;

            var map = new TerrainMap
            {
                Width = (alphaWidth + 1) / 2,
                Height = (alphaHeight + 1) / 2
            };
            map.Kinds = new byte[map.Width * map.Height];

            var layerKinds = new SurfaceKind[data.alphamapLayers];
            if (layerKinds.Length == 0) return null;
            var layers = data.terrainLayers;
            for (var i = 0; i < layerKinds.Length; i++)
            {
                layerKinds[i] = layers != null && i < layers.Length && layers[i] != null
                    ? VfxSurfaceRules.TerrainLayerToKind(layers[i].name)
                    : SurfaceKind.Unknown;
            }

            for (var y = 0; y < alphaHeight; y += BlockSize)
            {
                var height = Mathf.Min(BlockSize, alphaHeight - y);
                for (var x = 0; x < alphaWidth; x += BlockSize)
                {
                    var width = Mathf.Min(BlockSize, alphaWidth - x);
                    FillBlock(data, map, layerKinds, x, y, width, height);
                }
            }

            return map;
        }

        private static void FillBlock(
            TerrainData data,
            TerrainMap map,
            SurfaceKind[] layerKinds,
            int x,
            int y,
            int width,
            int height)
        {
            var alphas = data.GetAlphamaps(x, y, width, height);
            for (var z = 0; z < height; z++)
            {
                for (var xx = 0; xx < width; xx++)
                {
                    var dominant = DominantLayer(alphas, xx, z, layerKinds.Length);
                    var mapX = (x + xx) / 2;
                    var mapY = (y + z) / 2;
                    map.Kinds[mapY * map.Width + mapX] = (byte)layerKinds[dominant];
                }
            }
        }

        private static int DominantLayer(float[,,] alphas, int x, int y, int count)
        {
            var dominant = 0;
            var best = -1f;
            for (var layer = 0; layer < count; layer++)
            {
                var alpha = alphas[y, x, layer];
                if (alpha <= best) continue;
                best = alpha;
                dominant = layer;
            }

            return dominant;
        }
    }
}
