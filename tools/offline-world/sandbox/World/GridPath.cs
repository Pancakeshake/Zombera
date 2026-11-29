// GridPath.cs — grid A*, a line-of-sight test and a path-distance field. The distance field is the one
// the slice needs every world tick: frontRadiusM is the road/walk-network distance from the city centre
// to the furthest cell the outbreak front has reached, not a straight-line radius.

using System;
using System.Collections.Generic;

namespace Zombera.Sandbox.World
{
    internal sealed class PathResult
    {
        public bool Found;
        public float LengthMeters;
        public List<int> Cells = new();
    }

    internal static class GridPath
    {
        private static readonly int[] DeltaColumn = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] DeltaRow = { 0, 0, 1, -1, 1, -1, 1, -1 };

        /// <summary>A* over the walk grid. Returns the path in cell indices and its metre length.</summary>
        public static PathResult AStar(WalkGrid grid, int startCell, int goalCell)
        {
            var result = new PathResult();
            if (!grid.IsWalkable(startCell) || !grid.IsWalkable(goalCell)) return result;
            if (startCell == goalCell)
            {
                result.Found = true;
                result.Cells.Add(startCell);
                return result;
            }

            var count = grid.CellCount;
            var gScore = new float[count];
            var cameFrom = new int[count];
            var closed = new bool[count];
            for (var i = 0; i < count; i++)
            {
                gScore[i] = float.PositiveInfinity;
                cameFrom[i] = -1;
            }

            var open = new MinHeap(count);
            gScore[startCell] = 0f;
            open.Push(startCell, Heuristic(grid, startCell, goalCell));

            while (open.Count > 0)
            {
                var current = open.Pop();
                if (current == goalCell)
                {
                    result.Found = true;
                    result.LengthMeters = gScore[goalCell];
                    Reconstruct(cameFrom, goalCell, result.Cells);
                    return result;
                }

                if (closed[current]) continue;
                closed[current] = true;
                var column = current % grid.Columns;
                var row = current / grid.Columns;

                for (var n = 0; n < 8; n++)
                {
                    var nc = column + DeltaColumn[n];
                    var nr = row + DeltaRow[n];
                    if (!grid.IsWalkable(nc, nr)) continue;
                    var diagonal = n >= 4;
                    if (diagonal && (!grid.IsWalkable(column + DeltaColumn[n], row) ||
                                     !grid.IsWalkable(column, row + DeltaRow[n]))) continue;

                    var next = nr * grid.Columns + nc;
                    if (closed[next]) continue;
                    var step = diagonal ? WalkGrid.CellSizeMeters * 1.41421356f : WalkGrid.CellSizeMeters;
                    var tentative = gScore[current] + step;
                    if (tentative >= gScore[next]) continue;
                    cameFrom[next] = current;
                    gScore[next] = tentative;
                    open.Push(next, tentative + Heuristic(grid, next, goalCell));
                }
            }

            return result;
        }

        /// <summary>
        ///     Uniform-cost walk-network distance in metres from a start cell to every reachable cell.
        ///     -1 marks a cell the agent cannot reach.
        /// </summary>
        public static float[] DistanceField(WalkGrid grid, int startCell)
        {
            var count = grid.CellCount;
            var distance = new float[count];
            for (var i = 0; i < count; i++) distance[i] = -1f;
            if (!grid.IsWalkable(startCell)) return distance;

            distance[startCell] = 0f;
            var open = new MinHeap(count);
            open.Push(startCell, 0f);
            while (open.Count > 0)
            {
                var current = open.Pop();
                var column = current % grid.Columns;
                var row = current / grid.Columns;
                for (var n = 0; n < 8; n++)
                {
                    var nc = column + DeltaColumn[n];
                    var nr = row + DeltaRow[n];
                    if (!grid.IsWalkable(nc, nr)) continue;
                    var diagonal = n >= 4;
                    if (diagonal && (!grid.IsWalkable(column + DeltaColumn[n], row) ||
                                     !grid.IsWalkable(column, row + DeltaRow[n]))) continue;

                    var next = nr * grid.Columns + nc;
                    var step = diagonal ? WalkGrid.CellSizeMeters * 1.41421356f : WalkGrid.CellSizeMeters;
                    var candidate = distance[current] + step;
                    if (distance[next] >= 0f && distance[next] <= candidate) continue;
                    distance[next] = candidate;
                    open.Push(next, candidate);
                }
            }

            return distance;
        }

