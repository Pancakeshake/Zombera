// Fence piece bucketing by centre on a 32 m grid, reusing list instances from a pool across fills.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Traversal
{
    /// <summary>
    ///     Buckets pieces by centre into 32 m grid cells so the O(n^2) planner only ever sees one cell.
    ///     A run split at a cell border is acceptable: the host plans each cell independently.
    /// </summary>
    public static class FenceCellPartition
    {
        public const float CellSize = 32f;

        /// <summary>
        ///     Fills <paramref name="cells" /> with piece indices grouped by centre. Every list currently
        ///     in the dictionary is cleared and pushed back onto <paramref name="pool" /> first, so a
        ///     re-fill reuses the same list instances instead of allocating one per cell.
        /// </summary>
        public static void Fill(
            IReadOnlyList<FencePieceInput> pieces,
            Dictionary<long, List<int>> cells,
            Stack<List<int>> pool)
        {
            if (cells == null)
            {
                return;
            }

            ReleaseBuckets(cells, pool);
            cells.Clear();
            if (pieces == null)
            {
                return;
            }

            for (var i = 0; i < pieces.Count; i++)
            {
                TakeBucket(cells, CellKey(pieces[i].Center), pool).Add(i);
            }
        }

        /// <summary>Clears every bucket and returns its instance to the pool for the next fill.</summary>
        private static void ReleaseBuckets(Dictionary<long, List<int>> cells, Stack<List<int>> pool)
        {
            foreach (var pair in cells)
            {
                var bucket = pair.Value;
                if (bucket == null)
                {
                    continue;
                }

                bucket.Clear();
                if (pool != null)
                {
                    pool.Push(bucket);
                }
            }
        }

        /// <summary>Returns the bucket for <paramref name="key" />, creating or pooling one on first use.</summary>
        private static List<int> TakeBucket(Dictionary<long, List<int>> cells, long key, Stack<List<int>> pool)
        {
            if (cells.TryGetValue(key, out var bucket))
            {
                return bucket;
            }

            bucket = pool != null && pool.Count > 0 ? pool.Pop() : null;
            if (bucket == null)
            {
                bucket = new List<int>(16);
            }

            cells[key] = bucket;
            return bucket;
        }

        /// <summary>One 32 m cell key for a world position, stable across the whole map.</summary>
        public static long CellKey(Vector3 center)
        {
            return CellKey(CellOf(center.x), CellOf(center.z));
        }

        public static int CellOf(float coordinate)
        {
            return Mathf.FloorToInt(coordinate / CellSize);
        }

        public static long CellKey(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }
    }
}
