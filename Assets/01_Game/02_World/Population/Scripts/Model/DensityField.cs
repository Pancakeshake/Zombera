using System;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Per-settlement 50 m grid. Density falls as <c>exp(-(d/R)^2)</c> from the settlement centre, so
    ///     residents, street pedestrians and traffic all share one "more people toward the centre" curve.
    ///     Residents are placed by <see cref="SampleCell" /> from this field, which is the PLAN §2 density
    ///     model; households keep their real house for identity and for rescue targets.
    /// </summary>
    public sealed class DensityField
    {
        public const float DefaultCellSizeMeters = 50f;
        public const float DefaultPedestriansPerCell = 12f;
        public const float DefaultCarsPerDensity = 0.45f;
        public const int DefaultCarCap = 30;

        public string SettlementId;
        public float CenterX;
        public float CenterZ;
        public float Radius;
        public float CellSizeMeters = DefaultCellSizeMeters;
        public float MinX;
        public float MinZ;
        public int Columns;
        public int Rows;
        public float[] Density;
        public float PeakDensity;

        public int CellCount => Columns * Rows;

        public static DensityField Build(in SettlementRecord settlement)
        {
            var field = new DensityField
            {
                SettlementId = settlement.Id,
                CenterX = settlement.CenterX,
                CenterZ = settlement.CenterZ
            };

            var halfX = Math.Max(25f, settlement.HalfExtentX);
            var halfZ = Math.Max(25f, settlement.HalfExtentZ);
            field.Radius = Math.Max(25f, 0.6f * Math.Max(halfX, halfZ));
            field.MinX = settlement.CenterX - halfX;
            field.MinZ = settlement.CenterZ - halfZ;
            field.Columns = Math.Max(1, (int)Math.Ceiling(halfX * 2f / field.CellSizeMeters));
            field.Rows = Math.Max(1, (int)Math.Ceiling(halfZ * 2f / field.CellSizeMeters));
            field.Density = new float[field.Columns * field.Rows];

            for (var row = 0; row < field.Rows; row++)
            {
                for (var column = 0; column < field.Columns; column++)
                {
                    var centreX = field.CellCenterX(row * field.Columns + column);
                    var centreZ = field.CellCenterZ(row * field.Columns + column);
                    var distance = Distance(centreX, centreZ, settlement.CenterX, settlement.CenterZ);
                    var density = DensityAt(distance, field.Radius);
                    field.Density[row * field.Columns + column] = density;
                    if (density > field.PeakDensity) field.PeakDensity = density;
                }
            }

            return field;
        }

        public static float DensityAt(float distance, float radius)
        {
            if (!(radius > 0f)) return 0f;
            var ratio = distance / radius;
            return (float)Math.Exp(-(ratio * ratio));
        }

        /// <summary>
        ///     Fills <paramref name="cdf" /> (length <see cref="CellCount" />) with the cumulative density and
        ///     returns its total. One draw from this is a cell whose chance is proportional to density.
        /// </summary>
        public double BuildCumulative(double[] cdf)
        {
            double total = 0.0;
            for (var cell = 0; cell < Density.Length; cell++)
            {
                total += Density[cell];
                cdf[cell] = total;
            }

            return total;
        }

        /// <summary>Picks a cell with probability proportional to its density (deterministic in the rng).</summary>
        public static int SampleCell(double[] cdf, double total, DeterministicRng rng)
        {
            if (cdf.Length == 0 || !(total > 0.0)) return 0;
            var roll = rng.NextDouble() * total;
            var low = 0;
            var high = cdf.Length - 1;
            while (low < high)
            {
                var mid = (low + high) >> 1;
                if (cdf[mid] <= roll) low = mid + 1;
                else high = mid;
            }

            return low;
        }

        public float CellDensity(int cell)
        {
            if (cell < 0 || cell >= Density.Length) return 0f;
            return Density[cell];
        }

        public float CellCenterX(int cell)
        {
            var column = cell % Columns;
            return MinX + (column + 0.5f) * CellSizeMeters;
        }

        public float CellCenterZ(int cell)
        {
            var row = cell / Columns;
            return MinZ + (row + 0.5f) * CellSizeMeters;
        }

        public int CellIndexAt(float x, float z)
        {
            var column = (int)Math.Floor((x - MinX) / CellSizeMeters);
            var row = (int)Math.Floor((z - MinZ) / CellSizeMeters);
            if (column < 0) column = 0;
            if (column >= Columns) column = Columns - 1;
            if (row < 0) row = 0;
            if (row >= Rows) row = Rows - 1;
            return row * Columns + column;
        }

        public float DensityAtPosition(float x, float z)
        {
            return DensityAt(Distance(x, z, CenterX, CenterZ), Radius);
        }

        /// <summary>Street-pedestrian target for one cell: base x density x time of day.</summary>
        public float PedestrianTarget(int cell, float hour)
        {
            return DefaultPedestriansPerCell * CellDensity(cell) * TimeOfDayFactor(hour);
        }

        /// <summary>
        ///     Mean persons per cell inside a radial band, from a per-cell person count. In a city so small that
        ///     R/3 is narrower than one cell, no cell centre lands in the inner band; the centre cell then
        ///     stands in for it rather than reporting a meaningless zero.
        /// </summary>
        public double MeanPerCellInBand(int[] personsPerCell, float innerMeters, float outerMeters)
        {
            var cells = 0;
            double persons = 0;
            for (var cell = 0; cell < CellCount; cell++)
            {
                var distance = Distance(CellCenterX(cell), CellCenterZ(cell), CenterX, CenterZ);
                if (distance < innerMeters || distance > outerMeters) continue;
                cells++;
                persons += personsPerCell[cell];
            }

            if (cells == 0) return personsPerCell[CellIndexAt(CenterX, CenterZ)];
            return persons / cells;
        }

        /// <summary>Traffic desired from the summed density of lane cells in range, times the uninfected share.</summary>
        public static int ResolveTrafficDesired(float laneDensitySum, float outbreakProgress, float hour)
        {
            var progress = Clamp01(outbreakProgress);
            var desired = DefaultCarsPerDensity * Math.Max(0f, laneDensitySum) * TimeOfDayFactor(hour)
                          * (1f - progress);
            if (float.IsNaN(desired) || desired <= 0f) return 0;
            if (desired >= DefaultCarCap) return DefaultCarCap;
            return (int)Math.Round(desired);
        }

        /// <summary>1 in the working day, tapering to a quarter overnight.</summary>
        public static float TimeOfDayFactor(float hour)
        {
            if (float.IsNaN(hour)) return 1f;
            var h = hour;
            if (h < 0f) h = 0f;
            if (h >= 24f) h -= 24f * (float)Math.Floor(h / 24f);

            if (h < 5f) return 0.25f;
            if (h < 8f) return 0.25f + (h - 5f) / 3f * 0.75f;
            if (h < 18f) return 1f;
            if (h < 22f) return 1f - (h - 18f) / 4f * 0.65f;
            return 0.35f;
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        private static float Distance(float ax, float az, float bx, float bz)
        {
            var dx = ax - bx;
            var dz = az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
