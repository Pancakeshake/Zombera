using System;
using System.Collections.Generic;

namespace Zombera.BuildingGenLab
{
    /// <summary>
    ///     One grid edge between two 4-adjacent cells, normalised so the lexicographically lower cell
    ///     comes first. Geometry truth, independent of the generator.
    /// </summary>
    public readonly struct Edge : IEquatable<Edge>
    {
        public Edge(int ax, int az, int bx, int bz)
        {
            if (bx < ax || (bx == ax && bz < az))
            {
                Ax = bx;
                Az = bz;
                Bx = ax;
                Bz = az;
            }
            else
            {
                Ax = ax;
                Az = az;
                Bx = bx;
                Bz = bz;
            }
        }

        public int Ax { get; }
        public int Az { get; }
        public int Bx { get; }
        public int Bz { get; }

        public bool Equals(Edge other) =>
            Ax == other.Ax && Az == other.Az && Bx == other.Bx && Bz == other.Bz;

        public override bool Equals(object obj) => obj is Edge other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Ax, Az, Bx, Bz);

        public override string ToString() => "(" + Ax + "," + Az + ")-(" + Bx + "," + Bz + ")";
    }

    public enum PerimeterSide
    {
        Front,
        Back,
        Left,
        Right
    }

    /// <summary>
    ///     The task's stated geomery: 3 m cells centred on (3ix, 3iz); interior pieces on cell seams
    ///     (x = 3ix + 1.5 for an AlongZ piece, z = 3iz + 1.5 for an AlongX piece); four perimeter runs in a
    ///     fixed index order, inset by the generator's own WallInset.
    /// </summary>
    public static class PlanGeometry
    {
        public const int CellSize = 3;
        public const float HalfCell = 1.5f;
        public const float SeamTolerance = 0.01f;
        public const float PositionTolerance = 0.02f;

        public static bool InGrid(int ix, int iz, int width, int depth) =>
            ix >= 0 && ix < width && iz >= 0 && iz < depth;

        public static float CellCentreX(int ix) => ix * CellSize;
        public static float CellCentreZ(int iz) => iz * CellSize;

        /// <summary>Rounds a cell-CENTRE coordinate back to its index. Values are near integers.</summary>
        public static int CellIndex(float centre) =>
            (int)Math.Round(centre / CellSize, MidpointRounding.AwayFromZero);

        /// <summary>Rounds a SEAM coordinate back to the low cell index it separates.</summary>
        public static int SeamLowIndex(float seam) =>
            (int)Math.Round((seam - HalfCell) / CellSize, MidpointRounding.AwayFromZero);

        /// <summary>Normalises a yaw to 0/90/180/270.</summary>
        public static int Yaw(float rotY)
        {
            var steps = (int)Math.Round(rotY / 90f, MidpointRounding.AwayFromZero);
            var yaw = steps * 90;
            yaw %= 360;
            return yaw < 0 ? yaw + 360 : yaw;
        }

        /// <summary>Facing direction of a stair at the given yaw: 0 =&gt; +Z, 90 =&gt; +X, 180 =&gt; -Z, 270 =&gt; -X.</summary>
        public static (int dx, int dz) Facing(float rotY)
        {
            switch (Yaw(rotY))
            {
                case 0: return (0, 1);
                case 90: return (1, 0);
                case 180: return (0, -1);
                default: return (-1, 0);
            }
        }

        /// <summary>
        ///     The edge an interior piece sits on, by the task's geometry truth. False when the piece is
        ///     off-seam or resolves outside the level grid.
        /// </summary>
        public static bool TryEdge(InteriorWallView wall, int width, int depth, out Edge edge)
        {
            edge = default;
            if (!TryResolve(wall, out var ax, out var az, out var bx, out var bz))
                return false;
            if (!InGrid(ax, az, width, depth) || !InGrid(bx, bz, width, depth))
                return false;
            edge = new Edge(ax, az, bx, bz);
            return true;
        }

        /// <summary>Resolves the piece's edge without an in-grid test. Used to tell off-seam from off-grid.</summary>
        public static bool TryResolve(InteriorWallView wall, out int ax, out int az, out int bx, out int bz)
        {
            ax = az = bx = bz = 0;
            if (wall == null)
                return false;

            if (wall.AlongX)
            {
                var ix = CellIndex(wall.X);
                var iz = SeamLowIndex(wall.Z);
                if (Math.Abs(wall.X - ix * CellSize) > SeamTolerance)
                    return false;
                if (Math.Abs(wall.Z - (iz * CellSize + HalfCell)) > SeamTolerance)
                    return false;
                ax = ix;
                az = iz;
                bx = ix;
                bz = iz + 1;
                return true;
            }

            var sx = SeamLowIndex(wall.X);
            var sz = CellIndex(wall.Z);
            if (Math.Abs(wall.X - (sx * CellSize + HalfCell)) > SeamTolerance)
                return false;
            if (Math.Abs(wall.Z - sz * CellSize) > SeamTolerance)
                return false;
            ax = sx;
            az = sz;
            bx = sx + 1;
            bz = sz;
            return true;
        }

        /// <summary>The geometry-truth edges covered by an arch span (one per tile, along its run axis).</summary>
        public static List<Edge> ArchEdges(ArchView arch)
        {
            var edges = new List<Edge>(Math.Max(0, arch?.Tiles ?? 0));
            if (arch == null || arch.Tiles <= 0)
                return edges;

            if (arch.AlongX)
            {
                var ix = CellIndex(arch.X);
                var iz = SeamLowIndex(arch.Z);
                if (Math.Abs(arch.X - ix * CellSize) > SeamTolerance)
                    return edges;
                if (Math.Abs(arch.Z - (iz * CellSize + HalfCell)) > SeamTolerance)
                    return edges;
                for (var t = 0; t < arch.Tiles; t++)
                    edges.Add(new Edge(ix + t, iz, ix + t, iz + 1));
                return edges;
            }

            var sx = SeamLowIndex(arch.X);
            var sz = CellIndex(arch.Z);
            if (Math.Abs(arch.X - (sx * CellSize + HalfCell)) > SeamTolerance)
                return edges;
            if (Math.Abs(arch.Z - sz * CellSize) > SeamTolerance)
                return edges;
            for (var t = 0; t < arch.Tiles; t++)
                edges.Add(new Edge(sx, sz + t, sx + 1, sz + t));
            return edges;
        }

        public static (int ix, int iz) SegmentCell(int index, int width, int depth)
        {
            if (index < width)
                return (index, 0);
            if (index < 2 * width)
                return (index - width, depth - 1);
            if (index < 2 * width + depth)
                return (0, index - 2 * width);
            return (width - 1, index - 2 * width - depth);
        }

        public static PerimeterSide SegmentSide(int index, int width, int depth)
        {
            if (index < width)
                return PerimeterSide.Front;
            if (index < 2 * width)
                return PerimeterSide.Back;
            if (index < 2 * width + depth)
                return PerimeterSide.Left;
            return PerimeterSide.Right;
        }

        /// <summary>The yaw a perimeter segment must carry: 0, 180, 90, 270 in index order.</summary>
        public static int SegmentYaw(int index, int width, int depth)
        {
            switch (SegmentSide(index, width, depth))
            {
                case PerimeterSide.Front: return 0;
                case PerimeterSide.Back: return 180;
                case PerimeterSide.Left: return 90;
                default: return 270;
            }
        }

        /// <summary>
        ///     Expected segment centre, offset already subtracted. The wall sits on the side centre,
        ///     inset by <paramref name="wallInset" /> toward the cell it fronts.
        /// </summary>
        public static (float x, float z) SegmentPosition(int index, int width, int depth, float wallInset)
        {
            var (ix, iz) = SegmentCell(index, width, depth);
            switch (SegmentSide(index, width, depth))
            {
                case PerimeterSide.Front:
                    return (ix * CellSize, iz * CellSize - HalfCell + wallInset);
                case PerimeterSide.Back:
                    return (ix * CellSize, iz * CellSize + HalfCell - wallInset);
                case PerimeterSide.Left:
                    return (ix * CellSize - HalfCell + wallInset, iz * CellSize);
                default:
                    return (ix * CellSize + HalfCell - wallInset, iz * CellSize);
            }
        }

        /// <summary>Lower-level stair entrance cell: the facing neighbour of the stair cell.</summary>
        public static (int ix, int iz) StairEntranceCell(StairView stair)
        {
            var (dx, dz) = Facing(stair.RotationY);
            return (stair.Ix + dx, stair.Iz + dz);
        }

        /// <summary>Upper-level landing neighbour: the side opposite the stair's facing.</summary>
        public static (int ix, int iz) StairLandingCell(StairView stair)
        {
            var (dx, dz) = Facing(stair.RotationY);
            return (stair.Ix - dx, stair.Iz - dz);
        }

        public static Edge StairEntranceEdge(StairView stair)
        {
            var (ex, ez) = StairEntranceCell(stair);
            return new Edge(stair.Ix, stair.Iz, ex, ez);
        }

        public static Edge StairLandingEdge(StairView stair)
        {
            var (lx, lz) = StairLandingCell(stair);
            return new Edge(stair.Ix, stair.Iz, lx, lz);
        }

        public static string Cells(IEnumerable<(int ix, int iz)> cells)
        {
            var list = new List<string>();
            foreach (var (ix, iz) in cells)
                list.Add("(" + ix + "," + iz + ")");
            return string.Join(" ", list);
        }

        public static float CellRectMin(int index) => index * CellSize - HalfCell;
        public static float CellRectMax(int index, int count) => (count - 1) * CellSize + HalfCell;
    }
}
