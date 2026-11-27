using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float HouseLineClearMeters = 2f;
        private const float HouseLineBucketMeters = 60f;

        private readonly struct HouseLine
        {
            public readonly Vector2 A, B;
            public HouseLine(Vector2 a, Vector2 b) { A = a; B = b; }
        }

        private sealed class HouseLineIndex
        {
            public readonly List<HouseLine> Lines = new List<HouseLine>();
            public readonly Dictionary<long, List<int>> Buckets = new Dictionary<long, List<int>>();
        }

        private static HouseLineIndex BuildHouseLineIndex(Context context)
        {
            var index = new HouseLineIndex();
            foreach (var boundary in context.Plan.Boundaries)
                AddHouseLine(index, boundary.A, boundary.B);
            foreach (var track in context.Plan.Tracks)
            {
                if (track.Points == null) continue;
                for (var i = 1; i < track.Points.Length; i++)
                    AddHouseLine(index, track.Points[i - 1], track.Points[i]);
            }
            return index;
        }

        private static void AddHouseLine(HouseLineIndex index, Vector2 a, Vector2 b)
        {
            var line = index.Lines.Count;
            index.Lines.Add(new HouseLine(a, b));
            var minX = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / HouseLineBucketMeters);
            var maxX = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / HouseLineBucketMeters);
            var minZ = Mathf.FloorToInt(Mathf.Min(a.y, b.y) / HouseLineBucketMeters);
            var maxZ = Mathf.FloorToInt(Mathf.Max(a.y, b.y) / HouseLineBucketMeters);
            for (var x = minX; x <= maxX; x++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    var key = HouseLineBucketKey(x, z);
                    if (!index.Buckets.TryGetValue(key, out var bucket))
                    {
                        bucket = new List<int>();
                        index.Buckets.Add(key, bucket);
                    }

                    bucket.Add(line);
                }
            }
        }

        private static long HouseLineBucketKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        private static bool HouseClearsLines(HouseLineIndex index, Vector2 center, Vector2 along, Vector2 away,
            float halfWidth, float halfDepth)
        {
            var reach = halfWidth + halfDepth + HouseLineClearMeters;
            var minX = Mathf.FloorToInt((center.x - reach) / HouseLineBucketMeters);
            var maxX = Mathf.FloorToInt((center.x + reach) / HouseLineBucketMeters);
            var minZ = Mathf.FloorToInt((center.y - reach) / HouseLineBucketMeters);
            var maxZ = Mathf.FloorToInt((center.y + reach) / HouseLineBucketMeters);
            for (var x = minX; x <= maxX; x++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    if (!index.Buckets.TryGetValue(HouseLineBucketKey(x, z), out var bucket))
                        continue;
                    foreach (var line in bucket)
                    {
                        if (HouseLineHits(index.Lines[line], center, along, away, halfWidth, halfDepth))
                            return false;
                    }
                }
            }
            return true;
        }

        private static bool HouseLineHits(HouseLine line, Vector2 center, Vector2 along, Vector2 away,
            float halfWidth, float halfDepth)
        {
            var u0 = Vector2.Dot(line.A - center, along);
            var v0 = Vector2.Dot(line.A - center, away);
            var u1 = Vector2.Dot(line.B - center, along);
            var v1 = Vector2.Dot(line.B - center, away);
            var width = halfWidth + HouseLineClearMeters;
            var depth = halfDepth + HouseLineClearMeters;
            var t0 = 0f;
            var t1 = 1f;
            return ClipHouseLine(-(u1 - u0), u0 + width, ref t0, ref t1) &&
                   ClipHouseLine(u1 - u0, width - u0, ref t0, ref t1) &&
                   ClipHouseLine(-(v1 - v0), v0 + depth, ref t0, ref t1) &&
                   ClipHouseLine(v1 - v0, depth - v0, ref t0, ref t1);
        }

        private static bool ClipHouseLine(float p, float q, ref float t0, ref float t1)
        {
            if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
            var t = q / p;
            if (p < 0f)
            {
                if (t > t1) return false;
                t0 = Mathf.Max(t0, t);
                return true;
            }
            if (t < t0) return false;
            t1 = Mathf.Min(t1, t);
            return true;
        }
    }
}
