// Tile-keyed store plus its deterministic binary save format (PLAN §8.1, §8.5).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Zombera.Building
{
    /// <summary>
    /// Per-tile structure records keyed by (X, Z). Serialization sorts tiles by (X, Z) so the same
    /// store always produces the same bytes regardless of insertion order; deserialization rejects
    /// unknown head or tile format versions with a clear error.
    /// </summary>
    public sealed class StructureTileStore
    {
        /// <summary>"ZBSt" — first four bytes of a store file.</summary>
        public const int StoreMagic = 0x5A425354;

        private const int MaxTilesPerStore = 100000;

        private readonly Dictionary<StructureTileKey, StructureTileRecord> _tiles =
            new Dictionary<StructureTileKey, StructureTileRecord>();

        public int Count => _tiles.Count;

        public void Add(StructureTileRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            var key = new StructureTileKey(record.TileX, record.TileZ);
            if (_tiles.ContainsKey(key))
            {
                throw new InvalidOperationException("Tile (" + record.TileX + ", " + record.TileZ + ") is already in the store.");
            }

            _tiles.Add(key, record);
        }

        public void AddOrReplace(StructureTileRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            _tiles[new StructureTileKey(record.TileX, record.TileZ)] = record;
        }

        public StructureTileRecord GetOrAdd(int tileX, int tileZ, int worldSeed)
        {
            var key = new StructureTileKey(tileX, tileZ);
            if (_tiles.TryGetValue(key, out var existing))
            {
                if (existing.WorldSeed != worldSeed)
                {
                    throw new InvalidOperationException(
                        "Tile (" + tileX + ", " + tileZ + ") belongs to world seed " + existing.WorldSeed +
                        ", not " + worldSeed + ".");
                }

                return existing;
            }

            var created = new StructureTileRecord(tileX, tileZ, worldSeed);
            _tiles.Add(key, created);
            return created;
        }

        public bool Remove(int tileX, int tileZ) => _tiles.Remove(new StructureTileKey(tileX, tileZ));

        public bool Remove(StructureTileKey key) => _tiles.Remove(key);

        public bool TryGet(int tileX, int tileZ, out StructureTileRecord record) =>
            _tiles.TryGetValue(new StructureTileKey(tileX, tileZ), out record);

        public bool TryGet(StructureTileKey key, out StructureTileRecord record) => _tiles.TryGetValue(key, out record);

        public bool Contains(int tileX, int tileZ) => _tiles.ContainsKey(new StructureTileKey(tileX, tileZ));

        public void Clear() => _tiles.Clear();

        /// <summary>Tile keys sorted by X then Z.</summary>
        public StructureTileKey[] GetKeys()
        {
            var keys = SortedKeys();
            return keys.ToArray();
        }

        /// <summary>Tile records sorted by X then Z (serialization order).</summary>
        public StructureTileRecord[] GetTiles()
        {
            var keys = SortedKeys();
            var tiles = new StructureTileRecord[keys.Count];
            for (var i = 0; i < keys.Count; i++)
            {
                tiles[i] = _tiles[keys[i]];
            }

            return tiles;
        }

        /// <summary>Serializes every tile into a fresh byte array.</summary>
        public byte[] Serialize()
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    var keys = SortedKeys();
                    writer.Write(StoreMagic);
                    writer.Write(StructureTileRecord.CurrentFormatVersion);
                    writer.Write(keys.Count);
                    for (var i = 0; i < keys.Count; i++)
                    {
                        StructureRecordCodec.WriteTile(writer, _tiles[keys[i]]);
                    }
                }

                return stream.ToArray();
            }
        }

        /// <summary>Reads a store written by <see cref="Serialize"/>; rejects unknown versions.</summary>
        public static StructureTileStore Deserialize(byte[] data) => DeserializeCore(data, null);

        /// <summary>Reads a store and rejects any tile whose world seed differs from the session seed.</summary>
        public static StructureTileStore Deserialize(byte[] data, int expectedWorldSeed) =>
            DeserializeCore(data, expectedWorldSeed);

        private static StructureTileStore DeserializeCore(byte[] data, int? expectedWorldSeed)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            try
            {
                return ReadStore(data, expectedWorldSeed);
            }
            catch (Exception exception) when (exception is EndOfStreamException or FormatException or InvalidOperationException)
            {
                // Truncated, bit-flipped or duplicate-tile payloads surface as the one corrupt-save type.
                throw new InvalidDataException("Structure tile store is corrupt: " + exception.Message, exception);
            }
        }

        private static StructureTileStore ReadStore(byte[] data, int? expectedWorldSeed)
        {
            using (var stream = new MemoryStream(data, false))
            {
                using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    ReadHeader(reader);
                    var store = new StructureTileStore();
                    var count = reader.ReadInt32();
                    if (count < 0 || count > MaxTilesPerStore)
                    {
                        throw new InvalidDataException("Structure tile count " + count + " is outside 0.." + MaxTilesPerStore + ".");
                    }

                    for (var i = 0; i < count; i++)
                    {
                        var tile = StructureRecordCodec.ReadTile(reader);
                        if (expectedWorldSeed.HasValue && tile.WorldSeed != expectedWorldSeed.Value)
                        {
                            throw new InvalidDataException(
                                "Tile (" + tile.TileX + ", " + tile.TileZ + ") has world seed " + tile.WorldSeed +
                                "; expected session seed " + expectedWorldSeed.Value + ".");
                        }

                        store.Add(tile);
                    }

                    if (stream.Position != stream.Length)
                    {
                        throw new InvalidDataException("Structure tile store has trailing bytes after the last tile.");
                    }

                    return store;
                }
            }
        }

        private static void ReadHeader(BinaryReader reader)
        {
            var magic = reader.ReadInt32();
            if (magic != StoreMagic)
            {
                throw new InvalidDataException("Not a Zombera structure tile store (bad magic).");
            }

            var version = reader.ReadInt32();
            if (version != StructureTileRecord.CurrentFormatVersion)
            {
                throw new InvalidDataException(
                    "Unsupported structure tile store format version " + version +
                    "; expected " + StructureTileRecord.CurrentFormatVersion + ".");
            }
        }

        private List<StructureTileKey> SortedKeys()
        {
            var keys = new List<StructureTileKey>(_tiles.Keys);
            keys.Sort(CompareKeys);
            return keys;
        }

        private static int CompareKeys(StructureTileKey a, StructureTileKey b)
        {
            var byX = a.X.CompareTo(b.X);
            return byX != 0 ? byX : a.Z.CompareTo(b.Z);
        }
    }
}