        /// <summary>True when the straight segment between two cell centres crosses only walkable cells.</summary>
        public static bool HasLineOfSight(WalkGrid grid, int a, int b)
        {
            var x0 = a % grid.Columns;
            var y0 = a / grid.Columns;
            var x1 = b % grid.Columns;
            var y1 = b / grid.Columns;
            var dx = Math.Abs(x1 - x0);
            var dy = Math.Abs(y1 - y0);
            var stepX = x0 < x1 ? 1 : -1;
            var stepY = y0 < y1 ? 1 : -1;
            var error = dx - dy;
            while (true)
            {
                if (!grid.IsWalkable(x0, y0)) return false;
                if (x0 == x1 && y0 == y1) return true;
                var doubled = error * 2;
                if (doubled > -dy)
                {
                    error -= dy;
                    x0 += stepX;
                }

                if (doubled < dx)
                {
                    error += dx;
                    y0 += stepY;
                }
            }
        }

        private static float Heuristic(WalkGrid grid, int from, int to)
        {
            var dx = Math.Abs(from % grid.Columns - to % grid.Columns);
            var dy = Math.Abs(from / grid.Columns - to / grid.Columns);
            var diagonal = Math.Min(dx, dy);
            var straight = Math.Max(dx, dy) - diagonal;
            return (straight + diagonal * 1.41421356f) * WalkGrid.CellSizeMeters;
        }

        private static void Reconstruct(int[] cameFrom, int goal, List<int> cells)
        {
            for (var at = goal; at >= 0; at = cameFrom[at]) cells.Add(at);
            cells.Reverse();
        }

        /// <summary>Small binary min-heap keyed by priority; duplicate pushes are tolerated.</summary>
        private sealed class MinHeap
        {
            private int[] _items;
            private float[] _keys;
            private int _count;

            public MinHeap(int capacity)
            {
                _items = new int[Math.Max(16, capacity)];
                _keys = new float[_items.Length];
            }

            public int Count => _count;

            public void Push(int item, float key)
            {
                if (_count == _items.Length)
                {
                    Array.Resize(ref _items, _items.Length * 2);
                    Array.Resize(ref _keys, _keys.Length * 2);
                }

                var index = _count++;
                _items[index] = item;
                _keys[index] = key;
                while (index > 0)
                {
                    var parent = (index - 1) >> 1;
                    if (_keys[parent] <= _keys[index]) break;
                    Swap(parent, index);
                    index = parent;
                }
            }

            public int Pop()
            {
                var result = _items[0];
                _count--;
                if (_count > 0)
                {
                    _items[0] = _items[_count];
                    _keys[0] = _keys[_count];
                    SiftDown(0);
                }

                return result;
            }

            private void SiftDown(int index)
            {
                while (true)
                {
                    var left = index * 2 + 1;
                    if (left >= _count) return;
                    var right = left + 1;
                    var smallest = right < _count && _keys[right] < _keys[left] ? right : left;
                    if (_keys[index] <= _keys[smallest]) return;
                    Swap(index, smallest);
                    index = smallest;
                }
            }

            private void Swap(int a, int b)
            {
                var item = _items[a];
                _items[a] = _items[b];
                _items[b] = item;
                var key = _keys[a];
                _keys[a] = _keys[b];
                _keys[b] = key;
            }
        }
    }
}
