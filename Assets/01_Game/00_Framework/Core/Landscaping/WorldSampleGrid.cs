// One world height lattice: world sample index <-> (tile, local). A shared tile edge
// belongs to BOTH tiles, so world index i is tile i/512 local i%512 and, when
// i%512 == 0 && i > 0, also tile i/512 - 1 local 512.
using System;

namespace Zombera.Landscaping
{
    public readonly struct TileLocalRect
    {
        public readonly int TileX;
        public readonly int TileZ;
        public readonly int LocalX;
        public readonly int LocalZ;
        public readonly int Width;
        public readonly int Height;

        public TileLocalRect(int tileX, int tileZ, int localX, int localZ, int width, int height)
        {
            TileX = tileX;
            TileZ = tileZ;
            LocalX = localX;
            LocalZ = localZ;
            Width = width;
            Height = height;
        }

        public int LocalEndX => LocalX + Width - 1;

        public int LocalEndZ => LocalZ + Height - 1;
    }

    /// <summary>Which tiles (and local rects) a world-index rect touches, without allocating.</summary>
    public readonly struct TileSpan
    {
        public readonly int WorldMinX;
        public readonly int WorldMinZ;
        public readonly int WorldWidth;
        public readonly int WorldHeight;
        public readonly int TileMinX;
        public readonly int TileMinZ;
        public readonly int TileCountX;
        public readonly int TileCountZ;

        internal TileSpan(int worldMinX, int worldMinZ, int worldWidth, int worldHeight,
                          int tileMinX, int tileMinZ, int tileCountX, int tileCountZ)
        {
            WorldMinX = worldMinX;
            WorldMinZ = worldMinZ;
            WorldWidth = worldWidth;
            WorldHeight = worldHeight;
            TileMinX = tileMinX;
            TileMinZ = tileMinZ;
            TileCountX = tileCountX;
            TileCountZ = tileCountZ;
        }

        public int Count => TileCountX * TileCountZ;

        public TileLocalRect this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                int tileX = TileMinX + index % TileCountX;
                int tileZ = TileMinZ + index / TileCountX;
                WorldSampleGrid.LocalRange(WorldMinX, WorldMinX + WorldWidth - 1, tileX, out int x0, out int x1);
                WorldSampleGrid.LocalRange(WorldMinZ, WorldMinZ + WorldHeight - 1, tileZ, out int z0, out int z1);
                return new TileLocalRect(tileX, tileZ, x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            }
        }

        public TileSpanEnumerator GetEnumerator()
        {
            return new TileSpanEnumerator(this);
        }

        public struct TileSpanEnumerator
        {
            private readonly TileSpan _span;
            private int _index;

            internal TileSpanEnumerator(TileSpan span)
            {
                _span = span;
                _index = -1;
            }

            public TileLocalRect Current => _span[_index];

            public bool MoveNext()
            {
                _index++;
                return _index < _span.Count;
            }
        }
    }

    public static class WorldSampleGrid
    {
        private const int Stride = LandscapeConstants.CellsPerTileEdge;

        /// <summary>Primary owner: tile = world / 512, local = world % 512.</summary>
        public static void WorldToTile(int worldIndex, out int tileIndex, out int localIndex)
        {
            tileIndex = FloorDiv(worldIndex, Stride);
            localIndex = worldIndex - tileIndex * Stride;
        }

        /// <summary>
        /// The second owner of a shared edge: world index k*512 (k &gt; 0) is also tile k-1 local 512.
        /// </summary>
        public static bool TryGetSecondaryOwner(int worldIndex, out int tileIndex, out int localIndex)
        {
            if (worldIndex > 0 && worldIndex % Stride == 0)
            {
                tileIndex = worldIndex / Stride - 1;
                localIndex = Stride;
                return true;
            }

            tileIndex = 0;
            localIndex = 0;
            return false;
        }

        /// <summary>How many tiles own this world sample (1 normally, 2 on a shared edge).</summary>
        public static int GetOwnerCount(int worldIndex)
        {
            return TryGetSecondaryOwner(worldIndex, out _, out _) ? 2 : 1;
        }

        public static TileSpan GetTileSpan(int worldMinX, int worldMinZ, int width, int height)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            int maxX = worldMinX + width - 1;
            int maxZ = worldMinZ + height - 1;
            int minTileX = FloorDiv(worldMinX, Stride);
            int minTileZ = FloorDiv(worldMinZ, Stride);
            if (worldMinX > 0 && worldMinX % Stride == 0)
            {
                minTileX--;
            }

            if (worldMinZ > 0 && worldMinZ % Stride == 0)
            {
                minTileZ--;
            }

            int maxTileX = FloorDiv(maxX, Stride);
            int maxTileZ = FloorDiv(maxZ, Stride);
            return new TileSpan(worldMinX, worldMinZ, width, height, minTileX, minTileZ,
                                maxTileX - minTileX + 1, maxTileZ - minTileZ + 1);
        }

        internal static void LocalRange(int worldMin, int worldMax, int tileIndex, out int localStart, out int localEnd)
        {
            int origin = tileIndex * Stride;
            int start = worldMin - origin;
            if (start < 0)
            {
                start = 0;
            }

            int end = worldMax - origin;
            if (end > Stride - 1)
            {
                end = Stride - 1;
            }

            int sharedEdge = origin + Stride;
            if (sharedEdge >= worldMin && sharedEdge <= worldMax)
            {
                end = Stride;
            }

            if (end < start && sharedEdge >= worldMin && sharedEdge <= worldMax)
            {
                start = Stride;
                end = Stride;
            }

            localStart = start;
            localEnd = end;
        }

        /// <summary>World metres -> the sample whose centre is at or before it (floor).</summary>
        public static int SampleFromMetres(float metres)
        {
            return (int)Math.Floor(metres / LandscapeConstants.SamplePitchDouble);
        }

        /// <summary>World metres -> the nearest lattice sample (away from zero at .5).</summary>
        public static int NearestSampleFromMetres(float metres)
        {
            return (int)Math.Round(metres / LandscapeConstants.SamplePitchDouble, MidpointRounding.AwayFromZero);
        }

        public static float MetresFromSample(int sampleIndex)
        {
            return (float)(sampleIndex * LandscapeConstants.SamplePitchDouble);
        }

        /// <summary>Ocean ring band of the 12x12 grid: 0 or 11 with (coreTiles 10, ring 1).</summary>
        public static bool IsOceanRing(int tileX, int tileZ, int coreTiles = 10, int ring = 1)
        {
            if (coreTiles <= 0 || ring <= 0)
            {
                return false;
            }

            return tileX < ring || tileZ < ring ||
                   tileX >= ring + coreTiles || tileZ >= ring + coreTiles;
        }

        private static int FloorDiv(int value, int divisor)
        {
            int quotient = value / divisor;
            if (value % divisor != 0 && (value < 0) != (divisor < 0))
            {
                quotient--;
            }

            return quotient;
        }
    }
}
