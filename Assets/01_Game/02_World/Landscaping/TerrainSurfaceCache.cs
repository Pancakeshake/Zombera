// Tile -> TerrainTileSurface cache owned by LandscapingRuntime. Terrains are
// pushed in by the world-tile event, never discovered with a per-frame scan.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Landscaping
{
    internal sealed class TerrainSurfaceCache : ITerrainSurfaceSource
    {
        private sealed class Entry
        {
            public int TileX;
            public int TileZ;
            public Terrain Terrain;
            public TerrainTileSurface Surface;
        }

        private readonly List<Entry> _entries = new(64);
        private readonly WorldSurfacePalette _palette;

        public TerrainSurfaceCache(WorldSurfacePalette palette)
        {
            _palette = palette;
        }

        public TerrainTileSurface Register(int tileX, int tileZ, Terrain terrain)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.TileX == tileX && entry.TileZ == tileZ && entry.Terrain == terrain)
                {
                    return entry.Surface;
                }
            }

            var surface = new TerrainTileSurface(terrain, _palette);
            _entries.Add(new Entry { TileX = tileX, TileZ = tileZ, Terrain = terrain, Surface = surface });
            return surface;
        }

        public void Remove(int tileX, int tileZ)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (_entries[i].TileX == tileX && _entries[i].TileZ == tileZ)
                {
                    _entries.RemoveAt(i);
                }
            }
        }

        public bool TryGet(int tileX, int tileZ, out ITerrainTileSurface surface)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.TileX == tileX && entry.TileZ == tileZ)
                {
                    surface = entry.Surface;
                    return true;
                }
            }

            surface = null;
            return false;
        }

        /// <summary>
        ///     Resolves the Terrain behind a tile, whether it arrived from a catalog event or from the
        ///     adopted-scene pass. This is what lets the runtime reapply a saved record in a world whose
        ///     catalog never reaches ContentReady.
        /// </summary>
        public bool TryGetTerrain(int tileX, int tileZ, out Terrain terrain)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.TileX == tileX && entry.TileZ == tileZ && entry.Terrain != null)
                {
                    terrain = entry.Terrain;
                    return true;
                }
            }

            terrain = null;
            return false;
        }

        /// <summary>Appends the coordinate of every cached terrain. Callers dedupe.</summary>
        public void CopyTiles(List<LandscapeTileKey> output)
        {
            if (output == null)
            {
                return;
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Terrain != null)
                {
                    output.Add(new LandscapeTileKey(entry.TileX, entry.TileZ));
                }
            }
        }
    }
}
