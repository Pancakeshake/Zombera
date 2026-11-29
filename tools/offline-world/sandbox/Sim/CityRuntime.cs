// CityRuntime.cs — one city's live state: the generated population store, the outbreak step, its walk
// grid and the per-tick front measurement. Product model only; everything here is host scaffolding.

using System;
using Zombera.Sandbox.Inputs;
using Zombera.Sandbox.World;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    internal sealed class DayCounts
    {
        public int Alive;
        public int Sheltering;
        public int Infected;
        public int Collapsed;
        public int Turned;
        public int Dead;
        public int Fled;
        public int FrontCells;
        public float FrontRadiusM;

        public static DayCounts Capture(int[] counts, int frontCells, float frontRadius)
        {
            return new DayCounts
            {
                Alive = counts[(int)PersonState.Alive],
                Sheltering = counts[(int)PersonState.Sheltering],
                Infected = counts[(int)PersonState.Infected],
                Collapsed = counts[(int)PersonState.Collapsed],
                Turned = counts[(int)PersonState.Turned],
                Dead = counts[(int)PersonState.Dead],
                Fled = counts[(int)PersonState.Fled],
                FrontCells = frontCells,
                FrontRadiusM = frontRadius
            };
        }
    }

    internal sealed class CityRuntime
    {
        public readonly CityDefinition Definition;
        public readonly SettlementRecord Settlement;
        public readonly PopulationStore Store;
        public readonly DensityField Field;
        public readonly OutbreakStep Outbreak;
        public readonly WalkGrid Grid;
        public readonly int Seed;
        public readonly int Houses;
        public readonly int ResidentialHouses;
        public readonly int Households;
        public readonly int Persons;

        public readonly int[] PersonCell;
        public readonly float[] DistanceFromCentre;
        public int FrontCells;
        public float FrontRadiusM;
        public DayCounts Day3;
        public DayCounts Day7;

        private readonly int[] _turnedPerCell;
        private readonly int[] _exposedPerCell;
        private readonly bool[] _frontMask;
        private readonly int[] _counts = new int[PopulationStates.Count];

        public CityRuntime(CityDefinition definition, ChainInputs inputs, int seed, GenerationResult generation,
            IOutbreakSeedingPolicy policy = null)
        {
            Definition = definition;
            Settlement = definition.Settlement;
            Store = generation.Store;
            Field = generation.Store.Field;
            Outbreak = new OutbreakStep(Store, Field, CityHouses.CitySeed(seed, Settlement.Id), policy);
            Seed = CityHouses.CitySeed(seed, Settlement.Id);
            Houses = definition.Houses.Count;
            ResidentialHouses = generation.ResidentialHouses;
            Households = generation.Households;
            Persons = generation.Persons;

            Grid = WalkGrid.Build(Settlement, definition.Houses, inputs.Heights, inputs.MapWidth,
                inputs.MapHeight, inputs.MapCellSize, inputs.OriginX, inputs.OriginZ, inputs.SeaLevelWorldY,
                inputs.Roads, inputs.Streets, definition.Site != null ? definition.Site.Index : 0);

            var centre = Grid.NearestWalkable(Settlement.CenterX, Settlement.CenterZ, 16);
            DistanceFromCentre = centre >= 0
                ? GridPath.DistanceField(Grid, centre)
                : new float[Grid.CellCount];

            PersonCell = new int[Store.PersonCount];
            for (var i = 0; i < Store.PersonCount; i++)
            {
                var cell = Grid.NearestWalkable(Store.X[i], Store.Z[i]);
                PersonCell[i] = cell >= 0 ? cell : Grid.CellIndexAt(Store.X[i], Store.Z[i]);
            }

            _turnedPerCell = new int[Grid.CellCount];
            _exposedPerCell = new int[Grid.CellCount];
            _frontMask = new bool[Grid.CellCount];
        }

        /// <summary>Refreshes the spatial outbreak front used by the metrics and the render overlay.</summary>
        public void UpdateFront()
        {
            Array.Clear(_turnedPerCell, 0, _turnedPerCell.Length);
            Array.Clear(_exposedPerCell, 0, _exposedPerCell.Length);
            Array.Clear(_frontMask, 0, _frontMask.Length);
            for (var person = 0; person < Store.PersonCount; person++)
            {
                var cell = PersonCell[person];
                if (cell < 0 || cell >= _turnedPerCell.Length) continue;
                var state = Store.State[person];
                if (state == (int)PersonState.Turned) _turnedPerCell[cell]++;
                else if (state == (int)PersonState.Alive) _exposedPerCell[cell]++;
            }

            var front = 0;
            var radius = 0f;
            for (var cell = 0; cell < _turnedPerCell.Length; cell++)
            {
                if (_turnedPerCell[cell] == 0 || !IsFrontCell(cell)) continue;
                _frontMask[cell] = true;
                front++;
                var distance = DistanceFromCentre[cell];
                if (distance > radius) radius = distance;
            }

            FrontCells = front;
            FrontRadiusM = front == 0 ? 0f : radius;
        }

        private bool IsFrontCell(int cell)
        {
            if (_exposedPerCell[cell] > 0) return true;
            var column = cell % Grid.Columns;
            var row = cell / Grid.Columns;
            for (var dc = -1; dc <= 1; dc++)
            {
                for (var dr = -1; dr <= 1; dr++)
                {
                    if (dc == 0 && dr == 0) continue;
                    if (!Grid.IsWalkable(column + dc, row + dr)) continue;
                    var neighbour = (row + dr) * Grid.Columns + column + dc;
                    if (_exposedPerCell[neighbour] == 0) continue;
                    if (GridPath.HasLineOfSight(Grid, cell, neighbour)) return true;
                }
            }

            return false;
        }

        /// <summary>Turned persons per walk-grid cell from the last <see cref="UpdateFront" />; render only.</summary>
        public int[] TurnedByCell => _turnedPerCell;

        /// <summary>True when <paramref name="cell" /> is a front cell in the last <see cref="UpdateFront" />.</summary>
        public bool IsFrontCellAt(int cell) => cell >= 0 && cell < _frontMask.Length && _frontMask[cell];

        public DayCounts Snapshot()
        {
            Store.CollectStateCounts(_counts);
            return DayCounts.Capture(_counts, FrontCells, FrontRadiusM);
        }
    }
}
