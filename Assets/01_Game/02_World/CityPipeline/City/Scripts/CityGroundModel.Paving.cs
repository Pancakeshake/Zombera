// CityGroundModel.Paving: R184x, a 2 m street-paving grid; the ground field's cells are too coarse to see a 6-9 m road.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        private const float PavingCellMeters = 2f;

        /// <summary>R185c: unbuilt lots whose bounds are at least half street paving; they are street, not empty lots.</summary>
        public static HashSet<CityGroundLot> PavedVacantLots(LandformField field, IReadOnlyList<RoadPolyline> roads,
            IEnumerable<CityGroundLot> lots)
        {
            var paving = new PavingGrid(field, roads);
            var paved = new HashSet<CityGroundLot>();
            foreach (var lot in lots)
                if (lot.Building == null && lot.Use != "park" && lot.Bounds is { Length: 4 } &&
                    paving.CoveredShare(lot.Bounds) >= 0.5f)
                    paved.Add(lot);
            return paved;
        }

        /// <summary>R185h: a house that a later street pass paved over loses its building; the lot is then vacant.</summary>
        public static int DropPavedBuildings(LandformField field, IReadOnlyList<RoadPolyline> roads,
            IEnumerable<CityGroundLot> lots)
        {
            var paving = new PavingGrid(field, roads);
            var dropped = 0;
            var footprint = new List<Vector2>();
            foreach (var lot in lots)
            {
                if (lot.Building is not { Length: >= 3 } building)
                    continue;
                footprint.Clear();
                foreach (var point in building)
                    footprint.Add(new Vector2(point[0], point[1]));
                if (!paving.Covers(footprint))
                    continue;
                Drop(lot);
                dropped++;
            }

            return dropped;
        }

        private sealed class PavingGrid
        {
            private readonly LandformField _grid;
            private readonly bool[] _cells;

            public PavingGrid(LandformField field, IReadOnlyList<RoadPolyline> roads)
            {
                _grid = new LandformField(Mathf.CeilToInt(field.Width * field.CellSize / PavingCellMeters),
                    Mathf.CeilToInt(field.Height * field.CellSize / PavingCellMeters), PavingCellMeters, field.OriginXZ);
                _cells = MarkStreetCells(_grid, roads, 0.75f); // R185i: a cell is marked by its centre, so the edge needs half a diagonal
            }

            /// <summary>True when a point on the footprint's edges, sampled every metre, lies on paving.</summary>
            public bool Covers(List<Vector2> footprint)
            {
                for (var i = 0; i < footprint.Count; i++)
                {
                    var a = footprint[i];
                    var b = footprint[(i + 1) % footprint.Count];
                    var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b)));
                    for (var s = 0; s < steps; s++)
                        if (OnPaving(Vector2.Lerp(a, b, (float)s / steps)))
                            return true;
                }

                return false;
            }

            /// <summary>Share of the [minX, minZ, maxX, maxZ] bounds, sampled every 2 m, that lies on paving.</summary>
            public float CoveredShare(float[] bounds)
            {
                int on = 0, all = 0;
                for (var x = bounds[0] + 1f; x < bounds[2]; x += PavingCellMeters)
                for (var z = bounds[1] + 1f; z < bounds[3]; z += PavingCellMeters)
                {
                    all++;
                    if (OnPaving(new Vector2(x, z)))
                        on++;
                }

                return all == 0 ? 0f : (float)on / all;
            }

            private bool OnPaving(Vector2 point)
            {
                var x = Mathf.FloorToInt((point.x - _grid.OriginXZ.x) / PavingCellMeters);
                var z = Mathf.FloorToInt((point.y - _grid.OriginXZ.y) / PavingCellMeters);
                return x >= 0 && z >= 0 && x < _grid.Width && z < _grid.Height && _cells[_grid.Index(x, z)];
            }
        }
    }
}
