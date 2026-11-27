using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRegionalSitePlanner
    {
        // Conservative, bounded uniform grid over the camp trail barriers. Each barrier is stored in
        // every cell its bounds cover after expansion by the largest clearance the trail search uses.
        // A query only inspects its own cell and still runs the exact segment-distance test on every
        // returned candidate. Construction never changes candidate order, and any unsupported shape
        // falls back to the original linear scan.
        private sealed class CampBarrierIndex
        {
            private const float CellSize = 32f;
            private const float CellPadding = 0.05f;
            private const int MaxCells = 262_144;
            private const long MaxEntries = 2_000_000;

            private readonly List<CampBarrier> _barriers;
            private readonly List<int>[] _cells;
            private readonly float _originX;
            private readonly float _originZ;
            private readonly float _maxClearance;
            private readonly int _width;
            private readonly int _height;
            private readonly bool _available;

            public CampBarrierIndex(List<CampBarrier> barriers, float maxClearance)
            {
                _barriers = barriers;
                _maxClearance = Mathf.Max(0f, maxClearance);
                if (barriers == null || barriers.Count == 0)
                    return;

                var minX = float.PositiveInfinity;
                var minZ = float.PositiveInfinity;
                var maxX = float.NegativeInfinity;
                var maxZ = float.NegativeInfinity;
                foreach (var barrier in barriers)
                {
                    var pad = barrier.HalfWidth + _maxClearance + CellPadding;
                    if (!IsFinite(barrier.Start.x) || !IsFinite(barrier.Start.y) ||
                        !IsFinite(barrier.End.x) || !IsFinite(barrier.End.y) || !IsFinite(barrier.HalfWidth))
                        return;
                    minX = Mathf.Min(minX, Mathf.Min(barrier.Start.x, barrier.End.x) - pad);
                    minZ = Mathf.Min(minZ, Mathf.Min(barrier.Start.y, barrier.End.y) - pad);
                    maxX = Mathf.Max(maxX, Mathf.Max(barrier.Start.x, barrier.End.x) + pad);
                    maxZ = Mathf.Max(maxZ, Mathf.Max(barrier.Start.y, barrier.End.y) + pad);
                }

                if (!IsFinite(minX) || !IsFinite(minZ) || !IsFinite(maxX) || !IsFinite(maxZ) ||
                    maxX < minX || maxZ < minZ)
                    return;

                var width = Mathf.Max(1, Mathf.CeilToInt((maxX - minX) / CellSize) + 1);
                var height = Mathf.Max(1, Mathf.CeilToInt((maxZ - minZ) / CellSize) + 1);
                if ((long)width * height > MaxCells)
                    return;

                _originX = minX;
                _originZ = minZ;
                _width = width;
                _height = height;
                _cells = new List<int>[width * height];
                var entries = 0L;
                for (var index = 0; index < barriers.Count; index++)
                {
                    entries += Insert(index, barriers[index]);
                    if (entries > MaxEntries)
                    {
                        _cells = null;
                        return;
                    }
                }
                _available = true;
            }

            public bool Clears(Vector2 point, float clearance)
            {
                if (_barriers == null || _barriers.Count == 0)
                    return true;
                if (!_available || clearance > _maxClearance)
                    return LinearClears(point, clearance);

                var x = Mathf.FloorToInt((point.x - _originX) / CellSize);
                var z = Mathf.FloorToInt((point.y - _originZ) / CellSize);
                if (x < 0 || x >= _width || z < 0 || z >= _height)
                    return LinearClears(point, clearance);
                var cell = _cells[z * _width + x];
                if (cell == null)
                    return true;
                for (var i = 0; i < cell.Count; i++)
                    if (Hits(_barriers[cell[i]], point, clearance))
                        return false;
                return true;
            }

            private int Insert(int index, CampBarrier barrier)
            {
                var pad = barrier.HalfWidth + _maxClearance + CellPadding;
                var minX = Mathf.Min(barrier.Start.x, barrier.End.x) - pad;
                var minZ = Mathf.Min(barrier.Start.y, barrier.End.y) - pad;
                var maxX = Mathf.Max(barrier.Start.x, barrier.End.x) + pad;
                var maxZ = Mathf.Max(barrier.Start.y, barrier.End.y) + pad;
                var x0 = Mathf.Clamp(Mathf.FloorToInt((minX - _originX) / CellSize), 0, _width - 1);
                var x1 = Mathf.Clamp(Mathf.FloorToInt((maxX - _originX) / CellSize), 0, _width - 1);
                var z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - _originZ) / CellSize), 0, _height - 1);
                var z1 = Mathf.Clamp(Mathf.FloorToInt((maxZ - _originZ) / CellSize), 0, _height - 1);
                var count = 0;
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var cellIndex = z * _width + x;
                    var cell = _cells[cellIndex];
                    if (cell == null)
                    {
                        cell = new List<int>(4);
                        _cells[cellIndex] = cell;
                    }
                    cell.Add(index);
                    count++;
                }
                return count;
            }

            private bool LinearClears(Vector2 point, float clearance)
            {
                foreach (var barrier in _barriers)
                    if (Hits(barrier, point, clearance))
                        return false;
                return true;
            }

            private static bool Hits(CampBarrier barrier, Vector2 point, float clearance)
            {
                var distance = barrier.HalfWidth + clearance;
                return CampDistanceToSegmentSq(point, barrier.Start, barrier.End) < distance * distance;
            }

            private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
