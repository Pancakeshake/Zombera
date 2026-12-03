// Index assigned lots once. Preserve scene order when resolving or removing residential overlaps.
using System;
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        // The default 64-bit hash XORs these two small grid coordinates, concentrating a city's cells into a few hundred chains.
        private sealed class LotCellComparer : IEqualityComparer<long>
        {
            public bool Equals(long a, long b) => a == b;
            public int GetHashCode(long key) => HashCode.Combine((int)(key >> 32), (int)key);
        }

        private readonly record struct LotBox(float X, float Z, float HalfW, float HalfD, float Yaw, float ReachX, float ReachZ);

        private int BuildSpatialIndexAndDeduplicate()
        {
            var boxes = new LotBox[_recs.Length];
            _bldgGrid.Clear();
            for (int i = 0; i < boxes.Length; i++)
            {
                float x = _recs[i].Cx + _assign[i].OffsetX, z = _recs[i].Cz + _assign[i].OffsetZ;
                long key = LotCell(x, z);
                if (!_bldgGrid.TryGetValue(key, out var bucket)) _bldgGrid[key] = bucket = new List<int>(8);
                bucket.Add(i);
                if (_recs[i].District == 0) boxes[i] = ResidentialBox(i);
            }
            int removed = 0;
            for (int i = 0; i < boxes.Length; i++)
                if (!_suppressed[i] && _recs[i].District == 0) removed += SuppressResidentialNeighbours(i, boxes);
            RemoveSuppressedLots();
            return removed;
        }

        private LotBox ResidentialBox(int i)
        {
            AssignedFootprint(i, out float x, out float z, out float hw, out float hd, out float yaw);
            float cos = MathF.Abs(MathF.Cos(yaw)), sin = MathF.Abs(MathF.Sin(yaw));
            return new(x, z, hw, hd, yaw, hw * cos + hd * sin, hw * sin + hd * cos);
        }

        private int SuppressResidentialNeighbours(int i, LotBox[] boxes)
        {
            ref readonly var a = ref boxes[i];
            int gx = (int)MathF.Floor(a.X / SpatialGridCellM), gz = (int)MathF.Floor(a.Z / SpatialGridCellM);
            int count = 0;
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!_bldgGrid.TryGetValue(GridKey(gx + dx, gz + dz), out var bucket)) continue;
                count += SuppressBucketOverlaps(bucket, i, boxes);
                if (_suppressed[i]) return count;
            }
            return count;
        }

        private int SuppressBucketOverlaps(List<int> bucket, int i, LotBox[] boxes)
        {
            ref readonly var a = ref boxes[i];
            int count = 0;
            foreach (int j in bucket)
            {
                if (j <= i || _suppressed[j] || _recs[j].District != 0) continue;
                ref readonly var b = ref boxes[j];
                if (MathF.Abs(b.X - a.X) > a.ReachX + b.ReachX + 0.001f ||
                    MathF.Abs(b.Z - a.Z) > a.ReachZ + b.ReachZ + 0.001f) continue;
                if (ObbOverlapDepthM(a.X, a.Z, a.HalfW, a.HalfD, a.Yaw, b.X, b.Z, b.HalfW, b.HalfD, b.Yaw) <= ResDedupeOverlapM) continue;
                int victim = b.HalfW * b.HalfD > a.HalfW * a.HalfD + 0.25f ? i : j;
                _suppressed[victim] = true;
                count++;
                if (victim == i) return count;
            }
            return count;
        }

        private void RemoveSuppressedLots()
        {
            for (int i = 0; i < _suppressed.Length; i++)
            {
                if (!_suppressed[i]) continue;
                long key = LotCell(_recs[i].Cx + _assign[i].OffsetX, _recs[i].Cz + _assign[i].OffsetZ);
                var bucket = _bldgGrid[key];
                bucket.Remove(i);
                if (bucket.Count == 0) _bldgGrid.Remove(key);
            }
        }

        private static long LotCell(float x, float z) =>
            GridKey((int)MathF.Floor(x / SpatialGridCellM), (int)MathF.Floor(z / SpatialGridCellM));
    }
}
