using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Finds each basin's sill and the cheapest course from it to the sea, a lake or a river.</summary>
    public static partial class LakeBasinPlanner
    {
        private static bool TryFindOutlet(
            HydrologyPlan plan, Basin basin, float[] filled,
            out int insideOutlet, out int sill)
        {
            insideOutlet = -1;
            sill = -1;
            var best = float.MaxValue;
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                var x = index % plan.Width;
                var z = index / plan.Width;
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= plan.Width || nz >= plan.Height)
                        continue;
                    var ni = nz * plan.Width + nx;
                    if (basin.Indices.Contains(ni) || plan.WaterClass[ni] == WorldWaterClass.Ocean)
                        continue;
                    if (filled[ni] >= best)
                        continue;
                    best = filled[ni];
                    insideOutlet = index;
                    sill = ni;
                }
            }

            return insideOutlet >= 0 && sill >= 0;
        }

        /// <summary>
        ///     Finds the cheapest course from the sill to the sea, a lake or a river, preferring downhill and
        ///     charging for every metre climbed. A least-cost walk is used rather than a strict descent because a
        ///     flat filled surface has no descending neighbour, and a strict walk stops on the sill.
        /// </summary>
        /// <summary>
        ///     Finds the cheapest course from the sill to the sea, a lake or a river, preferring downhill and
        ///     charging for every metre climbed. A least-cost walk is used rather than a strict descent because a
        ///     flat filled surface has no descending neighbour, and a strict walk stops on the sill.
        /// </summary>
        private static readonly int[] OutletStepX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] OutletStepZ = { 0, 1, 1, 1, 0, -1, -1, -1 };

        private static bool TryRouteOutlet(
            HydrologyPlan plan,
            LandformField field,
            float[] filled,
            Basin basin,
            int insideOutlet,
            int sill,
            out Vector2[] points,
            out bool oceanMouth,
            bool[] padCells = null)
        {
            oceanMouth = false;
            var width = plan.Width;
            var count = plan.WaterClass.Length;
            var inBasin = new bool[count];
            for (var i = 0; i < basin.Indices.Count; i++)
                inBasin[basin.Indices[i]] = true;

            var dist = new float[count];
            System.Array.Fill(dist, float.PositiveInfinity);
            var prev = new int[count];
            System.Array.Fill(prev, -1);
            var pos = new int[count];
            System.Array.Fill(pos, -1);
            var heap = new int[count];
            var size = 0;
            dist[sill] = 0f;
            HeapPush(dist, heap, pos, ref size, sill);

            var target = -1;
            var popped = 0;
            while (size > 0 && popped < 800000)
            {
                var index = HeapPop(dist, heap, pos, ref size);
                popped++;
                var water = plan.WaterClass[index];
                if (water == WorldWaterClass.Ocean || water == WorldWaterClass.Lake ||
                    water == WorldWaterClass.River)
                {
                    target = index;
                    break;
                }

                var x = index % width;
                var z = index / width;
                for (var n = 0; n < 8; n++)
                {
                    var nx = x + OutletStepX[n];
                    var nz = z + OutletStepZ[n];
                    if (nx < 0 || nz < 0 || nx >= width || nz >= plan.Height)
                        continue;
                    var ni = nz * width + nx;
                    if (inBasin[ni])
                        continue;
                    var diagonal = (n & 1) != 0;
                    var step = (diagonal ? 1.4142136f : 1f) +
                               Mathf.Max(0f, filled[ni] - filled[index]) * 20f;
                    if (padCells != null && padCells[ni])
                        step += 100000f;
                    var next = dist[index] + step;
                    if (next >= dist[ni])
                        continue;
                    dist[ni] = next;
                    prev[ni] = index;
                    HeapPush(dist, heap, pos, ref size, ni);
                }
            }

            if (target < 0)
            {
                points = System.Array.Empty<Vector2>();
                return false;
            }

            oceanMouth = plan.WaterClass[target] == WorldWaterClass.Ocean;
            var reversed = new List<int>(256);
            for (var node = prev[target]; node >= 0; node = prev[node])
                reversed.Add(node);

            var path = new List<Vector2>(reversed.Count + 1)
            {
                field.CellCenterXZ(insideOutlet % width, insideOutlet / width)
            };
            for (var i = reversed.Count - 1; i >= 0; i--)
                path.Add(field.CellCenterXZ(reversed[i] % width, reversed[i] / width));

            if (path.Count < 2)
            {
                points = System.Array.Empty<Vector2>();
                return false;
            }

            points = Decimate(path);
            return points.Length >= 2;
        }

        private static void HeapPush(float[] keys, int[] heap, int[] pos, ref int size, int node)
        {
            var at = pos[node];
            if (at < 0)
            {
                at = size++;
                heap[at] = node;
                pos[node] = at;
            }

            while (at > 0)
            {
                var up = (at - 1) >> 1;
                if (Before(keys, heap[up], node))
                    break;
                heap[at] = heap[up];
                pos[heap[at]] = at;
                at = up;
            }

            heap[at] = node;
            pos[node] = at;
        }

        private static int HeapPop(float[] keys, int[] heap, int[] pos, ref int size)
        {
            var top = heap[0];
            pos[top] = -1;
            size--;
            if (size == 0)
                return top;

            var node = heap[size];
            var at = 0;
            while (true)
            {
                var left = (at << 1) + 1;
                if (left >= size)
                    break;
                var right = left + 1;
                var child = right < size && Before(keys, heap[right], heap[left]) ? right : left;
                if (Before(keys, node, heap[child]))
                    break;
                heap[at] = heap[child];
                pos[heap[at]] = at;
                at = child;
            }

            heap[at] = node;
            pos[node] = at;
            return top;
        }
    }
}
