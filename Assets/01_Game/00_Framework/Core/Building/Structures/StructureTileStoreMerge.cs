// Save-time tile merge, Unity-free so it can be tested without a scene. The live save path builds a
// separate tile store from the live PlayerStructure markers; the job state (state/progress/consumed)
// only exists on the tile-cache snapshot, so the snapshot must be the store the merge reads from.
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>Lookup/merge helpers shared by the save provider and its offline tests.</summary>
    public static class StructureTileStoreMerge
    {
        /// <summary>Finds one record by structure id inside one tile of <paramref name="store"/>.</summary>
        public static StructureRecord FindRecord(
            StructureTileStore store,
            int tileX,
            int tileZ,
            long structureId)
        {
            if (store == null || structureId <= 0L || !store.TryGet(tileX, tileZ, out var tile) || tile == null)
            {
                return null;
            }

            var structures = tile.Structures;
            for (var i = 0; i < structures.Count; i++)
            {
                var candidate = structures[i];
                if (candidate != null && candidate.StructureId.Value == structureId)
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// Carries the cached job state from <paramref name="snapshot"/> onto <paramref name="live"/>
        /// and adds the live record to <paramref name="liveStore"/>. The snapshot must be passed
        /// separately from the live store: looking in the (new, empty) live store is the B3b bug.
        /// </summary>
        public static void AddLiveRecord(
            StructureTileStore snapshot,
            StructureTileStore liveStore,
            int tileX,
            int tileZ,
            int worldSeed,
            StructureRecord live)
        {
            var cached = FindRecord(snapshot, tileX, tileZ, live != null ? live.StructureId.Value : 0L);
            StructureRecordMerge.CarryJobState(cached, live);
            liveStore.GetOrAdd(tileX, tileZ, worldSeed).Structures.Add(live);
        }

        /// <summary>
        /// Replaces the snapshot tile's records with the live versions by StructureId. Cached records
        /// with no live marker survive: a piece whose prefab did not resolve is skipped by SpawnRecord,
        /// so replacing the whole tile would silently delete it.
        /// </summary>
        public static void MergeLiveStructures(StructureTileStore snapshot, StructureTileStore liveStore)
        {
            if (liveStore.Count == 0)
            {
                return;
            }

            var tiles = liveStore.GetTiles();
            for (var i = 0; i < tiles.Length; i++)
            {
                var liveTile = tiles[i];
                if (!snapshot.TryGet(liveTile.TileX, liveTile.TileZ, out var cachedTile) || cachedTile == null)
                {
                    liveTile.Structures.RemoveAll(record => record == null);
                    snapshot.AddOrReplace(liveTile);
                    continue;
                }

                MergeTileStructures(cachedTile.Structures, liveTile.Structures);
            }
        }

        private static void MergeTileStructures(
            List<StructureRecord> cached,
            List<StructureRecord> liveRecords)
        {
            for (var i = 0; i < liveRecords.Count; i++)
            {
                var live = liveRecords[i];
                if (live == null)
                {
                    continue;
                }

                var replaced = false;
                for (var j = 0; j < cached.Count; j++)
                {
                    if (cached[j] != null && cached[j].StructureId.Value == live.StructureId.Value)
                    {
                        cached[j] = live;
                        replaced = true;
                        break;
                    }
                }

                if (!replaced)
                {
                    cached.Add(live);
                }
            }
        }
    }
}
