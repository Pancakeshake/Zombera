// Builds index-only horizon LODs on the sampled terrain, retaining every patch and subdivision edge.
using System;

namespace Zombera.GodotSpike
{
    internal sealed class GodotFarTerrainLod(TerrainTileCpu tile, int cellsX, int cellsZ, GodotFarTerrainCoast coast = null)
    {
        public static ReadOnlySpan<float> ErrorLimitsM => [1f, 4f];

        private readonly int[] _scratch = new int[tile.Indices.Length];
        private readonly int _stride = cellsX + 1;
        private int _count;

        public int[] BuildIndices(float tolerance)
        {
            _count = 0;
            WriteRegion(0, 0, cellsX, cellsZ, tolerance);
            var surfaceCount = cellsX * cellsZ * 6;
            if (_count == surfaceCount) return tile.Indices;
            var skirtCount = tile.Indices.Length - surfaceCount;
            var indices = new int[_count + skirtCount];
            Array.Copy(_scratch, indices, _count);
            Array.Copy(tile.Indices, surfaceCount, indices, _count, skirtCount);
            return indices;
        }

        private void WriteRegion(int x0, int z0, int x1, int z1, float tolerance)
        {
            bool shoreline = coast?.TouchesRegion(x0, z0, x1, z1) ?? false;
            if (x1 - x0 < 3 || z1 - z0 < 3)
            {
                if (!shoreline && x1 - x0 == 2 && z1 - z0 == 2 && TryWriteDiamond(x0, z0, tolerance)) return;
                CopyGrid(x0, z0, x1, z1);
                return;
            }
            if (!shoreline && WithinErrorBudget(x0, z0, x1, z1, tolerance))
            {
                WriteFan(x0, z0, x1, z1);
                return;
            }
            int xm = (x0 + x1) / 2, zm = (z0 + z1) / 2;
            WriteRegion(x0, z0, xm, zm, tolerance);
            WriteRegion(xm, z0, x1, zm, tolerance);
            WriteRegion(x0, zm, xm, z1, tolerance);
            WriteRegion(xm, zm, x1, z1, tolerance);
        }

        private bool WithinErrorBudget(int x0, int z0, int x1, int z1, float tolerance)
        {
            // Subtract a common plane. Both triangulations interpolate the same residual samples,
            // so their height difference anywhere in the region cannot exceed the residual range.
            double nw = Height(x0, z0), ne = Height(x1, z0), sw = Height(x0, z1), se = Height(x1, z1);
            double dx = (ne - nw + se - sw) / (2 * (x1 - x0));
            double dz = (sw - nw + se - ne) / (2 * (z1 - z0));
            double lo = nw, hi = nw;
            for (var z = z0; z <= z1; z++)
            {
                double row = dz * (z - z0);
                for (var x = x0; x <= x1; x++)
                {
                    double residual = Height(x, z) - (row + dx * (x - x0));
                    lo = Math.Min(lo, residual);
                    hi = Math.Max(hi, residual);
                }
                if (hi - lo > tolerance) return false;
            }
            return true;
        }

        private float Height(int x, int z) => tile.Verts[z * _stride + x].Y;

        private bool TryWriteDiamond(int x, int z, float tolerance)
        {
            int nw = z * _stride + x, n = nw + 1, ne = n + 1;
            int w = nw + _stride, mid = w + 1, e = mid + 1;
            int sw = w + _stride, s = sw + 1, se = s + 1;
            // The two triangulations cross at the center and at the two reversed corner diagonals.
            // Their linear height difference reaches its maximum at one of those three positions.
            double northEastError = Math.Abs((Y(n) + Y(e) - Y(ne) - Y(mid)) * 0.5);
            double southWestError = Math.Abs((Y(w) + Y(s) - Y(sw) - Y(mid)) * 0.5);
            if (Math.Max(northEastError, southWestError) > tolerance) return false;
            var across = Math.Abs((Y(w) + Y(e)) * 0.5 - Y(mid));
            var down = Math.Abs((Y(n) + Y(s)) * 0.5 - Y(mid));
            if (Math.Min(across, down) > tolerance) return false;
            Triangle(nw, n, w);
            Triangle(n, ne, e);
            Triangle(e, se, s);
            Triangle(w, s, sw);
            if (across <= down) { Triangle(w, n, e); Triangle(w, e, s); }
            else { Triangle(n, e, s); Triangle(n, s, w); }
            return true;

            double Y(int index) => tile.Verts[index].Y;
        }

        private void CopyGrid(int x0, int z0, int x1, int z1)
        {
            var count = (x1 - x0) * 6;
            for (var z = z0; z < z1; z++)
            {
                Array.Copy(tile.Indices, (z * cellsX + x0) * 6, _scratch, _count, count);
                _count += count;
            }
        }

        private void WriteFan(int x0, int z0, int x1, int z1)
        {
            var center = ((z0 + z1) / 2) * _stride + (x0 + x1) / 2;
            var start = z0 * _stride + x0;
            WriteSide(center, start, 1, x1 - x0);
            WriteSide(center, z0 * _stride + x1, _stride, z1 - z0);
            WriteSide(center, z1 * _stride + x1, -1, x1 - x0);
            WriteSide(center, z1 * _stride + x0, -_stride, z1 - z0);
        }

        private void WriteSide(int center, int start, int step, int segments)
        {
            for (var i = 0; i < segments; i++)
            {
                Triangle(center, start, start + step);
                start += step;
            }
        }

        private void Triangle(int a, int b, int c)
        {
            _scratch[_count++] = a;
            _scratch[_count++] = b;
            _scratch[_count++] = c;
        }
    }
}
