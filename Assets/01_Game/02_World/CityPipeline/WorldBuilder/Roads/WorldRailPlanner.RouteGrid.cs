using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Rail-specific A*: no per-edge slope rejection, only ocean is blocked; steep and wet ground is expensive.
    public static partial class WorldRailPlanner
    {
        // A later path must beat the first one found by a quarter flat step, so near-tie corridors don't swing (P14 R17).
        private const float RouteHysteresis = 0.25f;

        private sealed class RailRouteSearch
        {
            public readonly LandformField Landforms;
            public readonly HydrologyPlan Hydrology;
            public readonly RoadNetworkSettings Settings;
            public readonly IReadOnlyList<RoadOceanSpan> OceanSpans;
            public readonly RailCostGrid DryGrid;
            public readonly RailCostGrid BridgeGrid;
            public bool OmittedMajorLeg;

            public RailRouteSearch(LandformField field, HydrologyPlan hydrology, RoadNetworkSettings settings,
                IReadOnlyList<RoadOceanSpan> oceanSpans)
            {
                Landforms = field;
                Hydrology = hydrology;
                Settings = settings;
                OceanSpans = oceanSpans;
                DryGrid = new RailCostGrid(field, hydrology, allowBridges: false, oceanSpans: null);
                BridgeGrid = new RailCostGrid(field, hydrology, allowBridges: true, oceanSpans);
            }
        }

        private sealed class RailCostGrid
        {
            private const int MaxExpanded = 300000;
            private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
            private static readonly int[] Dz = { 0, 0, 1, -1, 1, -1, 1, -1 };

            private readonly LandformField _field;
            private readonly HydrologyPlan _hydrology;
            private readonly IReadOnlyList<RoadOceanSpan> _oceanSpans;
            private readonly bool[] _traversable;
            private readonly float[] _height;
            private readonly float[] _wet;
            private readonly float[] _steep;
            private readonly float[] _fill;
            private readonly float[] _ridge;
            public readonly int Width;
            public readonly int Height;
            public readonly float CellSizeMeters;

            public RailCostGrid(LandformField field, HydrologyPlan hydrology, bool allowBridges,
                IReadOnlyList<RoadOceanSpan> oceanSpans)
            {
                _field = field;
                _hydrology = hydrology;
                _oceanSpans = oceanSpans;
                CellSizeMeters = Mathf.Max(25f, field.CellSize * 2f);
                var size = new Vector2(field.Width * field.CellSize, field.Height * field.CellSize);
                Width = Mathf.Max(2, Mathf.FloorToInt(size.x / CellSizeMeters));
                Height = Mathf.Max(2, Mathf.FloorToInt(size.y / CellSizeMeters));
                var count = Width * Height;
                _traversable = new bool[count];
                _height = new float[count];
                _wet = new float[count];
                _steep = new float[count];
                _fill = new float[count];
                for (var z = 0; z < Height; z++)
                for (var x = 0; x < Width; x++)
                {
                    var index = z * Width + x;
                    var center = CellCenter(x, z);
                    _height[index] = LandformFieldSampling.SampleBilinear(field, center.x, center.y);
                    _traversable[index] = allowBridges
                        ? IsBridgeTraversable(center)
                        : IsDryRailPoint(field, hydrology, center, RailTrackClearance);
                    _wet[index] = IsWet(x, z) ? 1f : 0f;
                }
                // Coarse 1 km ridge height: a valley wider than the immediate neighbourhood still needs
                // a tall fill, so use the highest ground within ~1 km for the deck estimate.
                const int coarse = 2;
                var columns = (Width + coarse - 1) / coarse;
                var rows = (Height + coarse - 1) / coarse;
                var ridge = new float[columns * rows];
                Array.Fill(ridge, float.NegativeInfinity);
                for (var z = 0; z < Height; z++)
                for (var x = 0; x < Width; x++)
                {
                    var index = z * Width + x;
                    var slot = (z / coarse) * columns + x / coarse;
                    ridge[slot] = Mathf.Max(ridge[slot], _height[index]);
                }
                _ridge = new float[columns * rows];
                for (var z = 0; z < rows; z++)
                for (var x = 0; x < columns; x++)
                {
                    var highest = ridge[z * columns + x];
                    for (var dz = -4; dz <= 4; dz++)
                    for (var dx = -4; dx <= 4; dx++)
                    {
                        var nx = x + dx;
                        var nz = z + dz;
                        if (nx >= 0 && nz >= 0 && nx < columns && nz < rows)
                            highest = Mathf.Max(highest, ridge[nz * columns + nx]);
                    }
                    _ridge[z * columns + x] = highest;
                }
                for (var z = 0; z < Height; z++)
                for (var x = 0; x < Width; x++)
                {
                    var index = z * Width + x;
                    if (!_traversable[index])
                        continue;
                    var steepest = 0f;
                    for (var n = 0; n < 4; n++)
                    {
                        var nx = x + Dx[n];
                        var nz = z + Dz[n];
                        if (!Inside(nx, nz))
                            continue;
                        steepest = Mathf.Max(steepest, Mathf.Abs(_height[nz * Width + nx] - _height[index]));
                    }
                    _steep[index] = Mathf.Clamp(steepest / CellSizeMeters, 0f, 2f);
                    _fill[index] = Mathf.Max(0f, _ridge[(z / coarse) * columns + x / coarse] - _height[index]);
                }
            }

            public List<Vector2> FindPath(Vector2 start, Vector2 end, RailAvoidance avoid = null)
            {
                if (!TrySnap(start, out var startCell) || !TrySnap(end, out var endCell))
                    return null;
                if (startCell == endCell)
                    return new List<Vector2> { start, end };

                var count = Width * Height;
                var g = new float[count];
                var cameFrom = new int[count];
                var closed = new bool[count];
                Array.Fill(g, float.PositiveInfinity);
                Array.Fill(cameFrom, -1);
                var open = new MinHeap(count / 8 + 8);
                g[startCell] = 0f;
                open.Push(startCell, Heuristic(startCell, endCell));
                var expanded = 0;
                while (open.Count > 0)
                {
                    var current = open.Pop(out _);
                    if (closed[current])
                        continue;
                    if (current == endCell)
                        return Reconstruct(cameFrom, current, start, end);
                    closed[current] = true;
                    if (++expanded > MaxExpanded)
                        return null;
                    var cx = current % Width;
                    var cz = current / Width;
                    for (var n = 0; n < 8; n++)
                    {
                        var nx = cx + Dx[n];
                        var nz = cz + Dz[n];
                        if (!Inside(nx, nz))
                            continue;
                        var neighbor = nz * Width + nx;
                        if (!_traversable[neighbor] || closed[neighbor])
                            continue;
                        if (avoid != null && avoid.IsBlocked(neighbor))
                            continue;
                        var diagonal = Dx[n] != 0 && Dz[n] != 0;
                        var step = diagonal ? CellSizeMeters * 1.4142135f : CellSizeMeters;
                        var rise = _height[neighbor] - _height[current];
                        var cost = step * (1f + _wet[neighbor] * 1.2f + _steep[neighbor] * 4f) +
                                   Mathf.Abs(rise) * 1.25f;
                        var tentative = g[current] + cost;
                        if (tentative >= g[neighbor] - RouteHysteresis)
                            continue;
                        cameFrom[neighbor] = current;
                        g[neighbor] = tentative;
                        open.Push(neighbor, tentative + Heuristic(neighbor, endCell));
                    }
                }
                return null;
            }

            private List<Vector2> Reconstruct(int[] cameFrom, int current, Vector2 start, Vector2 end)
            {
                var cells = new List<Vector2>();
                while (current >= 0)
                {
                    cells.Add(CellCenter(current % Width, current / Width));
                    current = cameFrom[current];
                }
                cells.Reverse();
                cells[0] = start;
                cells[^1] = end;
                return cells;
            }

            private bool TrySnap(Vector2 point, out int cell)
            {
                var x = Mathf.FloorToInt((point.x - _field.OriginXZ.x) / CellSizeMeters);
                var z = Mathf.FloorToInt((point.y - _field.OriginXZ.y) / CellSizeMeters);
                cell = -1;
                var best = float.PositiveInfinity;
                for (var dz = -8; dz <= 8; dz++)
                for (var dx = -8; dx <= 8; dx++)
                {
                    var nx = x + dx;
                    var nz = z + dz;
                    if (!Inside(nx, nz) || !_traversable[nz * Width + nx])
                        continue;
                    var distance = dx * dx + dz * dz;
                    if (distance >= best)
                        continue;
                    best = distance;
                    cell = nz * Width + nx;
                }
                return cell >= 0;
            }

            private float Heuristic(int from, int to)
            {
                var dx = from % Width - to % Width;
                var dz = from / Width - to / Width;
                return Mathf.Sqrt(dx * dx + dz * dz) * CellSizeMeters;
            }

            private bool IsBridgeTraversable(Vector2 point) =>
                IsDryRailPoint(_field, _hydrology, point, RailTrackClearance) ||
                (TrySampleRailWater(_hydrology, point, out var water, out _) &&
                 (water.Class == WorldWaterClass.River ||
                  (water.Class == WorldWaterClass.Ocean &&
                   NearRoadOceanSpan(_oceanSpans, point, out _, RailOceanGridCorridorMeters))));

            private bool IsWet(int x, int z)
            {
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = x + dx;
                    var nz = z + dz;
                    if (!Inside(nx, nz))
                        continue;
                    var index = nz * Width + nx;
                    if (TrySampleRailWater(_hydrology, CellCenter(nx, nz), out var water, out _) &&
                        water.Class != WorldWaterClass.None)
                        return true;
                }
                return false;
            }

            private bool Inside(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Height;

            private Vector2 CellCenter(int x, int z) =>
                new(_field.OriginXZ.x + (x + 0.5f) * CellSizeMeters,
                    _field.OriginXZ.y + (z + 0.5f) * CellSizeMeters);
        }

        private sealed class MinHeap
        {
            private int[] _nodes;
            private float[] _keys;
            public int Count { get; private set; }

            public MinHeap(int capacity)
            {
                _nodes = new int[Mathf.Max(16, capacity)];
                _keys = new float[_nodes.Length];
            }

            public void Push(int node, float key)
            {
                if (Count == _nodes.Length)
                    Grow();
                var index = Count++;
                _nodes[index] = node;
                _keys[index] = key;
                while (index > 0)
                {
                    var parent = (index - 1) / 2;
                    if (!Less(index, parent))
                        break;
                    Swap(parent, index);
                    index = parent;
                }
            }

            public int Pop(out float key)
            {
                var node = _nodes[0];
                key = _keys[0];
                Count--;
                if (Count > 0)
                {
                    _nodes[0] = _nodes[Count];
                    _keys[0] = _keys[Count];
                    var index = 0;
                    while (true)
                    {
                        var left = index * 2 + 1;
                        if (left >= Count)
                            break;
                        var right = left + 1;
                        var child = right < Count && Less(right, left) ? right : left;
                        if (!Less(child, index))
                            break;
                        Swap(index, child);
                        index = child;
                    }
                }
                return node;
            }

            private bool Less(int a, int b)
            {
                var comparison = _keys[a].CompareTo(_keys[b]);
                return comparison < 0 || (comparison == 0 && _nodes[a] < _nodes[b]);
            }

            private void Swap(int a, int b)
            {
                (_nodes[a], _nodes[b]) = (_nodes[b], _nodes[a]);
                (_keys[a], _keys[b]) = (_keys[b], _keys[a]);
            }

            private void Grow()
            {
                var size = _nodes.Length * 2;
                Array.Resize(ref _nodes, size);
                Array.Resize(ref _keys, size);
            }
        }
    }
}
