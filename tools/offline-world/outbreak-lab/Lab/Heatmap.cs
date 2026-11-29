// Heatmap.cs - one 2D PNG per day of the 50 m cell grid. Red = infected family share (infected,
// collapsed, turned), green = still-exposed share, blue = dead share; dark slate = empty cell. North is up.
using Zombera.Sandbox.Render;

namespace Zombera.OutbreakLab
{
    internal static class Heatmap
    {
        private const int CellPixels = 32;
        private static readonly Rgb Empty = new(24, 26, 34);
        private static readonly Rgb GridLine = new(8, 8, 10);

        public static void Write(SeedRun run, int day, string path)
        {
            var grid = run.grids[day];
            var raster = new Raster(run.columns * CellPixels, run.rows * CellPixels, Empty);
            for (var cell = 0; cell < grid.persons.Length; cell++)
            {
                var x = cell % run.columns * CellPixels;
                var y = (run.rows - 1 - cell / run.columns) * CellPixels;
                FillCell(raster, x, y, CellColor(grid, cell));
            }
            raster.SavePng(path);
        }

        /// <summary>O3 zone map: dense cells mid grey, sparse cells dark. A cell a horde stood in gets
        /// an amber square in its middle, paler the more horde-ticks it spent there, so the dense/sparse
        /// shade still shows round it.</summary>
        public static void WriteZones(SeedRun run, string path)
        {
            var raster = new Raster(run.columns * CellPixels, run.rows * CellPixels, Empty);
            for (var cell = 0; cell < run.denseCells.Length; cell++)
            {
                var x = cell % run.columns * CellPixels;
                var y = (run.rows - 1 - cell / run.columns) * CellPixels;
                FillCell(raster, x, y, run.denseCells[cell] ? new Rgb(96, 96, 110) : new Rgb(44, 46, 56));
                var visits = run.hordeVisits[cell];
                if (visits > 0) FillVisit(raster, x, y, new Rgb(230, (byte)System.Math.Min(230, 90 + visits / 4), 40));
            }

            raster.SavePng(path);
        }

        private static void FillVisit(Raster raster, int x0, int y0, Rgb color)
        {
            const int inset = CellPixels / 4;
            for (var y = inset; y < CellPixels - inset; y++)
            {
                for (var x = inset; x < CellPixels - inset; x++) raster.SetPixel(x0 + x, y0 + y, color);
            }
        }

        private static Rgb CellColor(CellGrid grid, int cell)
        {
            var persons = grid.persons[cell];
            if (persons == 0) return Empty;
            return new Rgb(Channel(grid.infectedFamily[cell], persons), Channel(grid.alive[cell], persons), Channel(grid.dead[cell], persons));
        }

        private static byte Channel(int count, int persons) => (byte)(30 + 225 * count / persons);

        private static void FillCell(Raster raster, int x0, int y0, Rgb color)
        {
            for (var y = 0; y < CellPixels; y++)
            {
                for (var x = 0; x < CellPixels; x++)
                {
                    var edge = x == 0 || y == 0;
                    raster.SetPixel(x0 + x, y0 + y, edge ? GridLine : color);
                }
            }
        }
    }
}
