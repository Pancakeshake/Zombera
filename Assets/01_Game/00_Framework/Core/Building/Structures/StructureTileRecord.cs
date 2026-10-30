// One persisted structure tile (PLAN §8.1): tile X/Z, world seed, format version and its lists.
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>
    /// Save payload for one streamed world tile. <see cref="FormatVersion"/> moves independently of
    /// the store header so a single tile can be rejected without discarding the whole file.
    /// </summary>
    public sealed class StructureTileRecord
    {
        /// <summary>Current tile payload version (PLAN §8.1: v1).</summary>
        public const int CurrentFormatVersion = 1;

        public int TileX { get; }

        public int TileZ { get; }

        public int WorldSeed { get; }

        public int FormatVersion { get; set; }

        public List<StructureRecord> Structures { get; }

        public List<FortificationRecord> Fortifications { get; }

        public StructureTileRecord(int tileX, int tileZ, int worldSeed)
            : this(tileX, tileZ, worldSeed, CurrentFormatVersion)
        {
        }

        public StructureTileRecord(int tileX, int tileZ, int worldSeed, int formatVersion)
        {
            TileX = tileX;
            TileZ = tileZ;
            WorldSeed = worldSeed;
            FormatVersion = formatVersion;
            Structures = new List<StructureRecord>();
            Fortifications = new List<FortificationRecord>();
        }

        public StructureTileRecord(
            int tileX,
            int tileZ,
            int worldSeed,
            int formatVersion,
            List<StructureRecord> structures,
            List<FortificationRecord> fortifications)
        {
            TileX = tileX;
            TileZ = tileZ;
            WorldSeed = worldSeed;
            FormatVersion = formatVersion;
            Structures = structures ?? new List<StructureRecord>();
            Fortifications = fortifications ?? new List<FortificationRecord>();
        }
    }

    /// <summary>Dictionary key for a tile: two ints, never a string.</summary>
    public readonly struct StructureTileKey : System.IEquatable<StructureTileKey>
    {
        public readonly int X;
        public readonly int Z;

        public StructureTileKey(int x, int z)
        {
            X = x;
            Z = z;
        }

        public bool Equals(StructureTileKey other) => X == other.X && Z == other.Z;

        public override bool Equals(object obj) => obj is StructureTileKey other && Equals(other);

        public override int GetHashCode() => unchecked((X * 397) ^ Z);

        public static bool operator ==(StructureTileKey a, StructureTileKey b) => a.Equals(b);

        public static bool operator !=(StructureTileKey a, StructureTileKey b) => !a.Equals(b);

        public override string ToString() =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0}, {1})", X, Z);
    }
}
