using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRegionalSitePlanner
    {
        // Conservative broad phase over the precomputed shore road bounds. It only narrows
        // which roads get the exact bounds and polyline clearance tests, so results are unchanged.
        private sealed class ShoreRoadGrid
        {
            private const float CellSize = 160f;
            private const float Safety = 0.25f;
            // Supported worlds are a few kilometres across. These caps leave a wide margin while
            // keeping malformed or extreme bounds from requesting an unbounded allocation.
            private const int MaxCells = 1_000_000;
            private const int MaxEntries = 4_000_000;
            private const int MaxRoads = 1_000_000;

            private readonly int[] _start;
            private readonly int[] _roads;
            private readonly int[] _seen;
            private readonly List<int> _near = new();
            private readonly float _originX;
            private readonly float _originZ;
            private readonly int _columns;
            private readonly int _rows;
            private readonly float _maxHalfWidth;
            private readonly bool _unavailable;
            private int _stamp;

            public ShoreRoadGrid(IReadOnlyList<RoadPolyline> roads, Rect[] bounds)
            {
                var count = bounds?.Length ?? 0;
                if (count == 0)
                {
                    _seen = Array.Empty<int>();
                    return;
                }
                if (count > MaxRoads || roads == null || roads.Count != count)
                {
                    _seen = Array.Empty<int>();
                    _unavailable = true;
                    return;
                }
                _seen = new int[count];

                if (!TryMeasure(roads, bounds, out var minX, out var minZ, out var maxX, out var maxZ,
                        out var maxHalfWidth))
                {
                    _unavailable = true;
                    return;
                }

                if (float.IsPositiveInfinity(minX))
                    return;

                _originX = minX;
                _originZ = minZ;
                _maxHalfWidth = maxHalfWidth;
                if (!TryCellCounts(maxX - minX, maxZ - minZ, out var columns, out var rows))
                {
                    _unavailable = true;
                    return;
                }

                _columns = columns;
                _rows = rows;
                var cells = new int[(int)((long)_columns * _rows)];
                if (!TryCount(roads, bounds, cells, out var total))
                {
                    _unavailable = true;
                    return;
                }

                _start = new int[cells.Length + 1];
                for (var i = 0; i < cells.Length; i++)
                    _start[i + 1] = _start[i] + cells[i];
                _roads = new int[total];
                var cursor = (int[])_start.Clone();
                for (var i = 0; i < count; i++)
                    if (IsUsable(roads[i]))
                        Fill(bounds[i], cursor, i);
            }

            public List<int> Near(Vector2 point, float clearance)
            {
                _near.Clear();
                if (_unavailable)
                    return null;
                if (_columns == 0)
                    return _near;
                if (!IsFinite(point.x) || !IsFinite(point.y))
                    return null;
                var margin = Mathf.Abs(clearance) + _maxHalfWidth + Safety;
                if (!IsFinite(margin))
                    return null;

                if (_stamp == int.MaxValue)
                {
                    Array.Clear(_seen, 0, _seen.Length);
                    _stamp = 0;
                }

                _stamp++;
                var x0 = CellX(point.x - margin);
                var x1 = CellX(point.x + margin);
                var z0 = CellZ(point.y - margin);
                var z1 = CellZ(point.y + margin);
                for (var z = z0; z <= z1; z++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var cell = z * _columns + x;
                        for (var k = _start[cell]; k < _start[cell + 1]; k++)
                        {
                            var road = _roads[k];
                            if (_seen[road] == _stamp)
                                continue;
                            _seen[road] = _stamp;
                            _near.Add(road);
                        }
                    }
                return _near;
            }

            private static bool TryMeasure(IReadOnlyList<RoadPolyline> roads, Rect[] bounds,
                out float minX, out float minZ, out float maxX, out float maxZ, out float maxHalfWidth)
            {
                minX = float.PositiveInfinity;
                minZ = float.PositiveInfinity;
                maxX = float.NegativeInfinity;
                maxZ = float.NegativeInfinity;
                maxHalfWidth = 0f;
                for (var i = 0; i < bounds.Length; i++)
                {
                    var road = roads[i];
                    if (!IsUsable(road))
                        continue;
                    var b = bounds[i];
                    if (!IsFinite(b.xMin) || !IsFinite(b.yMin) || !IsFinite(b.xMax) || !IsFinite(b.yMax) ||
                        !IsFinite(road.widthMeters) || road.widthMeters < 0f)
                        return false;
                    // A precomputed bound must at least cover the road it describes; otherwise
                    // fall back to the full scan instead of silently dropping the road.
                    var first = road.pointsXZ[0];
                    if (first.x < b.xMin || first.x > b.xMax || first.y < b.yMin || first.y > b.yMax)
                        return false;
                    minX = Mathf.Min(minX, b.xMin);
                    minZ = Mathf.Min(minZ, b.yMin);
                    maxX = Mathf.Max(maxX, b.xMax);
                    maxZ = Mathf.Max(maxZ, b.yMax);
                    maxHalfWidth = Mathf.Max(maxHalfWidth, road.widthMeters * 0.5f);
                }
                return true;
            }

            private static bool TryCellCounts(float width, float height, out int columns, out int rows)
            {
                columns = 0;
                rows = 0;
                if (!IsFinite(width) || !IsFinite(height) || width < 0f || height < 0f)
                    return false;
                var columnCount = Math.Ceiling((double)width / CellSize) + 1d;
                var rowCount = Math.Ceiling((double)height / CellSize) + 1d;
                if (columnCount > MaxCells || rowCount > MaxCells || columnCount * rowCount > MaxCells)
                    return false;
                columns = (int)columnCount;
                rows = (int)rowCount;
                return true;
            }

            private bool TryCount(IReadOnlyList<RoadPolyline> roads, Rect[] bounds, int[] cells, out int total)
            {
                total = 0;
                for (var i = 0; i < bounds.Length; i++)
                {
                    if (!IsUsable(roads[i]))
                        continue;
                    var span = Count(bounds[i], cells);
                    if (span > MaxEntries - total)
                        return false;
                    total += span;
                }
                return true;
            }

            private int Count(Rect bounds, int[] cells)
            {
                CellRange(bounds, out var x0, out var z0, out var x1, out var z1);
                for (var z = z0; z <= z1; z++)
                    for (var x = x0; x <= x1; x++)
                        cells[z * _columns + x]++;
                return (x1 - x0 + 1) * (z1 - z0 + 1);
            }

            private void Fill(Rect bounds, int[] cursor, int road)
            {
                CellRange(bounds, out var x0, out var z0, out var x1, out var z1);
                for (var z = z0; z <= z1; z++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var cell = z * _columns + x;
                        _roads[cursor[cell]++] = road;
                    }
            }

            private void CellRange(Rect bounds, out int x0, out int z0, out int x1, out int z1)
            {
                x0 = CellX(bounds.xMin);
                x1 = CellX(bounds.xMax);
                z0 = CellZ(bounds.yMin);
                z1 = CellZ(bounds.yMax);
            }

            private int CellX(float x) => Cell(x, _originX, _columns);
            private int CellZ(float z) => Cell(z, _originZ, _rows);

            private static int Cell(float value, float origin, int count)
            {
                var cell = (value - origin) / CellSize;
                if (cell <= 0f)
                    return 0;
                return cell >= count ? count - 1 : (int)cell;
            }

            private static bool IsUsable(RoadPolyline road) => road?.pointsXZ is { Count: > 0 };
            private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
