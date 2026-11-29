// Per-tile delta records + reapply state machine. A record is applied exactly
// once per tile activation; re-activation of an already-applied tile writes
// nothing; a fingerprint mismatch keeps the record but never applies or blocks.
using System;
using System.Collections.Generic;

namespace Zombera.Landscaping
{
    public sealed class LandscapeTileRegistry
    {
        private sealed class Entry
        {
            public int TileX;
            public int TileZ;
            public TileDeltaStore Store;
            public string Fingerprint;
            public LandscapeTileContentState State;
            public ITerrainTileSurface Surface;
        }

        private readonly ITerrainSurfaceSource _source;
        private readonly List<Entry> _entries = new();
        private readonly int _worldSeed;

        public LandscapeTileRegistry(ITerrainSurfaceSource source, int worldSeed)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _worldSeed = worldSeed;
        }

        public int WorldSeed => _worldSeed;

        /// <summary>
        ///     Tiles whose saved deltas were kept but NOT applied because the regenerated terrain's fingerprint
        ///     changed. This is the one read-only query the save UI needs for its "terrain reset" note (D6).
        /// </summary>
        public int TerrainResetTileCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].State == LandscapeTileContentState.FingerprintMismatch)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public int RecordCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Store != null && _entries[i].Store.DirtyChunkCount > 0)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public TileDeltaStore GetStore(int tileX, int tileZ)
        {
            Entry entry = Find(tileX, tileZ);
            return entry?.Store;
        }

        public TileDeltaStore GetOrCreateStore(int tileX, int tileZ)
        {
            Entry entry = GetOrCreate(tileX, tileZ);
            return entry.Store;
        }

        public LandscapeTileContentState GetState(int tileX, int tileZ)
        {
            Entry entry = Find(tileX, tileZ);
            return entry?.State ?? LandscapeTileContentState.NoRecord;
        }

        public bool IsFingerprintMismatch(int tileX, int tileZ)
        {
            Entry entry = Find(tileX, tileZ);
            return entry != null && entry.State == LandscapeTileContentState.FingerprintMismatch;
        }

        /// <summary>
        ///     True when the tile holds saved deltas that have not been written back yet. This is the one
        ///     question the adopted-terrain reapply plan asks per record.
        /// </summary>
        public bool NeedsReapply(int tileX, int tileZ)
        {
            Entry entry = Find(tileX, tileZ);
            return entry != null &&
                   entry.State == LandscapeTileContentState.PendingReapply &&
                   entry.Store != null &&
                   entry.Store.DirtyChunkCount > 0;
        }

        public void RecordCommit(int tileX, int tileZ, int localX, int localZ, int width, int height,
                                 float[] deltaMetres)
        {
            Entry entry = GetOrCreate(tileX, tileZ);
            entry.Store.AddDelta(localX, localZ, width, height, deltaMetres);
            entry.State = LandscapeTileContentState.Applied;
            if (entry.Surface == null)
            {
                _source.TryGet(tileX, tileZ, out entry.Surface);
            }
        }

        public void OnBeforeTileReset(int tileX, int tileZ)
        {
            Entry entry = Find(tileX, tileZ);
            if (entry == null)
            {
                return;
            }

            entry.Surface = null;
            entry.State = entry.Store != null && entry.Store.DirtyChunkCount > 0
                ? LandscapeTileContentState.PendingReapply
                : LandscapeTileContentState.NoRecord;
        }

        public void OnTileApplied(int tileX, int tileZ, string fingerprint, ITerrainTileSurface surface)
        {
            if (surface == null)
            {
                throw new ArgumentNullException(nameof(surface));
            }

            Entry entry = GetOrCreate(tileX, tileZ);
            entry.Surface = surface;
            entry.Fingerprint = fingerprint;
            if (!string.IsNullOrEmpty(fingerprint) && string.IsNullOrEmpty(entry.Store.TerrainFingerprint))
            {
                entry.Store.SetTerrainFingerprint(fingerprint);
            }

            if (HasMismatch(entry, fingerprint))
            {
                entry.State = LandscapeTileContentState.FingerprintMismatch;
                return;
            }

            if (entry.State == LandscapeTileContentState.Applied)
            {
                return;
            }

            if (entry.Store.DirtyChunkCount == 0)
            {
                entry.State = LandscapeTileContentState.Applied;
                return;
            }

            Reapply(entry, surface);
        }

        public bool IsTileContentFinal(int tileX, int tileZ)
        {
            Entry entry = Find(tileX, tileZ);
            if (entry == null || entry.State == LandscapeTileContentState.FingerprintMismatch)
            {
                return true;
            }

            // A tile holding saved deltas is final only once those deltas are ON the terrain - whichever
            // trigger applied them (TileAppliedForGameplay in a catalog session, the adopted reapply pass
            // in a loaded world, where the first never fires).
            if (entry.Store == null || entry.Store.DirtyChunkCount == 0)
            {
                return true;
            }

            return entry.State == LandscapeTileContentState.Applied;
        }

        public void CopyDirtyRegions(int tileX, int tileZ, List<WorldAabb> output)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            Entry entry = Find(tileX, tileZ);
            if (entry == null || entry.Store == null)
            {
                return;
            }

            ITerrainTileSurface surface = entry.Surface;
            if (surface == null)
            {
                _source.TryGet(tileX, tileZ, out surface);
            }

            if (surface == null)
            {
                return;
            }

            int chunks = entry.Store.DirtyChunkCount;
            for (int i = 0; i < chunks; i++)
            {
                if (!entry.Store.TryGetDirtyChunk(i, out int localX, out int localZ, out int width,
                                                 out int height))
                {
                    continue;
                }

                output.Add(BuildChunkBounds(tileX, tileZ, localX, localZ, width, height, surface));
            }
        }

        public void CopyRecords(List<LandscapeTileRecord> output)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Store == null || entry.Store.DirtyChunkCount == 0)
                {
                    continue;
                }

                output.Add(new LandscapeTileRecord
                {
                    tileX = entry.TileX,
                    tileZ = entry.TileZ,
                    seed = entry.Store.WorldSeed,
                    format = entry.Store.FormatVersion,
                    fingerprint = entry.Store.TerrainFingerprint,
                    payload = entry.Store.Encode(),
                });
            }
        }

        /// <summary>
        ///     Appends the coordinate of every tile that still holds dirty deltas. The reapply plan reads
        ///     this instead of encoding a record per tile, and allocates only the list it is handed.
        /// </summary>
        public void CopyRecordTiles(List<LandscapeTileKey> output)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Store == null || entry.Store.DirtyChunkCount == 0)
                {
                    continue;
                }

                output.Add(new LandscapeTileKey(entry.TileX, entry.TileZ));
            }
        }

        public void LoadRecord(LandscapeTileRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            Adopt(record, Decode(record));
        }

        // A corrupt payload returns false and adds no entry, so one bad tile cannot abort a whole restore.
        public bool TryLoadRecord(LandscapeTileRecord record, out string error)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            TileDeltaStore store;
            try
            {
                store = Decode(record);
            }
            catch (FormatException ex)
            {
                error = ex.Message;
                return false;
            }

            Adopt(record, store);
            error = null;
            return true;
        }

        private static TileDeltaStore Decode(LandscapeTileRecord record)
        {
            return TileDeltaStore.Decode(record.payload, record.tileX, record.tileZ, record.seed,
                                         record.fingerprint);
        }

        private void Adopt(LandscapeTileRecord record, TileDeltaStore store)
        {
            Entry entry = GetOrCreate(record.tileX, record.tileZ);
            entry.Store = store;
            entry.Fingerprint = record.fingerprint;
            entry.State = entry.Store.DirtyChunkCount > 0
                ? LandscapeTileContentState.PendingReapply
                : LandscapeTileContentState.Applied;
        }

        public void Clear()
        {
            _entries.Clear();
        }

        private void Reapply(Entry entry, ITerrainTileSurface surface)
        {
            int chunks = entry.Store.DirtyChunkCount;
            for (int i = 0; i < chunks; i++)
            {
                if (!entry.Store.TryGetDirtyChunk(i, out int localX, out int localZ, out int width,
                                                 out int height))
                {
                    continue;
                }

                var buffer = new float[width * height];
                surface.ReadHeights(localX, localZ, width, height, buffer);
                for (int z = 0; z < height; z++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int index = z * width + x;
                        buffer[index] += entry.Store.GetDelta(localX + x, localZ + z);
                    }
                }

                surface.WriteHeightsDelayLod(localX, localZ, width, height, buffer);
                if (surface.CanPaintDirt)
                {
                    surface.PaintDirt(localX, localZ, width, height);
                }
            }

            surface.SyncHeightmap();
            entry.State = LandscapeTileContentState.Applied;
        }

        private static bool HasMismatch(Entry entry, string fingerprint)
        {
            if (string.IsNullOrEmpty(fingerprint) || string.IsNullOrEmpty(entry.Store.TerrainFingerprint))
            {
                return false;
            }

            return !string.Equals(fingerprint, entry.Store.TerrainFingerprint, StringComparison.Ordinal);
        }

        private static WorldAabb BuildChunkBounds(int tileX, int tileZ, int localX, int localZ, int width,
                                                  int height, ITerrainTileSurface surface)
        {
            var buffer = new float[width * height];
            surface.ReadHeights(localX, localZ, width, height, buffer);
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i] < minY)
                {
                    minY = buffer[i];
                }

                if (buffer[i] > maxY)
                {
                    maxY = buffer[i];
                }
            }

            int worldX = tileX * LandscapeConstants.CellsPerTileEdge + localX;
            int worldZ = tileZ * LandscapeConstants.CellsPerTileEdge + localZ;
            float minWorldX = WorldSampleGrid.MetresFromSample(worldX);
            float minWorldZ = WorldSampleGrid.MetresFromSample(worldZ);
            float maxWorldX = Math.Min(WorldSampleGrid.MetresFromSample(worldX + width),
                                       (tileX + 1) * LandscapeConstants.TileSizeMeters);
            float maxWorldZ = Math.Min(WorldSampleGrid.MetresFromSample(worldZ + height),
                                       (tileZ + 1) * LandscapeConstants.TileSizeMeters);
            if (maxWorldX <= minWorldX)
            {
                maxWorldX = minWorldX + LandscapeConstants.SamplePitch;
            }

            if (maxWorldZ <= minWorldZ)
            {
                maxWorldZ = minWorldZ + LandscapeConstants.SamplePitch;
            }

            return new WorldAabb(minWorldX, minY - 1f, minWorldZ, maxWorldX, maxY + 1f, maxWorldZ);
        }

        private Entry GetOrCreate(int tileX, int tileZ)
        {
            Entry entry = Find(tileX, tileZ);
            if (entry != null)
            {
                return entry;
            }

            entry = new Entry
            {
                TileX = tileX,
                TileZ = tileZ,
                Store = new TileDeltaStore(tileX, tileZ, _worldSeed, null),
                State = LandscapeTileContentState.NoRecord,
            };
            _entries.Add(entry);
            return entry;
        }

        private Entry Find(int tileX, int tileZ)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.TileX == tileX && entry.TileZ == tileZ)
                {
                    return entry;
                }
            }

            return null;
        }
    }
}
