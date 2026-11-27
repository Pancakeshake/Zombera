// CityZonePlan.BayFill: land across a bridgeable bay joins the town (zoning v2 bay_fill); split from Plan.cs.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private const float MinBayPieceHectares = 15f;

        /// <summary>Dry land across a sea bay at most _bayMeters wide joins the town when it lies within
        /// _growToSea of it and no dry path already joins it.</summary>
        private void BayFill()
        {
            if (_growToSea <= 0f || _bayMeters <= 0f)
                return;
            var sea = SeaMask();
            var near = NearTown();
            var fromSea = Flood4(Dilate4(ReachableSea(sea)), near);
            var fromTown = Flood4(Dilate4(_inside), near);
            BayHectares = AddPieces(Without(fromSea, fromTown));
            UpdateInsideBounds();
        }

        /// <summary>Sea cells reached from the town through sea in at most _bayMeters of steps.</summary>
        private bool[] ReachableSea(bool[] sea)
        {
            var count = sea.Length;
            var reach = (bool[])_inside.Clone();
            var frontier = (bool[])_inside.Clone();
            var steps = Mathf.FloorToInt(_bayMeters / _cell);
            for (var step = 0; step < steps; step++)
            {
                var next = Dilate4(frontier);
                for (var i = 0; i < count; i++)
                    next[i] = next[i] && sea[i] && !reach[i];
                for (var i = 0; i < count; i++)
                    reach[i] |= next[i];
                frontier = next;
            }

            var reachSea = new bool[count];
            for (var i = 0; i < count; i++)
                reachSea[i] = reach[i] && sea[i];
            return reachSea;
        }

        /// <summary>Dry land outside the town within _growToSea of it.</summary>
        private bool[] NearTown()
        {
            var count = _inside.Length;
            var outside = new bool[count];
            for (var i = 0; i < count; i++)
                outside[i] = !_inside[i];
            var toTown = EdgeDistance(outside);
            var near = new bool[count];
            for (var i = 0; i < count; i++)
                near[i] = toTown[i] <= _growToSea && !_water[i] && !_inside[i];
            return near;
        }

        private static bool[] Without(bool[] mask, bool[] without)
        {
            var result = new bool[mask.Length];
            for (var i = 0; i < mask.Length; i++)
                result[i] = mask[i] && !without[i];
            return result;
        }

        private float AddPieces(bool[] mask)
        {
            var cellHectares = _cell * _cell / 10000f;
            var added = 0;
            foreach (var piece in Components4(mask))
            {
                if (piece.Count * cellHectares < MinBayPieceHectares)
                    continue;
                foreach (var i in piece)
                {
                    _inside[i] = true;
                    added++;
                }
            }

            return added * cellHectares;
        }

        private bool[] SeaMask()
        {
            var sea = new bool[_cols * _rows];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
                sea[lz * _cols + lx] = IsSeaLocal(lx, lz);
            return sea;
        }

        /// <summary>Four-neighbour dilation, matching the prototype's grow.</summary>
        private bool[] Dilate4(bool[] mask)
        {
            var grown = new bool[mask.Length];
            for (var lz = 0; lz < _rows; lz++)
            for (var lx = 0; lx < _cols; lx++)
                if (mask[lz * _cols + lx])
                    Mark4(grown, lz, lx);
            return grown;
        }

        private void Mark4(bool[] target, int lz, int lx)
        {
            target[lz * _cols + lx] = true;
            if (lx > 0)
                target[lz * _cols + lx - 1] = true;
            if (lx + 1 < _cols)
                target[lz * _cols + lx + 1] = true;
            if (lz > 0)
                target[(lz - 1) * _cols + lx] = true;
            if (lz + 1 < _rows)
                target[(lz + 1) * _cols + lx] = true;
        }

        /// <summary>Four-neighbour flood from seed through mask, matching the prototype's flood.</summary>
        private bool[] Flood4(bool[] seed, bool[] mask)
        {
            var grown = new bool[mask.Length];
            var frontier = new bool[mask.Length];
            for (var i = 0; i < mask.Length; i++)
            {
                if (!seed[i] || !mask[i])
                    continue;
                grown[i] = true;
                frontier[i] = true;
            }

            while (Any(frontier))
            {
                var next = Dilate4(frontier);
                var added = false;
                for (var i = 0; i < mask.Length; i++)
                {
                    next[i] = next[i] && mask[i] && !grown[i];
                    added |= next[i];
                    grown[i] |= next[i];
                }

                if (!added)
                    break;
                frontier = next;
            }

            return grown;
        }

        /// <summary>Four-neighbour connected pieces, matching the prototype's components.</summary>
        private List<List<int>> Components4(bool[] mask)
        {
            var count = mask.Length;
            var seen = new bool[count];
            var pieces = new List<List<int>>();
            for (var start = 0; start < count; start++)
            {
                if (!mask[start] || seen[start])
                    continue;
                var piece = new List<int>();
                var stack = new Stack<int>();
                seen[start] = true;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    var i = stack.Pop();
                    piece.Add(i);
                    Visit4(i, mask, seen, stack);
                }

                pieces.Add(piece);
            }

            return pieces;
        }

        private void Visit4(int i, bool[] mask, bool[] seen, Stack<int> stack)
        {
            var lz = i / _cols;
            var lx = i - lz * _cols;
            TryVisit(lz, lx - 1, mask, seen, stack);
            TryVisit(lz, lx + 1, mask, seen, stack);
            TryVisit(lz - 1, lx, mask, seen, stack);
            TryVisit(lz + 1, lx, mask, seen, stack);
        }

        private void TryVisit(int lz, int lx, bool[] mask, bool[] seen, Stack<int> stack)
        {
            if (lx < 0 || lz < 0 || lx >= _cols || lz >= _rows)
                return;
            var i = lz * _cols + lx;
            if (!mask[i] || seen[i])
                return;
            seen[i] = true;
            stack.Push(i);
        }
    }
}
