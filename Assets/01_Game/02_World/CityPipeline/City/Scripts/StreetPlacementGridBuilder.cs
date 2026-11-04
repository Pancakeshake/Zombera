using System.Diagnostics;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>What one rasterisation produced, for the stage log and the offline report.</summary>
    public struct StreetPlacementGridBuildReport
    {
        public long RasterMilliseconds;
        public int CellsX;
        public int CellsZ;
        public int TouchedCells;
        public int AllocatedChunks;
        public long AllocatedBytes;
        public long DenseBytes;
        public int RoadCount;
        public int JunctionCount;
        public int BlockCount;
        public int ParcelCount;
        public int BuildingCount;
        public int DrivewayCount;
        public int CarriagewayCells;
        public int KerbCells;
        public int SidewalkCells;
        public int DrivewayCells;
        public int LotCells;
        public int BuildingCells;
        public int ParkCells;
        public int JunctionCells;
        public int DoorPathCells;

        /// <summary>One-line summary for the world-build stage log.</summary>
        public string Describe() =>
            "street placement grid " + CellsX + "x" + CellsZ + " cells @" +
            StreetPlacementGrid.DefaultCellSizeMeters + "m touched=" + TouchedCells +
            " rasterMs=" + RasterMilliseconds +
            " retainedMB=" + (AllocatedBytes / (1024f * 1024f)).ToString("0.0") +
            " denseMB=" + (DenseBytes / (1024f * 1024f)).ToString("0.0") +
            " roads=" + RoadCount + " junctions=" + JunctionCount + " blocks=" + BlockCount +
            " parcels=" + ParcelCount + " buildings=" + BuildingCount + " driveways=" + DrivewayCount;
    }

    /// <summary>
    ///     Rasterises a <see cref="StreetPlacementGridInput" /> once per city hub into one layered
    ///     grid. Order is load-bearing because kind is exclusive: road bands broad-to-narrow, then
    ///     junction mouths, block footpath fill, lots/park, building footprints, driveways last
    ///     (stamped only where they are not carriageway/kerb).
    /// </summary>
    public static class StreetPlacementGridBuilder
    {
        /// <summary>Extra cells around the derived bounds so a query near the edge still reads a cell.</summary>
        private const float BoundsPaddingMeters = 8f;

        public static StreetPlacementGrid Build(StreetPlacementGridInput input) => Build(input, out _);

        public static StreetPlacementGrid Build(StreetPlacementGridInput input,
            out StreetPlacementGridBuildReport report)
        {
            report = default;
            if (input == null)
                return null;

            var watch = Stopwatch.StartNew();
            var bounds = input.BoundsXZ.width > 0f && input.BoundsXZ.height > 0f
                ? input.BoundsXZ
                : DeriveBounds(input);
            var cellSize = input.CellSizeMeters > 0f
                ? input.CellSizeMeters
                : StreetPlacementGrid.DefaultCellSizeMeters;
            var grid = new StreetPlacementGrid(bounds, cellSize, BoundsPaddingMeters);

            var kerb = Mathf.Max(0f, input.KerbWidthMeters);
            var sidewalk = Mathf.Max(0f, input.SidewalkWidthMeters);

            for (var r = 0; r < input.Roads.Count; r++)
            {
                var road = input.Roads[r];
                if (road.PointsXZ == null || road.PointsXZ.Count < 2)
                    continue;
                var half = Mathf.Max(0.5f, road.CarriagewayHalfWidthMeters);
                grid.StampRoadPolyline(road.PointsXZ, half, half + kerb, half + kerb + sidewalk);
                report.RoadCount++;
            }


            for (var j = 0; j < input.Junctions.Count; j++)
            {
                var junction = input.Junctions[j];
                grid.StampFlagsDisc(junction.CenterXZ, Mathf.Max(0.5f, junction.RadiusMeters),
                    StreetGridFlags.Junction);
                report.JunctionCount++;
            }


            for (var b = 0; b < input.Blocks.Count; b++)
            {
                var block = input.Blocks[b];
                if (block.OutlineXZ == null || block.OutlineXZ.Count < 3)
                    continue;
                // The block fill is the footpath corridor between the outline and the lots.
                grid.StampKindPolygonFill(block.OutlineXZ, StreetCellKind.Sidewalk);
                report.BlockCount++;
            }


            for (var p = 0; p < input.Parcels.Count; p++)
            {
                var parcel = input.Parcels[p];
                if (parcel.BoundsXZ.width <= 0f || parcel.BoundsXZ.height <= 0f)
                    continue;
                grid.StampKindRect(parcel.BoundsXZ,
                    parcel.IsPark ? StreetCellKind.Park : StreetCellKind.Lot);
                report.ParcelCount++;
            }


            for (var b = 0; b < input.Buildings.Count; b++)
            {
                var building = input.Buildings[b];
                if (building.FootprintXZ.width > 0f && building.FootprintXZ.height > 0f)
                {
                    grid.StampKindRect(building.FootprintXZ, StreetCellKind.Building);
                    grid.StampFlagsRect(building.FootprintXZ, StreetGridFlags.BuildingFootprint);
                }
                if (building.HasDoorPath)
                    grid.StampFlagsSegment(building.DoorXZ, building.DoorPathEndXZ,
                        Mathf.Max(0f, building.DoorPathWidthMeters) * 0.5f, StreetGridFlags.DoorPath);
                report.BuildingCount++;
            }


            for (var d = 0; d < input.Driveways.Count; d++)
            {
                var driveway = input.Driveways[d];
                if (driveway.WidthMeters <= 0f)
                    continue;
                var a = driveway.StartXZ;
                var b = driveway.EndXZ;
                var dir = b - a;
                var length = dir.magnitude;
                if (length < 0.01f)
                    continue;
                var normal = new Vector2(-dir.y, dir.x) / length * (driveway.WidthMeters * 0.5f);
                var min = Vector2.Min(a, b) - new Vector2(Mathf.Abs(normal.x), Mathf.Abs(normal.y));
                var max = Vector2.Max(a, b) + new Vector2(Mathf.Abs(normal.x), Mathf.Abs(normal.y));
                var rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
                grid.StampKindRectWhere(rect, StreetCellKind.Driveway,
                    kind => kind != StreetCellKind.Carriageway && kind != StreetCellKind.Kerb);
                report.DrivewayCount++;
            }


            var counts = new int[8];
            grid.CountKindsAndFlags(counts, out var junctionCells, out var doorPathCells);
            report.CarriagewayCells = counts[(int)StreetCellKind.Carriageway];
            report.KerbCells = counts[(int)StreetCellKind.Kerb];
            report.SidewalkCells = counts[(int)StreetCellKind.Sidewalk];
            report.DrivewayCells = counts[(int)StreetCellKind.Driveway];
            report.LotCells = counts[(int)StreetCellKind.Lot];
            report.BuildingCells = counts[(int)StreetCellKind.Building];
            report.ParkCells = counts[(int)StreetCellKind.Park];
            report.JunctionCells = junctionCells;
            report.DoorPathCells = doorPathCells;
            report.CellsX = grid.CellsX;
            report.CellsZ = grid.CellsZ;
            report.TouchedCells = grid.TouchedCells;
            report.AllocatedChunks = grid.AllocatedChunks;
            report.AllocatedBytes = grid.AllocatedBytes;
            report.DenseBytes = grid.DenseBytes;
            watch.Stop();
            report.RasterMilliseconds = watch.ElapsedMilliseconds;
            return grid;
        }

        private static Rect DeriveBounds(StreetPlacementGridInput input)
        {
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);

            // A city hub's grid covers the CITY footprint, not every inter-city highway polyline the
            // network carries. When lots/blocks exist, their union is the envelope; a road outside it
            // is clipped away by the cell range, so the raster cost stays city-sized.
            var haveCity = input.Blocks.Count > 0 || input.Parcels.Count > 0 || input.Buildings.Count > 0;
            if (haveCity)
            {
                for (var b = 0; b < input.Blocks.Count; b++)
                {
                    var outline = input.Blocks[b].OutlineXZ;
                    if (outline == null)
                        continue;
                    for (var i = 0; i < outline.Count; i++)
                        Encapsulate(ref min, ref max, outline[i], 0f);
                }

                for (var p = 0; p < input.Parcels.Count; p++)
                {
                    var rect = input.Parcels[p].BoundsXZ;
                    if (rect.width <= 0f || rect.height <= 0f)
                        continue;
                    Encapsulate(ref min, ref max, new Vector2(rect.xMin, rect.yMin), 0f);
                    Encapsulate(ref min, ref max, new Vector2(rect.xMax, rect.yMax), 0f);
                }

                for (var b = 0; b < input.Buildings.Count; b++)
                {
                    var rect = input.Buildings[b].FootprintXZ;
                    if (rect.width <= 0f || rect.height <= 0f)
                        continue;
                    Encapsulate(ref min, ref max, new Vector2(rect.xMin, rect.yMin), 0f);
                    Encapsulate(ref min, ref max, new Vector2(rect.xMax, rect.yMax), 0f);
                }

                for (var j = 0; j < input.Junctions.Count; j++)
                    Encapsulate(ref min, ref max, input.Junctions[j].CenterXZ,
                        input.Junctions[j].RadiusMeters);
            }
            else
            {
                for (var r = 0; r < input.Roads.Count; r++)
                {
                    var points = input.Roads[r].PointsXZ;
                    if (points == null)
                        continue;
                    var pad = Mathf.Max(0.5f, input.Roads[r].CarriagewayHalfWidthMeters) +
                              Mathf.Max(0f, input.KerbWidthMeters) + Mathf.Max(0f, input.SidewalkWidthMeters);
                    for (var i = 0; i < points.Count; i++)
                        Encapsulate(ref min, ref max, points[i], pad);
                }
            }

            if (float.IsPositiveInfinity(min.x))
                return new Rect(0f, 0f, 64f, 64f);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static void Encapsulate(ref Vector2 min, ref Vector2 max, Vector2 point, float pad)
        {
            min.x = Mathf.Min(min.x, point.x - pad);
            min.y = Mathf.Min(min.y, point.y - pad);
            max.x = Mathf.Max(max.x, point.x + pad);
            max.y = Mathf.Max(max.y, point.y + pad);
        }
    }
}
