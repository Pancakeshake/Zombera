// Scope: one lazily built TreeGrid per terrain, from terrainData.treeInstances, pruned when a terrain dies.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Riding;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Terrain trees have no colliders, so trunks are indexed by XZ and queried directly. A terrain is
    ///     built once, on the first horse query that reaches it, and forgotten when it is destroyed or disabled.
    ///     Only the first build for a terrain allocates; queries and <see cref="Prune" /> reuse their buffers.
    /// </summary>
    public sealed class TerrainTreeIndex
    {
        /// <summary>Trunk radius the horse treats as solid.</summary>
        public const float TrunkRadiusMeters = 0.6f;

        private const float CellSizeMeters = 8f;

        private static TerrainTreeIndex _shared = new TerrainTreeIndex();

        private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>(8);
        private readonly List<int> _stale = new List<int>(8);

        /// <summary>One index for every horse, so a second horse reuses the grids instead of rebuilding them.</summary>
        public static TerrainTreeIndex Shared => _shared;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetShared()
        {
            _shared = new TerrainTreeIndex();
        }

        /// <summary>True when a trunk lies within <see cref="TrunkRadiusMeters" /> of the XZ point.</summary>
        public bool AnyWithin(Terrain terrain, float x, float z)
        {
            return AnyWithin(terrain, x, z, TrunkRadiusMeters);
        }

        /// <summary>True when a trunk lies within <paramref name="radius" /> of the XZ point.</summary>
        public bool AnyWithin(Terrain terrain, float x, float z, float radius)
        {
            if (!TryGetGrid(terrain, out var grid)) return false;
            if (radius <= 0f) return false;

            return grid.AnyWithin(x, z, radius);
        }

        /// <summary>Drops grids for destroyed or disabled terrains; safe to call on the terrain sample tick.</summary>
        public void Prune()
        {
            if (_entries.Count == 0) return;

            _stale.Clear();
            foreach (var pair in _entries)
            {
                var terrain = pair.Value.Terrain;
                if (terrain == null || terrain.terrainData == null || !terrain.isActiveAndEnabled)
                {
                    _stale.Add(pair.Key);
                }
            }

            for (var i = 0; i < _stale.Count; i++) _entries.Remove(_stale[i]);
        }

        private bool TryGetGrid(Terrain terrain, out TreeGrid grid)
        {
            grid = null;
            if (terrain == null || terrain.terrainData == null || !terrain.isActiveAndEnabled) return false;

            var id = terrain.GetInstanceID();
            if (_entries.TryGetValue(id, out var entry))
            {
                if (ReferenceEquals(entry.Terrain, terrain))
                {
                    grid = entry.Grid;
                    return true;
                }

                _entries.Remove(id);
            }

            grid = Build(terrain);
            _entries[id] = new Entry { Terrain = terrain, Grid = grid };
            return true;
        }

        private static TreeGrid Build(Terrain terrain)
        {
            var data = terrain.terrainData;
            var trees = data.treeInstances;
            var count = trees.Length;
            var xs = new float[count];
            var zs = new float[count];
            var origin = terrain.GetPosition();
            var size = data.size;

            for (var i = 0; i < count; i++)
            {
                var position = trees[i].position;
                xs[i] = origin.x + (position.x * size.x);
                zs[i] = origin.z + (position.z * size.z);
            }

            var grid = new TreeGrid();
            grid.Build(xs, zs, count, CellSizeMeters);
            return grid;
        }

        private struct Entry
        {
            public Terrain Terrain;
            public TreeGrid Grid;
        }
    }
}
