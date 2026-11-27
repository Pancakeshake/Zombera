// CityZonePlan.CoastFill: coastal towns grow to their sea (user seq 5909); split from Plan.cs to keep it under 500 lines.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        /// <summary>Coastal towns take the dry land between the town and a nearby sea, one ring at a time.</summary>
        private void CoastFill()
        {
            var count = _cols * _rows;
            var sea = new bool[count];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
                sea[lz * _cols + lx] = IsSeaWater(_x0 + lx, _z0 + lz);
            var toInside = EdgeDistance(_inside);
            var toSea = EdgeDistance(sea);
            var near = new bool[count];
            for (var i = 0; i < count; i++)
                near[i] = toInside[i] + toSea[i] <= _growToSea && !_water[i];
            var frontier = (bool[])_inside.Clone();
            while (Any(frontier))
            {
                var next = new bool[count];
                for (var i = 0; i < count; i++)
                    if (frontier[i])
                        MarkNeighbours(next, i);
                var added = false;
                for (var i = 0; i < count; i++)
                {
                    next[i] = next[i] && near[i] && !_inside[i];
                    added |= next[i];
                    _inside[i] |= next[i];
                }

                if (!added)
                    break;
                frontier = next;
            }
        }

        private void MarkNeighbours(bool[] target, int i)
        {
            var lz = i / _cols;
            var lx = i - lz * _cols;
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var nx = lx + dx;
                var nz = lz + dz;
                if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows)
                    continue;
                target[nz * _cols + nx] = true;
            }
        }

        private static bool Any(bool[] mask)
        {
            for (var i = 0; i < mask.Length; i++)
                if (mask[i])
                    return true;
            return false;
        }

        /// <summary>Chamfer distance to the nearest cell outside the mask, in metres.</summary>
        private float[] EdgeDistance(bool[] mask, float outside = 0f)
        {
            var count = _cols * _rows;
            var distance = new float[count];
            for (var i = 0; i < count; i++)
                distance[i] = mask[i] ? 1e9f : 0f;
            for (var pass = 0; pass < 1000; pass++)
            {
                var moved = false;
                for (var n = 0; n < count; n++)
                {
                    var i = pass % 2 == 0 ? n : count - 1 - n;
                    moved |= RelaxEdge(distance, i, outside);
                }

                if (!moved)
                    break;
            }

            return distance;
        }

        /// <summary>Distance from each cell to the nearest mask cell; cells past the plan edge are not mask.</summary>
        private float[] DistanceTo(bool[] mask)
        {
            var outside = new bool[mask.Length];
            for (var i = 0; i < mask.Length; i++)
                outside[i] = !mask[i];
            return EdgeDistance(outside, 1e9f);
        }

        private void ClearCorridor(bool[] mask, List<Vector2> points, float meters)
        {
            var r = Mathf.CeilToInt(meters / _cell);
            foreach (var point in points)
            {
                var cell = LocalCell(point);
                int lz = cell / _cols, lx = cell % _cols;
                for (var z = Mathf.Max(0, lz - r); z <= Mathf.Min(_rows - 1, lz + r); z++)
                for (var x = Mathf.Max(0, lx - r); x <= Mathf.Min(_cols - 1, lx + r); x++)
                    mask[z * _cols + x] = false;
            }
        }

        private bool RelaxEdge(float[] distance, int i, float outside)
        {
            var lz = i / _cols;
            var lx = i - lz * _cols;
            var best = distance[i];
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0)
                    continue;
                var nx = lx + dx;
                var nz = lz + dz;
                var neighbour = nx < 0 || nz < 0 || nx >= _cols || nz >= _rows
                    ? outside : distance[nz * _cols + nx];
                var step = (dx == 0 || dz == 0 ? 1f : 1.41421356f) * _cell;
                if (neighbour + step < best)
                    best = neighbour + step;
            }

            if (best >= distance[i])
                return false;
            distance[i] = best;
            return true;
        }

        private void UpdateInsideBounds()
        {
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                if (!_inside[lz * _cols + lx])
                    continue;
                var point = _ground.CellCenterXZ(_x0 + lx, _z0 + lz);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            InsideBounds = min.x > max.x ? _pad : Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }
}
