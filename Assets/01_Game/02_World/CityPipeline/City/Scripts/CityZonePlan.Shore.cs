using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private void ApplyWaterAndShore()
        {
            PaintRiverBanks();
            PaintPort();
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (_water[i] && InPad(_x0 + lx, _z0 + lz))
                    _zone[i] = CityZoneKind.Water;
            }
        }

        /// <summary>Only dry land touching a river or lake becomes park; the sea coast builds instead.</summary>
        private void PaintRiverBanks()
        {
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (_inside[i] && !_water[i] && TouchesRiver(lx, lz))
                    _zone[i] = CityZoneKind.Park;
            }
        }

        private bool TouchesRiver(int lx, int lz)
        {
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
                if (IsRiverWater(_x0 + lx + dx, _z0 + lz + dz))
                    return true;
            return false;
        }

        /// <summary>The one port takes the sea coast near the highway plus 150 m of land behind it.</summary>
        private void PaintPort()
        {
            var count = _cols * _rows;
            var coast = new bool[count];
            var coastCells = 0;
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                if (_water[i] || !InPad(_x0 + lx, _z0 + lz) || !TouchesSea(i, lx, lz))
                    continue;
                coast[i] = true;
                coastCells++;
            }

            if (coastCells * _cell < 300f)
                return;
            var start = NearestCoast(coast);
            if (start < 0)
                return;
            var along = Steps(coast, start, Mathf.Max(1, Mathf.RoundToInt(300f / _cell)));
            var port = Spread(DryLand(), along, Mathf.Max(1, Mathf.RoundToInt(150f / _cell)));
            for (var i = 0; i < count; i++)
                if (port[i])
                    _zone[i] = CityZoneKind.Port;
        }

        private bool TouchesSea(int i, int lx, int lz)
        {
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
                if (IsSeaWater(_x0 + lx + dx, _z0 + lz + dz))
                    return true;
            return false;
        }

        private int NearestCoast(bool[] coast)
        {
            var best = float.MaxValue;
            var at = -1;
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                if (!coast[lz * _cols + lx])
                    continue;
                var distance = Vector2.Distance(_ground.CellCenterXZ(_x0 + lx, _z0 + lz), _highway);
                if (distance >= best)
                    continue;
                best = distance;
                at = lz * _cols + lx;
            }

            return at;
        }

        /// <summary>Eight-neighbour land BFS; hop distance stands in for metres along the coast.</summary>
        private bool[] Steps(bool[] seeds, int start, int maxSteps)
        {
            var count = _cols * _rows;
            var reached = new bool[count];
            var distance = new int[count];
            for (var i = 0; i < count; i++)
                distance[i] = -1;
            var queue = new Queue<int>();
            if (start >= 0 && seeds[start])
            {
                distance[start] = 0;
                reached[start] = true;
                queue.Enqueue(start);
            }

            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                if (distance[i] >= maxSteps)
                    continue;
                var lz = i / _cols;
                var lx = i - lz * _cols;
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = lx + dx;
                    var nz = lz + dz;
                    if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows)
                        continue;
                    var n = nz * _cols + nx;
                    if (!seeds[n] || distance[n] >= 0)
                        continue;
                    distance[n] = distance[i] + 1;
                    reached[n] = true;
                    queue.Enqueue(n);
                }
            }

            return reached;
        }

        private bool[] DryLand()
        {
            var dry = new bool[_cols * _rows];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
            {
                var i = lz * _cols + lx;
                dry[i] = !_water[i] && InPad(_x0 + lx, _z0 + lz);
            }

            return dry;
        }

        /// <summary>Eight-neighbour land BFS from every start; a hop stands in for one cell of land.</summary>
        // shortcut: hops stand in for 300 m and 150 m without diagonal weighting, upgrade if port frontage precision matters.
        private bool[] Spread(bool[] passable, bool[] starts, int maxSteps)
        {
            var count = _cols * _rows;
            var reached = new bool[count];
            var distance = new int[count];
            for (var i = 0; i < count; i++)
                distance[i] = -1;
            var queue = new Queue<int>();
            for (var i = 0; i < count; i++)
                if (starts[i])
                {
                    distance[i] = 0;
                    reached[i] = true;
                    queue.Enqueue(i);
                }

            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                if (distance[i] >= maxSteps)
                    continue;
                var lz = i / _cols;
                var lx = i - lz * _cols;
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = lx + dx;
                    var nz = lz + dz;
                    if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows)
                        continue;
                    var n = nz * _cols + nx;
                    if (!passable[n] || distance[n] >= 0)
                        continue;
                    distance[n] = distance[i] + 1;
                    reached[n] = true;
                    queue.Enqueue(n);
                }
            }

            return reached;
        }

        private bool IsSeaWater(int x, int z) =>
            IsWaterWorld(x, z) && Height(x, z) <= _seaLevel + 0.5f;

        private bool IsRiverWater(int x, int z) =>
            IsWaterWorld(x, z) && Height(x, z) > _seaLevel + 0.5f;

        private bool IsWaterWorld(int x, int z)
        {
            if (x < 0 || z < 0 || x >= _width || z >= _height)
                return false;
            if (_waterMask != null && _waterMask.Length == _width * _height)
                return _waterMask[z * _width + x] != 0;
            return _ground.WorldHeights[z * _width + x] <= _seaLevel;
        }
    }
}
