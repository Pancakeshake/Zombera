// HordeZones.cs - zone registry for the horde layer (docs/zombie-hordes-design.md section 3).
// Zones are derived from the settlement's density field, never authored. Until the district
// projection reaches the sim, one settlement splits into its 4 cell quadrants when every quadrant
// covers >= 40 000 m2, otherwise it is a single zone. Unity-free on purpose.
using System.Collections.Generic;

namespace Zombera.World.Population
{
    public sealed class HordeZone
    {
        public int ZoneId;
        public int CityOrdinal;
        public float MinX, MinZ, MaxX, MaxZ;
        /// <summary>Share of this zone's cells that are sparse (design section 3 record).</summary>
        public float SparseShare;
    }

    public sealed class HordeZones
    {
        public const float MinZoneAreaSquareMeters = 40000f;
        /// <summary>Dense share of the settlement field by area; the rest is the sparse ring.</summary>
        public const float DenseAreaShare = 0.35f;

        public readonly List<HordeZone> Zones = new();
        public readonly DensityField Field;
        /// <summary>True for the densest cells, which together cover DenseAreaShare of the field.</summary>
        public readonly bool[] DenseCell;
        private readonly int[] _cellZone;

        private HordeZones(DensityField field)
        {
            Field = field;
            _cellZone = new int[field.CellCount];
            DenseCell = new bool[field.CellCount];
        }

        public int ZoneOfCell(int cell) => _cellZone[cell];

        public static HordeZones Build(DensityField field, int cityOrdinal)
        {
            var zones = new HordeZones(field);
            var splitColumn = field.Columns / 2;
            var splitRow = field.Rows / 2;
            var cellArea = field.CellSizeMeters * field.CellSizeMeters;
            var smallestQuadrant = System.Math.Min(splitColumn, field.Columns - splitColumn)
                * System.Math.Min(splitRow, field.Rows - splitRow) * cellArea;
            if (smallestQuadrant < MinZoneAreaSquareMeters)
            {
                zones.AddZone(cityOrdinal, 0, field.Columns, 0, field.Rows);
                return zones.SplitDenseSparse();
            }

            zones.AddZone(cityOrdinal, 0, splitColumn, 0, splitRow);
            zones.AddZone(cityOrdinal, splitColumn, field.Columns, 0, splitRow);
            zones.AddZone(cityOrdinal, 0, splitColumn, splitRow, field.Rows);
            zones.AddZone(cityOrdinal, splitColumn, field.Columns, splitRow, field.Rows);
            return zones.SplitDenseSparse();
        }

        // Cells all share one area, so the densest 35 % of cells are 35 % of the field by area.
        // Ties keep the lower cell index so the split is deterministic.
        private HordeZones SplitDenseSparse()
        {
            var order = new int[Field.CellCount];
            for (var i = 0; i < order.Length; i++) order[i] = i;
            System.Array.Sort(order, (a, b) =>
            {
                var byDensity = Field.CellDensity(b).CompareTo(Field.CellDensity(a));
                return byDensity != 0 ? byDensity : a.CompareTo(b);
            });
            var denseCount = (int)System.Math.Round(order.Length * DenseAreaShare);
            for (var i = 0; i < denseCount; i++) DenseCell[order[i]] = true;

            var cells = new int[Zones.Count];
            var sparse = new int[Zones.Count];
            for (var cell = 0; cell < _cellZone.Length; cell++)
            {
                cells[_cellZone[cell]]++;
                if (!DenseCell[cell]) sparse[_cellZone[cell]]++;
            }
            foreach (var zone in Zones)
                zone.SparseShare = cells[zone.ZoneId] == 0 ? 1f : sparse[zone.ZoneId] / (float)cells[zone.ZoneId];
            return this;
        }

        /// <summary>Zone id holding XZ, or -1 outside the settlement field (half-open bounds).</summary>
        public int ZoneAt(float x, float z)
        {
            var maxX = Field.MinX + Field.Columns * Field.CellSizeMeters;
            var maxZ = Field.MinZ + Field.Rows * Field.CellSizeMeters;
            if (!(x >= Field.MinX && x < maxX && z >= Field.MinZ && z < maxZ)) return -1;
            return _cellZone[Field.CellIndexAt(x, z)];
        }

        public void CentreOf(int zoneId, out float x, out float z)
        {
            var zone = Zones[zoneId];
            x = (zone.MinX + zone.MaxX) * 0.5f;
            z = (zone.MinZ + zone.MaxZ) * 0.5f;
        }

        private void AddZone(int cityOrdinal, int columnFrom, int columnTo, int rowFrom, int rowTo)
        {
            var size = Field.CellSizeMeters;
            var zone = new HordeZone
            {
                ZoneId = Zones.Count,
                CityOrdinal = cityOrdinal,
                MinX = Field.MinX + columnFrom * size,
                MaxX = Field.MinX + columnTo * size,
                MinZ = Field.MinZ + rowFrom * size,
                MaxZ = Field.MinZ + rowTo * size,
            };
            Zones.Add(zone);
            for (var row = rowFrom; row < rowTo; row++)
            {
                for (var column = columnFrom; column < columnTo; column++) _cellZone[row * Field.Columns + column] = zone.ZoneId;
            }
        }
    }
}
