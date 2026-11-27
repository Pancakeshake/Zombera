using System;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private void ApplyReserveAndShape()
        {
            for (var i = 0; i < _zone.Length; i++)
                if (_inside[i] && !IsFixed(_zone[i]) && _steep[i] > ReserveSlope)
                    _zone[i] = CityZoneKind.Reserve;
            Tidy();
            ShapeGround();
            for (var pass = 0; pass < 2; pass++)
            {
                MarkOffGround();
                Tidy();
                ShapeGround();
            }
        }

        private void MarkOffGround()
        {
            for (var i = 0; i < _zone.Length; i++)
            {
                if (float.IsNaN(GradeOf(_zone[i])))
                    continue;
                var world = WorldIndex(i);
                if (Mathf.Abs(_shaped.WorldHeights[world] - _ground.WorldHeights[world]) > OffGroundMeters)
                {
                    _zone[i] = CityZoneKind.Reserve;
                    (_offGround ??= new bool[_zone.Length])[i] = true;
                }
            }
        }

        private void Tidy()
        {
            var minCells = Mathf.Max(1, (int)(MinPieceHectares * 10000f / (_cell * _cell)));
            var mask = new bool[_zone.Length];
            for (var i = 0; i < mask.Length; i++)
                mask[i] = _inside[i] && _zone[i] == CityZoneKind.Reserve;
            RevertSmallPieces(mask, minCells, true);
            for (var i = 0; i < mask.Length; i++)
                mask[i] = _inside[i] && !IsFixed(_zone[i]);
            RevertSmallPieces(mask, minCells, false);
        }

        /// <summary>Pieces under 2 ha go back to their planned zone, or become reserve when built.</summary>
        private void RevertSmallPieces(bool[] mask, int minCells, bool toPlanned)
        {
            var count = _zone.Length;
            var seen = new bool[count];
            var stack = new int[count];
            var piece = new int[count];
            for (var start = 0; start < count; start++)
            {
                if (!mask[start] || seen[start])
                    continue;
                var top = 0;
                var size = 0;
                stack[top++] = start;
                seen[start] = true;
                while (top > 0)
                {
                    var i = stack[--top];
                    piece[size++] = i;
                    var lz = i / _cols;
                    var lx = i - lz * _cols;
                    for (var dir = 0; dir < 4; dir++)
                    {
                        var nx = lx + (dir == 0 ? -1 : dir == 1 ? 1 : 0);
                        var nz = lz + (dir == 2 ? -1 : dir == 3 ? 1 : 0);
                        if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows)
                            continue;
                        var n = nz * _cols + nx;
                        if (!mask[n] || seen[n])
                            continue;
                        seen[n] = true;
                        stack[top++] = n;
                    }
                }

                if (size >= minCells)
                    continue;
                for (var p = 0; p < size; p++)
                    _zone[piece[p]] = toPlanned ? _planned[piece[p]] : CityZoneKind.Reserve;
            }
        }

        /// <summary>Shaped ground with dry housing zones back on the natural hill, for stamping the open cells: yards
        /// follow the slope and only pads and streets cut into it. Centres, shops and works keep their benches.</summary>
        public LandformField OpenGround()
        {
            var open = new LandformField(_width, _height, _cell, _ground.OriginXZ);
            Array.Copy(_shaped.WorldHeights, open.WorldHeights, open.WorldHeights.Length);
            for (var i = 0; i < _zone.Length; i++)
            {
                if (_water[i] || _zone[i] is not (CityZoneKind.Dense or CityZoneKind.Low or CityZoneKind.Terraced))
                    continue;
                var world = WorldIndex(i);
                open.WorldHeights[world] = _ground.WorldHeights[world];
            }
            return open;
        }

        /// <summary>Middle of the lower and upper grade-limited envelopes of the natural ground.</summary>
        private void ShapeGround()
        {
            _shaped = new LandformField(_width, _height, _cell, _ground.OriginXZ);
            Array.Copy(_ground.WorldHeights, _shaped.WorldHeights, _ground.WorldHeights.Length);
            var count = _cols * _rows;
            var lower = new float[count];
            var upper = new float[count];
            var grade = new float[count];
            for (var i = 0; i < count; i++)
            {
                grade[i] = GradeOf(_zone[i]);
                if (float.IsNaN(grade[i]))
                {
                    lower[i] = float.PositiveInfinity;
                    upper[i] = float.NegativeInfinity;
                    continue;
                }

                var height = _ground.WorldHeights[WorldIndex(i)];
                lower[i] = height;
                upper[i] = height;
            }

            for (var pass = 0; pass < 50; pass++)
            {
                var moved = 0f;
                for (var lz = 0; lz < _rows; lz++)
                for (var lx = 0; lx < _cols; lx++)
                    if (grade[lz * _cols + lx] > 0f)
                        moved = Mathf.Max(moved, Sweep(lz * _cols + lx, lx, lz, lower, upper, grade));
                for (var lz = _rows - 1; lz >= 0; lz--)
                for (var lx = _cols - 1; lx >= 0; lx--)
                    if (grade[lz * _cols + lx] > 0f)
                        moved = Mathf.Max(moved, Sweep(lz * _cols + lx, lx, lz, lower, upper, grade));
                if (moved < 0.001f)
                    break;
            }

            for (var i = 0; i < count; i++)
                if (!float.IsNaN(grade[i]))
                    _shaped.WorldHeights[WorldIndex(i)] = (lower[i] + upper[i]) * 0.5f;
        }

        /// <summary>
        ///     Neighbour cell (nx, nz) bounds cell i's envelope: inside the grid and graded. A port takes only port
        ///     neighbours, so a hill zone beside it cannot lift the 2% quay; the quay edge stands as a wall instead.
        /// </summary>
        private bool ShapesFrom(int i, int nx, int nz, float[] lower, out int n)
        {
            n = nz * _cols + nx;
            if (nx < 0 || nz < 0 || nx >= _cols || nz >= _rows || float.IsPositiveInfinity(lower[n]))
                return false;
            return _zone[i] != CityZoneKind.Port || _zone[n] == CityZoneKind.Port;
        }

        private float Sweep(int i, int lx, int lz, float[] lower, float[] upper, float[] grade)
        {
            var lo = lower[i];
            var hi = upper[i];
            var cellGrade = grade[i];
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0)
                    continue;
                if (!ShapesFrom(i, lx + dx, lz + dz, lower, out var n))
                    continue;
                var reach = (dx == 0 || dz == 0 ? _cell : 1.41421356f * _cell) * cellGrade;
                var candidate = lower[n] + reach;
                if (candidate < lo)
                    lo = candidate;
                candidate = upper[n] - reach;
                if (candidate > hi)
                    hi = candidate;
            }

            var moved = Mathf.Max(Mathf.Abs(lo - lower[i]), Mathf.Abs(hi - upper[i]));
            lower[i] = lo;
            upper[i] = hi;
            return moved;
        }
    }
}
