// Static hand-off between the save provider and the tile-stream host (PLAN §8.5 / §8.6).
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.Core;

namespace Zombera.World.Building
{
    /// <summary>
    ///     Parsed per-tile structure records for the tile-stream host. The provider only fills this
    ///     cache on load; it never instantiates pieces, because streaming decides when a tile is live
    ///     (PLAN §8.5).
    /// </summary>
    public static class PlayerStructureSaveCache
    {
        private static StructureTileStore _store = new();

        /// <summary>Number of tiles currently held.</summary>
        public static int TileCount => _store.Count;

        /// <summary>True when the loaded save (or its legacy migration) had player structures.</summary>
        public static bool HasTiles => _store.Count > 0;

        /// <summary>Replaces the cache contents. A null store clears it.</summary>
        public static void SetStore(StructureTileStore store)
        {
            _store = store ?? new StructureTileStore();
        }

        /// <summary>Reads one tile without removing it; safe to call again when a tile re-streams.</summary>
        public static bool TryGetTile(int tileX, int tileZ, out StructureTileRecord record)
        {
            return _store.TryGet(tileX, tileZ, out record);
        }

        /// <summary>
        ///     The tile record for this coordinate, created if the cache has none. The placement commit uses
        ///     this so a fresh piece is in the save/stream hand-off before the first job tick; without it the
        ///     provider's snapshot would never see a tile that only existed as a live marker.
        /// </summary>
        public static StructureTileRecord GetOrAddTile(int tileX, int tileZ)
        {
            return _store.GetOrAdd(tileX, tileZ, ResolveWorldSeed());
        }

        /// <summary>Largest structure id currently cached; 0 when empty. Id allocation starts above it.</summary>
        public static long MaxStructureId()
        {
            var max = 0L;
            var tiles = _store.GetTiles();
            for (var i = 0; i < tiles.Length; i++)
            {
                var structures = tiles[i].Structures;
                for (var j = 0; j < structures.Count; j++)
                {
                    var record = structures[j];
                    if (record != null && record.StructureId.Value > max) max = record.StructureId.Value;
                }
            }

            return max;
        }

        private static int ResolveWorldSeed()
        {
            if (ProceduralWorldSession.IsActive && ProceduralWorldSession.WorldSeed != 0)
            {
                return ProceduralWorldSession.WorldSeed;
            }

            return WorldSeedFallback.RegisteredSeed;
        }

        /// <summary>Clears and fills <paramref name="buffer" /> with one tile's structures.</summary>
        public static bool TryGetRecords(int tileX, int tileZ, List<StructureRecord> buffer)
        {
            if (buffer == null) return false;

            buffer.Clear();
            if (!_store.TryGet(tileX, tileZ, out var record) || record == null) return false;

            var structures = record.Structures;
            for (var i = 0; i < structures.Count; i++)
            {
                buffer.Add(structures[i]);
            }

            return true;
        }

        /// <summary>Copies every cached tile into <paramref name="buffer" /> (load/save-time only).</summary>
        public static void CopyTiles(List<StructureTileRecord> buffer)
        {
            if (buffer == null) return;

            buffer.Clear();
            var tiles = _store.GetTiles();
            for (var i = 0; i < tiles.Length; i++)
            {
                buffer.Add(tiles[i]);
            }
        }

        /// <summary>
        ///     An independent copy for the save provider to merge live tiles into, so a save never
        ///     mutates the records the host is streaming from.
        /// </summary>
        public static StructureTileStore CreateSnapshotStore()
        {
            if (_store.Count == 0) return new StructureTileStore();
            return StructureTileStore.Deserialize(_store.Serialize());
        }

        public static void Clear()
        {
            _store = new StructureTileStore();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForDomainReload()
        {
            Clear();
        }
    }
}
