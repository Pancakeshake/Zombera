// Fixed-cell spatial index of trunk XZ points; built once, queried without allocating.
using System;

namespace Zombera.Riding
{
    /// <summary>
    ///     Uniform grid over the XZ bounds of the supplied points. Points are stored in cell order through two
    ///     integer tables (cell starts plus point indices), so a query walks only the cells that overlap its
    ///     radius and never allocates. <see cref="Build" /> is the only allocating call.
    /// </summary>
    public sealed class TreeGrid
    {
        private const int MaxCellCount = 4_000_000;
        private const float MinimumCellSize = 1e-4f;

        private float _cellSize = 1f;
        private int _minCellX;
        private int _minCellZ;
        private int _cellCountX;
        private int _cellCountZ;
        private bool _singleCell;
        private int _count;
        private int[] _cellStarts;
        private int[] _pointIndices;
        private float[] _pointX;
        private float[] _pointZ;

        /// <summary>Number of indexed points; zero means the grid is empty.</summary>
        public int Count => _count;

        /// <summary>Cell width in metres that the last build used.</summary>
        public float CellSize => _cellSize;

        /// <summary>
        ///     Builds the grid from the first <paramref name="count" /> entries of the two parallel arrays.
        ///     A non-positive cell size becomes 1 m, and a grid too large to index falls back to one cell so a
        ///     single outlier cannot exhaust memory. Replaces any previous contents.
        /// </summary>
        public void Build(float[] xs, float[] zs, int count, float cellSize)
        {
            ResetState();
            _cellSize = cellSize >= MinimumCellSize ? cellSize : 1f;

            var available = xs != null && zs != null ? Math.Min(xs.Length, zs.Length) : 0;
            var usable = count < available ? count : available;
            if (usable <= 0) return;
            if (!TryResolveBounds(xs, zs, usable, out var minX, out var maxX, out var minZ, out var maxZ)) return;

            ConfigureCells(minX, maxX, minZ, maxZ);
            var cells = _cellCountX * _cellCountZ;
            var counts = new int[cells];
            FillCounts(xs, zs, usable, counts);
            BuildStarts(counts, cells);

            _pointIndices = new int[_cellStarts[cells]];
            _pointX = new float[usable];
            _pointZ = new float[usable];
            FillPoints(xs, zs, usable);
            _count = usable;
        }

        /// <summary>
        ///     True when any indexed point lies within <paramref name="radius" /> of (<paramref name="x" />,
        ///     <paramref name="z" />), inclusive. Only cells that overlap the circle are visited, so a point in a
        ///     neighbouring cell is still found. Allocates nothing.
        /// </summary>
        public bool AnyWithin(float x, float z, float radius)
        {
            if (_count == 0 || _cellStarts == null) return false;
            if (!IsFinite(x) || !IsFinite(z)) return false;

            var limit = radius > 0f ? radius : 0f;
            var limitSquared = limit * limit;
            if (_singleCell) return AnyWithinAllPoints(x, z, limitSquared);
            if (!TryResolveCellRange(x, z, limit, out var minX, out var maxX, out var minZ, out var maxZ))
            {
                return false;
            }

            return AnyWithinCells(x, z, limitSquared, minX, maxX, minZ, maxZ);
        }

        private void ResetState()
        {
            _count = 0;
            _singleCell = false;
            _cellStarts = null;
            _pointIndices = null;
            _pointX = null;
            _pointZ = null;
            _cellCountX = 0;
            _cellCountZ = 0;
            _minCellX = 0;
            _minCellZ = 0;
        }

        private static bool TryResolveBounds(
            float[] xs,
            float[] zs,
            int usable,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ)
        {
            minX = float.PositiveInfinity;
            maxX = float.NegativeInfinity;
            minZ = float.PositiveInfinity;
            maxZ = float.NegativeInfinity;

            for (var i = 0; i < usable; i++)
            {
                var x = xs[i];
                var z = zs[i];
                if (!IsFinite(x) || !IsFinite(z)) continue;

                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }

            return minX <= maxX && minZ <= maxZ;
        }

