using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Cells a pad/terrace must not write: every water cell plus a dry bank band around it.
    /// </summary>
    /// <remarks>
    ///     Hydrology is authoritative and is solved and validated before pads are graded. Cutting a river,
    ///     lake or its bank band moves the carve's freeboard/ribbon reference, which is how a graded pad
    ///     creates water issues far from the city. The mask is built once per pad over the pad's own cell
    ///     rectangle (dilated by the band), so the per-cell test is a local array read.
    /// </remarks>
    public sealed class PadWriteMask
    {
        private readonly bool[] _blocked;
        private readonly int _x0;
        private readonly int _z0;
        private readonly int _width;
        private readonly int _height;

        private PadWriteMask(bool[] blocked, int x0, int z0, int width, int height)
        {
            _blocked = blocked;
            _x0 = x0;
            _z0 = z0;
            _width = width;
            _height = height;
        }

        /// <summary>Null when there is no hydrology (reserve pass) or nothing wet near the bounds.</summary>
        public static PadWriteMask Build(
            LandformField field,
            HydrologyPlan hydrology,
            Rect bounds,
            int bankCells)
        {
            if (field?.WorldHeights == null || hydrology?.WaterClass == null)
                return null;
            if (hydrology.Width != field.Width || hydrology.Height != field.Height)
                return null;

            CityPadCoreUtility.WorldToCellRect(field, bounds, out var x0, out var x1, out var z0, out var z1);
            bankCells = Mathf.Max(0, bankCells);
            x0 = Mathf.Max(0, x0 - bankCells);
            x1 = Mathf.Min(field.Width - 1, x1 + bankCells);
            z0 = Mathf.Max(0, z0 - bankCells);
            z1 = Mathf.Min(field.Height - 1, z1 + bankCells);
            var width = x1 - x0 + 1;
            var height = z1 - z0 + 1;
            if (width <= 0 || height <= 0)
                return null;

            var wet = new bool[width * height];
            var any = false;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                if (hydrology.WaterClass[hydrology.Index(x, z)] == WorldWaterClass.None)
                    continue;
                wet[(z - z0) * width + (x - x0)] = true;
                any = true;
            }

            if (!any)
                return null;

            var blocked = new bool[wet.Length];
            for (var z = 0; z < height; z++)
            for (var x = 0; x < width; x++)
            {
                if (!wet[z * width + x])
                    continue;
                var zMin = Mathf.Max(0, z - bankCells);
                var zMax = Mathf.Min(height - 1, z + bankCells);
                var xMin = Mathf.Max(0, x - bankCells);
                var xMax = Mathf.Min(width - 1, x + bankCells);
                for (var bz = zMin; bz <= zMax; bz++)
                for (var bx = xMin; bx <= xMax; bx++)
                    blocked[bz * width + bx] = true;
            }

            return new PadWriteMask(blocked, x0, z0, width, height);
        }

        public bool Blocked(int x, int z)
        {
            var lx = x - _x0;
            var lz = z - _z0;
            if (lx < 0 || lz < 0 || lx >= _width || lz >= _height)
                return false;
            return _blocked[lz * _width + lx];
        }
    }
}
