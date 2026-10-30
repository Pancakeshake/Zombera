// Per-column 16 m bucket grid for allocation-free nearby-job queries; rect jobs index by their centre.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed class JobSpatialIndex
    {
        public const float CellSize = 16f;

        private readonly Dictionary<long, List<int>>[] _buckets;
        private readonly Dictionary<int, long>[] _cellOfSlot;
        private readonly Dictionary<int, JobVec2>[] _positionOfSlot;

        public JobSpatialIndex() : this(JobColumns.Count)
        {
        }

        public JobSpatialIndex(int columnCount)
        {
            var count = columnCount < 1 ? 1 : columnCount;
            _buckets = new Dictionary<long, List<int>>[count];
            _cellOfSlot = new Dictionary<int, long>[count];
            _positionOfSlot = new Dictionary<int, JobVec2>[count];
            for (var i = 0; i < count; i++)
            {
                _buckets[i] = new Dictionary<long, List<int>>();
                _cellOfSlot[i] = new Dictionary<int, long>();
                _positionOfSlot[i] = new Dictionary<int, JobVec2>();
            }
        }

        public void Add(int columnIndex, int slot, JobVec2 center)
        {
            if (!IsColumn(columnIndex))
            {
                return;
            }

            Remove(columnIndex, slot);
            var key = CellKey(center);
            if (!_buckets[columnIndex].TryGetValue(key, out var bucket))
            {
                bucket = new List<int>(4);
                _buckets[columnIndex][key] = bucket;
            }

            bucket.Add(slot);
            _cellOfSlot[columnIndex][slot] = key;
            _positionOfSlot[columnIndex][slot] = center;
        }

        public void Remove(int columnIndex, int slot)
        {
            if (!IsColumn(columnIndex) || !_cellOfSlot[columnIndex].TryGetValue(slot, out var key))
            {
                return;
            }

            _cellOfSlot[columnIndex].Remove(slot);
            _positionOfSlot[columnIndex].Remove(slot);
            if (!_buckets[columnIndex].TryGetValue(key, out var bucket))
            {
                return;
            }

            bucket.Remove(slot);
            if (bucket.Count == 0)
            {
                _buckets[columnIndex].Remove(key);
            }
        }

        public void Move(int columnIndex, int slot, JobVec2 center) => Add(columnIndex, slot, center);

        public void QueryCircle(int columnIndex, JobVec2 center, float radius, List<int> results)
        {
            if (results == null)
            {
                return;
            }

            results.Clear();
            if (!IsColumn(columnIndex) || radius <= 0f)
            {
                return;
            }

            var limitSq = radius * radius;
            var minX = CellCoord(center.X - radius);
            var maxX = CellCoord(center.X + radius);
            var minZ = CellCoord(center.Z - radius);
            var maxZ = CellCoord(center.Z + radius);
            var buckets = _buckets[columnIndex];
            var positions = _positionOfSlot[columnIndex];

            for (var x = minX; x <= maxX; x++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    if (!buckets.TryGetValue(CellKey(x, z), out var bucket))
                    {
                        continue;
                    }

                    Collect(bucket, positions, center, limitSq, results);
                }
            }
        }

        public void Clear()
        {
            for (var i = 0; i < _buckets.Length; i++)
            {
                _buckets[i].Clear();
                _cellOfSlot[i].Clear();
                _positionOfSlot[i].Clear();
            }
        }

        private static void Collect(
            List<int> bucket,
            Dictionary<int, JobVec2> positions,
            JobVec2 center,
            float limitSq,
            List<int> results)
        {
            for (var i = 0; i < bucket.Count; i++)
            {
                var slot = bucket[i];
                if (positions.TryGetValue(slot, out var position) && position.DistanceSq(center) <= limitSq)
                {
                    results.Add(slot);
                }
            }
        }

        private bool IsColumn(int columnIndex) => (uint)columnIndex < _buckets.Length;

        private static long CellKey(JobVec2 center) =>
            CellKey(CellCoord(center.X), CellCoord(center.Z));

        private static int CellCoord(float value) => (int)Math.Floor(value / CellSize);

        private static long CellKey(int cellX, int cellZ) =>
            ((long)cellX << 32) | (uint)cellZ;
    }
}
