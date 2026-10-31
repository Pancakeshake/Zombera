// Deterministic stray-horse candidates for a world tile: count and positions from the seed and tile coordinate.
using System;

namespace Zombera.Riding
{
    /// <summary>One candidate spawn point in a tile, written by <see cref="StraySpawnRules.GetCandidates" />.</summary>
    public readonly struct StrayCandidate
    {
        public StrayCandidate(int index, float x, float z)
        {
            Index = index;
            X = x;
            Z = z;
        }

        /// <summary>Stable per-tile index used in the horse id.</summary>
        public int Index { get; }

        public float X { get; }
        public float Z { get; }
    }

    /// <summary>
    ///     Pure stray density rules. Every answer comes from a hash of (world seed, tile X, tile Z), so the
    ///     same tile always yields the same count and positions regardless of tile load order. No allocation.
    /// </summary>
    public static class StraySpawnRules
    {
        /// <summary>Most strays one eligible tile can request.</summary>
        public const int MaxPerTile = 2;

        /// <summary>
        ///     One in this many tiles spawns a group. A group is two horses one time in
        ///     <see cref="GroupOfTwoOneIn" />, which averages one horse per 40 eligible tiles.
        /// </summary>
        public const int SpawnOneInTiles = 48;

        /// <summary>One group in five is a pair; the other four are a single horse.</summary>
        public const int GroupOfTwoOneIn = 5;

        /// <summary>Inset from the tile edge so a candidate is never exactly on a seam.</summary>
        public const float EdgeMarginMeters = 6f;

        private const int SaltSpawn = 0x2A17;
        private const int SaltGroup = 0x51C3;
        private const int SaltPositionX = 0x7311;
        private const int SaltPositionZ = 0x1B4D;
        private const uint FnvOffset = 2166136261u;
        private const uint FnvPrime = 16777619u;
        private const float UnitScale = 1f / 16777216f;

        /// <summary>How many strays this tile requests: 0, 1 or 2, always the same for the same inputs.</summary>
        public static int CountForTile(int worldSeed, int tileX, int tileZ)
        {
            var spawnRoll = Roll01(worldSeed, tileX, tileZ, SaltSpawn);
            if (spawnRoll >= 1f / SpawnOneInTiles) return 0;

            return Roll01(worldSeed, tileX, tileZ, SaltGroup) < 1f / GroupOfTwoOneIn ? 2 : 1;
        }

        /// <summary>
        ///     Fills <paramref name="buffer" /> with the tile's candidate positions and returns how many were
        ///     written. The count is <see cref="CountForTile" /> clamped to the buffer length. A missing or empty
        ///     buffer writes nothing and returns zero.
        /// </summary>
        public static int GetCandidates(
            int worldSeed,
            int tileX,
            int tileZ,
            float tileOriginX,
            float tileOriginZ,
            float tileSizeMeters,
            StrayCandidate[] buffer)
        {
            if (buffer == null || buffer.Length == 0) return 0;

            var count = CountForTile(worldSeed, tileX, tileZ);
            if (count > buffer.Length) count = buffer.Length;
            if (count == 0) return 0;

            var size = tileSizeMeters > 0f ? tileSizeMeters : 0f;
            var margin = Math.Min(EdgeMarginMeters, size * 0.25f);
            var usable = Math.Max(0f, size - (margin * 2f));

            for (var i = 0; i < count; i++)
            {
                var u = Roll01(worldSeed, tileX, tileZ, SaltPositionX + (i * 2));
                var v = Roll01(worldSeed, tileX, tileZ, SaltPositionZ + (i * 2));
                buffer[i] = new StrayCandidate(
                    i,
                    tileOriginX + margin + (u * usable),
                    tileOriginZ + margin + (v * usable));
            }

            return count;
        }

        /// <summary>Stable id for one candidate: <c>horse-stray-&lt;tileX&gt;-&lt;tileZ&gt;-&lt;index&gt;</c>.</summary>
        public static string BuildId(int tileX, int tileZ, int index)
        {
            return "horse-stray-" + tileX.ToString(System.Globalization.CultureInfo.InvariantCulture)
                   + "-" + tileZ.ToString(System.Globalization.CultureInfo.InvariantCulture)
                   + "-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static float Roll01(int worldSeed, int tileX, int tileZ, int salt)
        {
            var hash = Hash(worldSeed, tileX, tileZ, salt);
            return (hash & 0xFFFFFFu) * UnitScale;
        }

        private static uint Hash(int worldSeed, int tileX, int tileZ, int salt)
        {
            unchecked
            {
                var hash = FnvOffset;
                hash = (hash ^ (uint)worldSeed) * FnvPrime;
                hash = (hash ^ (uint)tileX) * FnvPrime;
                hash = (hash ^ (uint)tileZ) * FnvPrime;
                hash = (hash ^ (uint)salt) * FnvPrime;
                hash ^= hash >> 13;
                hash *= 0x5BD1E995u;
                hash ^= hash >> 15;
                return hash;
            }
        }
    }
}
