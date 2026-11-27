using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Raster components, anchor search and depth-weighted A*.</summary>
    public static partial class SeaLanePlanner
    {
        private static readonly int[] DirectionX = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] DirectionZ = { 0, 0, 1, -1, 1, -1, 1, -1 };

        /// <summary>Labels 4-connected deep runs and returns the size of the largest one.</summary>
        public static int BuildMainBody(bool[] deep, int width, int height, bool[] main, int[] labels, int[] queue,
            List<int> sizes)
        {
            Array.Clear(labels, 0, labels.Length);
            Array.Clear(main, 0, main.Length);
            sizes?.Clear();
            var mainLabel = 0;
            var mainSize = 0;
            var nextLabel = 0;
            for (var start = 0; start < deep.Length; start++)
            {
                if (!deep[start] || labels[start] != 0)
                    continue;
                nextLabel++;
                var head = 0;
                var tail = 0;
                queue[tail++] = start;
                labels[start] = nextLabel;
                var size = 0;
                while (head < tail)
                {
                    var node = queue[head++];
                    size++;
                    var x = node % width;
                    var z = node / width;
                    if (x > 0)
                        Visit(node - 1, nextLabel, deep, labels, queue, ref tail);
                    if (x + 1 < width)
                        Visit(node + 1, nextLabel, deep, labels, queue, ref tail);
                    if (z > 0)
                        Visit(node - width, nextLabel, deep, labels, queue, ref tail);
                    if (z + 1 < height)
                        Visit(node + width, nextLabel, deep, labels, queue, ref tail);
                }

                sizes?.Add(size);
                if (size <= mainSize)
                    continue;
                mainSize = size;
                mainLabel = nextLabel;
            }

            if (mainLabel == 0)
                return 0;
            for (var index = 0; index < deep.Length; index++)
                main[index] = labels[index] == mainLabel;
            return mainSize;
        }

        private static void Visit(int node, int label, bool[] deep, int[] labels, int[] queue, ref int tail)
        {
            if (!deep[node] || labels[node] != 0)
                return;
            labels[node] = label;
            queue[tail++] = node;
        }

        /// <summary>Nearest cell of <paramref name="mask" /> to a fractional cell coordinate.</summary>
        public static bool TryFindNearestCell(bool[] mask, int width, int height, float column, float row,
            int maxRadius, out int bestX, out int bestZ, out float squaredCells)
        {
            bestX = -1;
            bestZ = -1;
            squaredCells = float.MaxValue;
            var centerX = Mathf.RoundToInt(column);
            var centerZ = Mathf.RoundToInt(row);
            for (var radius = 0; radius <= maxRadius; radius++)
            for (var dz = -radius; dz <= radius; dz++)
            for (var dx = -radius; dx <= radius; dx++)
            {
                if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != radius)
                    continue;
                var x = centerX + dx;
                var z = centerZ + dz;
                if (x < 0 || z < 0 || x >= width || z >= height || !mask[z * width + x])
                    continue;
                var offsetX = x - column;
                var offsetZ = z - row;
                var squared = offsetX * offsetX + offsetZ * offsetZ;
                if (squared >= squaredCells)
                    continue;
                squaredCells = squared;
                bestX = x;
                bestZ = z;
            }

            return bestX >= 0;
        }

        /// <summary>8-connected A*; diagonals may not cut a corner. Returns null when no path exists.</summary>
        public static int[] FindWaterPath(bool[] navigable, float[] depth, int width, int height, int start, int goal)
        {
            var count = width * height;
            if (start < 0 || goal < 0 || start >= count || goal >= count || !navigable[start] || !navigable[goal])
                return null;

            var best = new float[count];
            Array.Fill(best, float.PositiveInfinity);
            var parent = new int[count];
            Array.Fill(parent, -1);
            var closed = new byte[count];
            var heap = new int[count];
            var heapKeys = new float[count];
            var heapIndex = new int[count];
            Array.Fill(heapIndex, -1);
            var heapCount = 0;
            var goalX = goal % width;
            var goalZ = goal / width;
            best[start] = 0f;
            HeapPush(heap, heapKeys, heapIndex, ref heapCount, start, Heuristic(start % width, start / width, goalX, goalZ));
            while (heapCount > 0)
            {
                var node = HeapPop(heap, heapKeys, heapIndex, ref heapCount, out _);
                if (closed[node] != 0)
                    continue;
                if (node == goal)
                    return Reconstruct(parent, goal);
                closed[node] = 1;
                var x = node % width;
                var z = node / width;
                for (var direction = 0; direction < 8; direction++)
                {
                    var dx = DirectionX[direction];
                    var dz = DirectionZ[direction];
                    var nx = x + dx;
                    var nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                        continue;
                    var next = nz * width + nx;
                    if (!navigable[next])
                        continue;
                    if (dx != 0 && dz != 0 && (!navigable[z * width + nx] || !navigable[nz * width + x]))
                        continue;
                    var step = dx != 0 && dz != 0 ? DiagonalStep : 1f;
                    if (depth != null)
                        step *= 1f + Mathf.Max(0f, 30f - depth[next]) / 15f;
                    var candidate = best[node] + step;
                    if (candidate >= best[next])
                        continue;
                    best[next] = candidate;
                    parent[next] = node;
                    var estimate = candidate + Heuristic(nx, nz, goalX, goalZ);
                    if (heapIndex[next] >= 0)
                        HeapDecrease(heap, heapKeys, heapIndex, next, estimate);
                    else
                        HeapPush(heap, heapKeys, heapIndex, ref heapCount, next, estimate);
                }
            }

            return null;
        }

        private static bool TryFindAnchor(HydrologyPlan water, bool[] main, Vector2 berth,
            out Vector2 anchor, out float offsetMeters, out bool hasApproach)
        {
            anchor = default;
            offsetMeters = 0f;
            hasApproach = false;
            var cell = water.CellSizeMeters;
            var column = (berth.x - water.OriginXZ.x) / cell - 0.5f;
            var row = (berth.y - water.OriginXZ.y) / cell - 0.5f;
            var radius = Mathf.CeilToInt(MaximumAnchorMeters / cell);
            if (!TryFindNearestCell(main, water.Width, water.Height, column, row, radius,
                    out var x, out var z, out var squared))
                return false;
            var offsetX = x - column;
            var offsetZ = z - row;
            offsetMeters = Mathf.Sqrt(offsetX * offsetX + offsetZ * offsetZ) * cell;
            if (offsetMeters > MaximumAnchorMeters + 0.01f)
                return false;
            anchor = new Vector2(water.OriginXZ.x + (x + 0.5f) * cell, water.OriginXZ.y + (z + 0.5f) * cell);
            hasApproach = LineIsOcean(water, berth, anchor);
            return true;
        }

        private static float Heuristic(int x, int z, int goalX, int goalZ)
        {
            var dx = Mathf.Abs(x - goalX);
            var dz = Mathf.Abs(z - goalZ);
            return Mathf.Max(dx, dz) + (DiagonalStep - 1f) * Mathf.Min(dx, dz);
        }

        private static int[] Reconstruct(int[] parent, int goal)
        {
            var length = 0;
            for (var node = goal; node >= 0; node = parent[node])
                length++;
            var path = new int[length];
            var index = length - 1;
            for (var node = goal; node >= 0; node = parent[node])
                path[index--] = node;
            return path;
        }

        private static void HeapPush(int[] heap, float[] keys, int[] index, ref int count, int node, float key)
        {
            var at = count++;
            heap[at] = node;
            keys[at] = key;
            index[node] = at;
            HeapSiftUp(heap, keys, index, at);
        }

        private static void HeapDecrease(int[] heap, float[] keys, int[] index, int node, float key)
        {
            var at = index[node];
            if (at < 0 || key >= keys[at])
                return;
            keys[at] = key;
            HeapSiftUp(heap, keys, index, at);
        }

        private static int HeapPop(int[] heap, float[] keys, int[] index, ref int count, out float key)
        {
            var root = heap[0];
            key = keys[0];
            index[root] = -1;
            count--;
            if (count <= 0)
                return root;
            heap[0] = heap[count];
            keys[0] = keys[count];
            index[heap[0]] = 0;
            HeapSiftDown(heap, keys, index, count, 0);
            return root;
        }

        private static void HeapSiftUp(int[] heap, float[] keys, int[] index, int at)
        {
            while (at > 0)
            {
                var parent = (at - 1) / 2;
                if (keys[parent] <= keys[at])
                    return;
                Swap(heap, keys, index, parent, at);
                at = parent;
            }
        }

        private static void HeapSiftDown(int[] heap, float[] keys, int[] index, int count, int at)
        {
            while (true)
            {
                var left = at * 2 + 1;
                if (left >= count)
                    return;
                var smallest = left;
                var right = left + 1;
                if (right < count && keys[right] < keys[left])
                    smallest = right;
                if (keys[at] <= keys[smallest])
                    return;
                Swap(heap, keys, index, at, smallest);
                at = smallest;
            }
        }

        private static void Swap(int[] heap, float[] keys, int[] index, int a, int b)
        {
            var node = heap[a];
            heap[a] = heap[b];
            heap[b] = node;
            var key = keys[a];
            keys[a] = keys[b];
            keys[b] = key;
            index[heap[a]] = a;
            index[heap[b]] = b;
        }
    }
}