        private void ConfigureCells(float minX, float maxX, float minZ, float maxZ)
        {
            _minCellX = FloorCell(minX);
            _minCellZ = FloorCell(minZ);
            var cellsX = (long)FloorCell(maxX) - _minCellX + 1;
            var cellsZ = (long)FloorCell(maxZ) - _minCellZ + 1;
            var cellCount = cellsX * cellsZ;
            _singleCell = cellCount <= 0 || cellCount > MaxCellCount;
            if (_singleCell)
            {
                _minCellX = 0;
                _minCellZ = 0;
                cellsX = 1;
                cellsZ = 1;
            }

            _cellCountX = (int)cellsX;
            _cellCountZ = (int)cellsZ;
        }

        private void FillCounts(float[] xs, float[] zs, int usable, int[] counts)
        {
            for (var i = 0; i < usable; i++)
            {
                if (!IsFinite(xs[i]) || !IsFinite(zs[i])) continue;

                counts[CellIndex(FloorCell(xs[i]), FloorCell(zs[i]))]++;
            }
        }

        private void BuildStarts(int[] counts, int cells)
        {
            _cellStarts = new int[cells + 1];
            for (var cell = 0; cell < cells; cell++)
            {
                _cellStarts[cell + 1] = _cellStarts[cell] + counts[cell];
            }
        }

        private void FillPoints(float[] xs, float[] zs, int usable)
        {
            var cursor = new int[_cellCountX * _cellCountZ];
            for (var i = 0; i < usable; i++)
            {
                var x = xs[i];
                var z = zs[i];
                _pointX[i] = x;
                _pointZ[i] = z;
                if (!IsFinite(x) || !IsFinite(z)) continue;

                var cell = CellIndex(FloorCell(x), FloorCell(z));
                _pointIndices[_cellStarts[cell] + cursor[cell]] = i;
                cursor[cell]++;
            }
        }

        private bool TryResolveCellRange(
            float x,
            float z,
            float limit,
            out int minX,
            out int maxX,
            out int minZ,
            out int maxZ)
        {
            minX = FloorCell(x - limit) - _minCellX;
            maxX = FloorCell(x + limit) - _minCellX;
            minZ = FloorCell(z - limit) - _minCellZ;
            maxZ = FloorCell(z + limit) - _minCellZ;
            if (maxX < 0 || maxZ < 0 || minX >= _cellCountX || minZ >= _cellCountZ) return false;

            if (minX < 0) minX = 0;
            if (minZ < 0) minZ = 0;
            if (maxX >= _cellCountX) maxX = _cellCountX - 1;
            if (maxZ >= _cellCountZ) maxZ = _cellCountZ - 1;
            return true;
        }

        private bool AnyWithinCells(float x, float z, float limitSquared, int minX, int maxX, int minZ, int maxZ)
        {
            for (var cellZ = minZ; cellZ <= maxZ; cellZ++)
            {
                var row = cellZ * _cellCountX;
                for (var cellX = minX; cellX <= maxX; cellX++)
                {
                    if (AnyInCell(row + cellX, x, z, limitSquared)) return true;
                }
            }

            return false;
        }

        private bool AnyInCell(int cell, float x, float z, float limitSquared)
        {
            var end = _cellStarts[cell + 1];
            for (var slot = _cellStarts[cell]; slot < end; slot++)
            {
                var point = _pointIndices[slot];
                var deltaX = _pointX[point] - x;
                var deltaZ = _pointZ[point] - z;
                if ((deltaX * deltaX) + (deltaZ * deltaZ) <= limitSquared) return true;
            }

            return false;
        }

        private bool AnyWithinAllPoints(float x, float z, float limitSquared)
        {
            for (var point = 0; point < _count; point++)
            {
                var deltaX = _pointX[point] - x;
                var deltaZ = _pointZ[point] - z;
                if ((deltaX * deltaX) + (deltaZ * deltaZ) <= limitSquared) return true;
            }

            return false;
        }

        private int CellIndex(int cellX, int cellZ)
        {
            if (_singleCell) return 0;
            return ((cellZ - _minCellZ) * _cellCountX) + (cellX - _minCellX);
        }

        private int FloorCell(float value)
        {
            var scaled = value / _cellSize;
            if (scaled <= int.MinValue) return int.MinValue;
            if (scaled >= int.MaxValue) return int.MaxValue;
            return (int)MathF.Floor(scaled);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
