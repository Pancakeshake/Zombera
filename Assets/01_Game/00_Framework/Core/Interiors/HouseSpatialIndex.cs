// Uniform XZ hash over house world bounds (default 16 m cells): add/remove/refresh, smallest-area containment
// and radius queries. Query paths reuse per-house stamps instead of sets, so they allocate nothing after warm-up.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public sealed class HouseSpatialIndex
    {
        private readonly float _cellSize;
        private readonly Dictionary<int, HouseInstance> _houses = new(256);
        private readonly Dictionary<long, List<int>> _buckets = new(256);
        private readonly Dictionary<int, long[]> _keysByHouse = new(256);
        private int _stamp;

        public HouseSpatialIndex(float cellSize = 16f)
        {
            _cellSize = cellSize > 0f ? cellSize : 16f;
        }

        public int Count => _houses.Count;

        public void Add(HouseInstance h)
        {
            if (h == null) return;
            h.RecomputeBounds();
            if (_houses.ContainsKey(h.Id)) Detach(h.Id);
            _houses[h.Id] = h;
            Attach(h);
        }

        public bool Remove(int id)
        {
            if (!_houses.Remove(id)) return false;
            Detach(id);
            return true;
        }

        public void Refresh(HouseInstance h)
        {
            if (h == null) return;
            if (!_houses.ContainsKey(h.Id))
            {
                Add(h);
                return;
            }

            h.RecomputeBounds();
            Detach(h.Id);
            Attach(h);
        }

        public bool TryGet(int id, out HouseInstance house) => _houses.TryGetValue(id, out house);

        /// <summary>Smallest-XZ-area house containing the point at the given margin. Null when none does.</summary>
        public bool TryFindContaining(Vector3 p, float margin, out HouseInstance house, out int storey)
        {
            house = null;
            storey = 0;
            var expand = margin > 0f ? margin : 0f;
            CellRange(p.x - expand, p.z - expand, p.x + expand, p.z + expand,
                out var cx0, out var cz0, out var cx1, out var cz1);

            var stamp = NextStamp();
            var bestArea = float.MaxValue;
            for (var cx = cx0; cx <= cx1; cx++)
            for (var cz = cz0; cz <= cz1; cz++)
            {
                if (!_buckets.TryGetValue(Key(cx, cz), out var ids)) continue;
                ScanForContaining(ids, p, margin, stamp, ref house, ref storey, ref bestArea);
            }

            return house != null;
        }

        /// <summary>Writes houses whose XZ distance to their world bounds is within <paramref name="r"/>; returns the count.</summary>
        public int QueryRadius(Vector3 c, float r, HouseInstance[] results)
        {
            if (results == null || results.Length == 0) return 0;
            if (r < 0f) r = 0f;
            CellRange(c.x - r, c.z - r, c.x + r, c.z + r,
                out var cx0, out var cz0, out var cx1, out var cz1);

            var stamp = NextStamp();
            var count = 0;
            var r2 = r * r;
            for (var cx = cx0; cx <= cx1; cx++)
            for (var cz = cz0; cz <= cz1; cz++)
            {
                if (!_buckets.TryGetValue(Key(cx, cz), out var ids)) continue;
                ScanRadius(ids, c, r2, stamp, results, ref count);
                if (count == results.Length) return count;
            }

            return count;
        }

        private void ScanForContaining(List<int> ids, Vector3 p, float margin, int stamp,
            ref HouseInstance best, ref int bestStorey, ref float bestArea)
        {
            for (var i = 0; i < ids.Count; i++)
            {
                if (!_houses.TryGetValue(ids[i], out var h)) continue;
                if (h.IndexStamp == stamp) continue;
                h.IndexStamp = stamp;
                if (!h.ContainsWorld(p, margin, out var storey)) continue;

                var bounds = h.WorldBounds;
                var area = bounds.size.x * bounds.size.z;
                if (area >= bestArea) continue;
                bestArea = area;
                best = h;
                bestStorey = storey;
            }
        }

        private void ScanRadius(List<int> ids, Vector3 c, float r2, int stamp, HouseInstance[] results, ref int count)
        {
            for (var i = 0; i < ids.Count; i++)
            {
                if (count == results.Length) return;
                if (!_houses.TryGetValue(ids[i], out var h)) continue;
                if (h.IndexStamp == stamp) continue;
                h.IndexStamp = stamp;

                var bounds = h.WorldBounds;
                var dx = Mathf.Max(bounds.min.x - c.x, 0f) + Mathf.Max(c.x - bounds.max.x, 0f);
                var dz = Mathf.Max(bounds.min.z - c.z, 0f) + Mathf.Max(c.z - bounds.max.z, 0f);
                if (dx * dx + dz * dz > r2) continue;
                results[count++] = h;
            }
        }

        private void Attach(HouseInstance h)
        {
            var bounds = h.WorldBounds;
            CellRange(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z,
                out var cx0, out var cz0, out var cx1, out var cz1);

            var keys = new long[(cx1 - cx0 + 1) * (cz1 - cz0 + 1)];
            var k = 0;
            for (var cx = cx0; cx <= cx1; cx++)
            for (var cz = cz0; cz <= cz1; cz++)
            {
                var key = Key(cx, cz);
                keys[k++] = key;
                if (!_buckets.TryGetValue(key, out var list))
                {
                    list = new List<int>(4);
                    _buckets[key] = list;
                }

                list.Add(h.Id);
            }

            _keysByHouse[h.Id] = keys;
        }

        private void Detach(int id)
        {
            if (!_keysByHouse.TryGetValue(id, out var keys)) return;
            _keysByHouse.Remove(id);
            for (var i = 0; i < keys.Length; i++)
            {
                if (!_buckets.TryGetValue(keys[i], out var list)) continue;
                list.Remove(id);
                if (list.Count == 0) _buckets.Remove(keys[i]);
            }
        }

        private void CellRange(float minX, float minZ, float maxX, float maxZ,
            out int cx0, out int cz0, out int cx1, out int cz1)
        {
            cx0 = Mathf.FloorToInt(minX / _cellSize);
            cz0 = Mathf.FloorToInt(minZ / _cellSize);
            cx1 = Mathf.FloorToInt(maxX / _cellSize);
            cz1 = Mathf.FloorToInt(maxZ / _cellSize);
        }

        private static long Key(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        private int NextStamp()
        {
            if (_stamp == int.MaxValue)
            {
                _stamp = 0;
                foreach (var h in _houses.Values) h.IndexStamp = 0;
            }

            _stamp++;
            return _stamp;
        }
    }
}
