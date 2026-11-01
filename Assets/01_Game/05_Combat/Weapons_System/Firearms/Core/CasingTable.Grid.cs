// CasingTable — the fixed 3x3 cell walk and the intrusive chain. Cell size == merge radius, so 9
// cells always cover the whole merge disc; the measured work is 2.5-4.7 records per landing.
using System;

namespace Zombera.Combat.Firearms
{
    public sealed partial class CasingTable
    {
        private int FindNearest(float x, float z, int cellX, int cellZ, CasingCaliber caliber, ref int ops)
        {
            var best = -1;
            var bestDistance = Radius * Radius;
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dz = -1; dz <= 1; dz++)
                {
                    var index = ScanCell(cellX + dx, cellZ + dz, x, z, caliber, ref bestDistance, ref ops);
                    if (index >= 0)
                    {
                        best = index;
                    }
                }
            }

            return best;
        }

        private int ScanCell(int cellX, int cellZ, float x, float z, CasingCaliber caliber, ref float bestDistance, ref int ops)
        {
            var bucket = Bucket(cellX, cellZ);
            var best = -1;
            for (var i = _cellHead[bucket]; i >= 0; i = _piles[i].Next)
            {
                if (_piles[i].CellX != cellX || _piles[i].CellZ != cellZ)
                {
                    continue;
                }

                ops++;
                if (_piles[i].Caliber != (byte)caliber)
                {
                    continue;
                }

                var dx = _piles[i].X - x;
                var dz = _piles[i].Z - z;
                var distance = (dx * dx) + (dz * dz);
                if (distance > bestDistance)
                {
                    continue;
                }

                bestDistance = distance;
                best = i;
            }

            return best;
        }

        /// <summary>Every pile stays a compact blob: the centroid cannot walk past the merge radius.</summary>
        private void ClampToAnchor(ref float x, ref float z, float anchorX, float anchorZ)
        {
            var dx = x - anchorX;
            var dz = z - anchorZ;
            var distance = (float)Math.Sqrt((dx * dx) + (dz * dz));
            if (distance <= Radius)
            {
                return;
            }

            x = anchorX + ((dx / distance) * Radius);
            z = anchorZ + ((dz / distance) * Radius);
        }

        private int Cell(float value) => (int)Math.Floor(value / _cellSize);

        private static int Bucket(int cellX, int cellZ) => ((cellX * 73856093) ^ (cellZ * 19349663)) & HashMask;

        private void Link(int index, int cellX, int cellZ)
        {
            var bucket = Bucket(cellX, cellZ);
            _piles[index].CellX = cellX;
            _piles[index].CellZ = cellZ;
            _piles[index].Next = _cellHead[bucket];
            _cellHead[bucket] = index;
        }

        private void Unlink(int index)
        {
            var bucket = Bucket(_piles[index].CellX, _piles[index].CellZ);
            var current = _cellHead[bucket];
            var previous = -1;
            while (current >= 0)
            {
                if (current == index)
                {
                    if (previous < 0)
                    {
                        _cellHead[bucket] = _piles[current].Next;
                    }
                    else
                    {
                        _piles[previous].Next = _piles[current].Next;
                    }

                    return;
                }

                previous = current;
                current = _piles[current].Next;
            }
        }
    }
}
