using System;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>Exclusive surface kind of one street-placement cell (stored in bits 0-2).</summary>
    public enum StreetCellKind : byte
    {
        Unset = 0,
        Carriageway = 1,
        Kerb = 2,
        Sidewalk = 3,
        Driveway = 4,
        Lot = 5,
        Building = 6,
        Park = 7
    }

    /// <summary>
    ///     Bit set over <see cref="StreetCellKind" />, so a query can accept several kinds.
    ///     The bit index is the enum value; bit 0 (Unset) is deliberately unused.
    /// </summary>
    [Flags]
    public enum StreetLayer : ushort
    {
        None = 0,
        Carriageway = 1 << (int)StreetCellKind.Carriageway,
        Kerb = 1 << (int)StreetCellKind.Kerb,
        Sidewalk = 1 << (int)StreetCellKind.Sidewalk,
        Driveway = 1 << (int)StreetCellKind.Driveway,
        Lot = 1 << (int)StreetCellKind.Lot,
        Building = 1 << (int)StreetCellKind.Building,
        Park = 1 << (int)StreetCellKind.Park,
        All = Carriageway | Kerb | Sidewalk | Driveway | Lot | Building | Park
    }

    /// <summary>
    ///     Non-exclusive overlay bits stored above the three kind bits. Item placement stamps
    ///     <see cref="OccupiedGround" />; the map builder stamps the rest.
    /// </summary>
    [Flags]
    public enum StreetGridFlags : ushort
    {
        None = 0,
        Junction = 1 << 0,
        DoorPath = 1 << 1,
        Fence = 1 << 2,
        OccupiedGround = 1 << 3,
        /// <summary>
        ///     A building footprint, kept as a flag as well as the exclusive BUILDING kind: a
        ///     driveway stamp may overwrite the kind, but a tree trunk must still see the wall.
        /// </summary>
        BuildingFootprint = 1 << 5
    }

    /// <summary>
    ///     Layered 2-D placement map for street items, rasterised once per city hub. One 16-bit
    ///     word per cell: exclusive kind in bits 0-2, overlay flags above it. Storage is chunk
    ///     sparse (32 m chunks of 64x64 cells) so an empty block costs one null array entry.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY a separate type instead of the population system's <c>DensityField</c>: that field is a
    ///         single 50 m density float, lives in <c>Zombera.World</c> (which this assembly references,
    ///         not the reverse), and is built at play bootstrap. Same PATTERN - flat cells, index
    ///         arithmetic, allocation-free range queries - not the same type.
    ///     </para>
    ///     <para>
    ///         CONSERVATIVE RASTER. A cell is marked when the source geometry touches any part of it,
    ///         tested by widening the geometry by half a cell diagonal (0.354 m at 0.5 m cells). A query
    ///         also samples every cell the item's disc can touch, so a rejected cell can never be a false
    ///         negative. The cost is up to half a cell of extra clearance, never a missed road.
    ///     </para>
    ///     <para>
    ///         OCCUPANCY is written back by each placer at the item's radius. Two overlapping items share
    ///         a cell, so the second one's <see cref="Fits" /> fails - item-item overlap is impossible by
    ///         construction, with no per-item distance scan.
    ///     </para>
    /// </remarks>
    public sealed partial class StreetPlacementGrid
    {
        public const float DefaultCellSizeMeters = 0.5f;

        /// <summary>Cells per chunk edge; 64 x 64 x 2 B = 8 KB per touched 32 m chunk.</summary>
        public const int ChunkCells = 64;

        private const int KindBits = 3;
        private const int KindMask = (1 << KindBits) - 1;
        private const int FlagShift = KindBits;

        /// <summary>Defined logical flag bits (bit 4 is retired with the deleted canopy layer).</summary>
        private const int FlagMask = (int)(StreetGridFlags.Junction | StreetGridFlags.DoorPath |
                                           StreetGridFlags.Fence | StreetGridFlags.OccupiedGround |
                                           StreetGridFlags.BuildingFootprint);

        /// <summary>
        ///     Second, EXACT surface kind at the cell centre stored in spare bits 12-14. The
        ///     conservative kind in bits 0-2 widens every band by half a cell diagonal so a query
        ///     can never miss road geometry; that makes the outer ~0.35 m of the footpath report
        ///     as Kerb, which is right for a road-clearance test and wrong for a prop whose foot
        ///     is known to stand 1.5 m inside the footpath. Junction signals and signs use this
        ///     centre kind, lamps and clearance tests keep the conservative one.
        /// </summary>
        private const int CentreKindShift = 12;
        private const int CentreKindMask = 7;

        private readonly float _cellSize;
        private readonly float _originX;
        private readonly float _originZ;
        private readonly int _cellsX;
        private readonly int _cellsZ;
        private readonly int _chunksX;
        private readonly int _chunksZ;
        private readonly ushort[][] _chunks;
        private readonly Rect _boundsXZ;
        private int _touchedCells;
        private int _allocatedChunks;

        public StreetPlacementGrid(Rect boundsXZ, float cellSizeMeters = DefaultCellSizeMeters,
            float paddingMeters = 4f)
        {
            if (cellSizeMeters <= 0f)
                throw new ArgumentOutOfRangeException(nameof(cellSizeMeters));
            if (boundsXZ.width <= 0f || boundsXZ.height <= 0f)
                throw new ArgumentException("Placement grid needs a positive bounds rect.", nameof(boundsXZ));

            _cellSize = cellSizeMeters;
            _originX = boundsXZ.xMin - Mathf.Max(0f, paddingMeters);
            _originZ = boundsXZ.yMin - Mathf.Max(0f, paddingMeters);
            var width = boundsXZ.width + 2f * Mathf.Max(0f, paddingMeters);
            var depth = boundsXZ.height + 2f * Mathf.Max(0f, paddingMeters);
            _cellsX = Mathf.Max(1, Mathf.CeilToInt(width / _cellSize));
            _cellsZ = Mathf.Max(1, Mathf.CeilToInt(depth / _cellSize));
            _chunksX = (_cellsX + ChunkCells - 1) / ChunkCells;
            _chunksZ = (_cellsZ + ChunkCells - 1) / ChunkCells;
            _chunks = new ushort[_chunksX * _chunksZ][];
            _boundsXZ = new Rect(_originX, _originZ, _cellsX * _cellSize, _cellsZ * _cellSize);
        }

        public float CellSizeMeters => _cellSize;
        public float HalfCellDiagonalMeters => 0.5f * Mathf.Sqrt(2f) * _cellSize;
        public int CellsX => _cellsX;
        public int CellsZ => _cellsZ;
        public Rect BoundsXZ => _boundsXZ;
        public Vector2 OriginXZ => new(_originX, _originZ);
        public int TouchedCells => _touchedCells;
        public int AllocatedChunks => _allocatedChunks;

        /// <summary>Retained bytes: chunk table + every allocated 8 KB chunk. Empty chunks cost only a null slot.</summary>
        public long AllocatedBytes => (long)_chunks.Length * IntPtr.Size + (long)_allocatedChunks * ChunkCells * ChunkCells * sizeof(ushort);

        public long DenseBytes => (long)_cellsX * _cellsZ * sizeof(ushort);

        /// <summary>Cell edge count implied by a 2.5 km city at this grid's cell size (for the report).</summary>
        public static long DenseBytesFor(float extentMeters, float cellSizeMeters)
        {
            var cells = (long)Mathf.CeilToInt(extentMeters / cellSizeMeters);
            return cells * cells * sizeof(ushort);
        }

        public bool CellIndexAt(Vector2 worldXZ, out int cx, out int cy)
        {
            cx = (int)Math.Floor((worldXZ.x - _originX) / _cellSize);
            cy = (int)Math.Floor((worldXZ.y - _originZ) / _cellSize);
            return cx >= 0 && cy >= 0 && cx < _cellsX && cy < _cellsZ;
        }

        public Vector2 CellCenter(int cx, int cy) =>
            new(_originX + (cx + 0.5f) * _cellSize, _originZ + (cy + 0.5f) * _cellSize);

        public StreetCellKind KindAt(Vector2 worldXZ) =>
            CellIndexAt(worldXZ, out var cx, out var cy) ? KindAtCell(cx, cy) : StreetCellKind.Unset;

        /// <summary>Surface kind at the exact cell centre, before the conservative band widening.</summary>
        public StreetCellKind KindAtExact(Vector2 worldXZ) =>
            CellIndexAt(worldXZ, out var cx, out var cy) ? KindAtCellExact(cx, cy) : StreetCellKind.Unset;

        public StreetGridFlags FlagsAt(Vector2 worldXZ) =>
            CellIndexAt(worldXZ, out var cx, out var cy) ? FlagsAtCell(cx, cy) : StreetGridFlags.None;

        public StreetCellKind KindAtCell(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= _cellsX || cy >= _cellsZ)
                return StreetCellKind.Unset;
            var chunk = ChunkAt(cx, cy);
            if (chunk == null)
                return StreetCellKind.Unset;
            return (StreetCellKind)(chunk[LocalIndex(cx, cy)] & KindMask);
        }

        public StreetCellKind KindAtCellExact(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= _cellsX || cy >= _cellsZ)
                return StreetCellKind.Unset;
            var chunk = ChunkAt(cx, cy);
            if (chunk == null)
                return StreetCellKind.Unset;
            return (StreetCellKind)((chunk[LocalIndex(cx, cy)] >> CentreKindShift) & CentreKindMask);
        }

        public StreetGridFlags FlagsAtCell(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= _cellsX || cy >= _cellsZ)
                return StreetGridFlags.None;
            var chunk = ChunkAt(cx, cy);
            return chunk == null ? StreetGridFlags.None : FlagsOf(chunk[LocalIndex(cx, cy)]);
        }

        internal ushort ReadWord(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= _cellsX || cy >= _cellsZ)
                return 0;
            var chunk = ChunkAt(cx, cy);
            return chunk == null ? (ushort)0 : chunk[LocalIndex(cx, cy)];
        }

        internal bool WriteKind(int cx, int cy, StreetCellKind kind) =>
            WriteKind(cx, cy, kind, kind);

        internal bool WriteKind(int cx, int cy, StreetCellKind kind, StreetCellKind exactKind)
        {
            if (cx < 0 || cy < 0 || cx >= _cellsX || cy >= _cellsZ)
                return false;
            var chunk = EnsureChunk(cx, cy);
            return WriteKindAt(chunk, LocalIndex(cx, cy), kind, exactKind);
        }

        /// <summary>Kind write into an already-resolved chunk slot; shared by the point and row fillers.</summary>
        private bool WriteKindAt(ushort[] chunk, int local, StreetCellKind kind, StreetCellKind exactKind)
        {
            var before = chunk[local];
            var current = (StreetCellKind)(before & KindMask);
            // Strongest layer wins, independent of stamp order: a junction's crossing carriageway
            // must survive the other road's sidewalk side, and a block fill must never repaint a
            // kerb. Without this, the last road stamped owned the whole junction.
            if (KindRank(kind) < KindRank(current))
                return false;
            var word = (ushort)((before & ~KindMask) | ((int)kind & KindMask) |
                                ((int)exactKind << CentreKindShift));
            if (word == before)
                return false;
            chunk[local] = word;
            if (current == StreetCellKind.Unset)
                _touchedCells++;
            return true;
        }

        /// <summary>
        ///     Write one kind across a row span with ONE chunk lookup per 64-cell segment instead
        ///     of two integer divisions per cell. The block / lot / building fills write millions
        ///     of cells, so this is the hot path of the rasteriser.
        /// </summary>
        private int WriteKindRow(int cy, int cxStart, int cxEnd, StreetCellKind kind)
        {
            if (cxEnd < cxStart)
                return 0;
            var written = 0;
            var chunkRow = (cy / ChunkCells) * _chunksX;
            var localRow = (cy % ChunkCells) * ChunkCells;
            var chunkBase = (cxStart / ChunkCells) * ChunkCells;
            while (cxStart <= cxEnd)
            {
                var chunkIndex = chunkRow + chunkBase / ChunkCells;
                var chunk = _chunks[chunkIndex];
                if (chunk == null)
                {
                    chunk = new ushort[ChunkCells * ChunkCells];
                    _chunks[chunkIndex] = chunk;
                    _allocatedChunks++;
                }

                var local = localRow + (cxStart - chunkBase);
                var end = Mathf.Min(cxEnd, chunkBase + ChunkCells - 1);
                for (; cxStart <= end; cxStart++, local++)
                    if (WriteKindAt(chunk, local, kind, kind))
                        written++;
                chunkBase += ChunkCells;
            }

            return written;
        }

        /// <summary>Layer strength: narrower road bands override broader ones; a lot over a footpath.</summary>
        internal static int KindRank(StreetCellKind kind)
        {
            switch (kind)
            {
                case StreetCellKind.Sidewalk: return 1;
                case StreetCellKind.Lot: return 2;
                case StreetCellKind.Park: return 2;
                case StreetCellKind.Building: return 3;
                case StreetCellKind.Driveway: return 4;
                case StreetCellKind.Kerb: return 5;
                case StreetCellKind.Carriageway: return 6;
                default: return 0;
            }
        }

        internal bool WriteKindIf(int cx, int cy, StreetCellKind kind, Func<StreetCellKind, bool> allowed)
        {
            var current = (StreetCellKind)(ReadWord(cx, cy) & KindMask);
            return allowed(current) && WriteKind(cx, cy, kind);
        }

        internal bool OrFlags(int cx, int cy, StreetGridFlags flags)
        {
            if (cx < 0 || cy < 0 || cx >= _cellsX || cy >= _cellsZ)
                return false;
            var chunk = EnsureChunk(cx, cy);
            var local = LocalIndex(cx, cy);
            var before = chunk[local];
            var word = (ushort)(before | ((int)flags << FlagShift));
            if (word == before)
                return false;
            chunk[local] = word;
            if ((before & KindMask) == 0)
                _touchedCells++;
            return true;
        }

        internal static StreetGridFlags FlagsOf(ushort word) =>
            (StreetGridFlags)((word >> FlagShift) & FlagMask);

        private ushort[] ChunkAt(int cx, int cy)
        {
            var chunkIndex = (cy / ChunkCells) * _chunksX + cx / ChunkCells;
            return _chunks[chunkIndex];
        }

        private ushort[] EnsureChunk(int cx, int cy)
        {
            var chunkIndex = (cy / ChunkCells) * _chunksX + cx / ChunkCells;
            var chunk = _chunks[chunkIndex];
            if (chunk != null)
                return chunk;
            chunk = new ushort[ChunkCells * ChunkCells];
            _chunks[chunkIndex] = chunk;
            _allocatedChunks++;
            return chunk;
        }

        private static int LocalIndex(int cx, int cy) =>
            (cy % ChunkCells) * ChunkCells + cx % ChunkCells;

        internal void CellRange(float minX, float minZ, float maxX, float maxZ,
            out int x0, out int y0, out int x1, out int y1)
        {
            x0 = Mathf.Max(0, (int)Math.Floor((minX - _originX) / _cellSize));
            y0 = Mathf.Max(0, (int)Math.Floor((minZ - _originZ) / _cellSize));
            x1 = Mathf.Min(_cellsX - 1, (int)Math.Floor((maxX - _originX) / _cellSize));
            y1 = Mathf.Min(_cellsZ - 1, (int)Math.Floor((maxZ - _originZ) / _cellSize));
        }
    }
}
