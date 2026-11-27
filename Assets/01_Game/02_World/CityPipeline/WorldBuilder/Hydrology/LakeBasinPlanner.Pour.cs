using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>R119: pad masks, the pour fill and the corridor filters, split out of the 731-line planner.</summary>
    public static partial class LakeBasinPlanner
    {
        /// <summary>Exact city-pad plateaus, so an outlet course can be charged for crossing one.</summary>
        private static bool[] BuildPadCells(
            IReadOnlyList<CityFlattenPad> cityPads, HydrologyPlan plan, LandformField field)
        {
            var cells = new bool[plan.WaterClass.Length];
            if (cityPads == null)
                return cells;
            for (var p = 0; p < cityPads.Count; p++)
            {
                var record = cityPads[p];
                if (record == null)
                    continue;
                var bounds = record.PlateauBoundsXZ;
                var x0 = Mathf.Max(0, Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize));
                var x1 = Mathf.Min(plan.Width - 1,
                    Mathf.CeilToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize));
                var z0 = Mathf.Max(0, Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize));
                var z1 = Mathf.Min(plan.Height - 1,
                    Mathf.CeilToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize));
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                    cells[z * plan.Width + x] = true;
            }

            return cells;
        }

        /// <summary>True within <see cref="PadClearanceMeters" /> of a city-pad protected cell.</summary>
        private static bool[] BuildPadClearance(HydrologyPlan plan, LandformField field)
        {
            var count = plan.WaterClass.Length;
            var near = new bool[count];
            var pad = plan.PadProtectionMask;
            if (pad == null || pad.Length == 0)
                return near;

            var radius = Mathf.Max(1, Mathf.CeilToInt(PadClearanceMeters / field.CellSize));
            var queue = new int[count];
            var distance = new int[count];
            System.Array.Fill(distance, -1);
            var head = 0;
            var tail = 0;
            for (var i = 0; i < Mathf.Min(count, pad.Length); i++)
            {
                if (!pad[i])
                    continue;
                near[i] = true;
                distance[i] = 0;
                queue[tail++] = i;
            }

            var width = plan.Width;
            var height = plan.Height;
            while (head < tail)
            {
                var index = queue[head++];
                var step = distance[index];
                if (step >= radius)
                    continue;
                var x = index % width;
                var z = index / width;
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                        continue;
                    var ni = nz * width + nx;
                    if (distance[ni] >= 0)
                        continue;
                    distance[ni] = step + 1;
                    near[ni] = true;
                    queue[tail++] = ni;
                }
            }

            return near;
        }

        /// <summary>The pour-point fill: every closed depression raised to the level it spills at.</summary>
        private static float[] PourFill(HydrologyPlan plan, LandformField field)
        {
            var width = plan.Width;
            var height = plan.Height;
            var count = width * height;
            var filled = (float[])field.WorldHeights.Clone();
            var closed = new bool[count];

            var heap = new int[count + 1];
            var size = 0;
            for (var x = 0; x < width; x++)
            {
                Seed(filled, closed, heap, ref size, x);
                Seed(filled, closed, heap, ref size, (height - 1) * width + x);
            }

            for (var z = 0; z < height; z++)
            {
                Seed(filled, closed, heap, ref size, z * width);
                Seed(filled, closed, heap, ref size, z * width + width - 1);
            }

            for (var i = 0; i < count; i++)
            {
                if (plan.WaterClass[i] == WorldWaterClass.Ocean && !closed[i])
                    Seed(filled, closed, heap, ref size, i);
            }

            while (size > 0)
            {
                var index = Pop(filled, heap, ref size);
                var x = index % width;
                var z = index / width;
                for (var n = 0; n < 4; n++)
                {
                    var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                    var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                        continue;
                    var ni = nz * width + nx;
                    if (closed[ni])
                        continue;
                    closed[ni] = true;
                    if (filled[ni] < filled[index])
                        filled[ni] = filled[index];
                    Push(filled, heap, ref size, ni);
                }
            }

            return filled;
        }

        private static void Seed(float[] filled, bool[] closed, int[] heap, ref int size, int index)
        {
            if (closed[index])
                return;
            closed[index] = true;
            Push(filled, heap, ref size, index);
        }

        private static bool Before(float[] keys, int a, int b) =>
            keys[a] < keys[b] || (keys[a] == keys[b] && a < b);

        private static void Push(float[] keys, int[] heap, ref int size, int value)
        {
            var at = size++;
            while (at > 0)
            {
                var up = (at - 1) >> 1;
                if (Before(keys, heap[up], value))
                    break;
                heap[at] = heap[up];
                at = up;
            }

            heap[at] = value;
        }

        private static int Pop(float[] keys, int[] heap, ref int size)
        {
            var top = heap[0];
            var last = heap[--size];
            if (size == 0)
                return top;

            var at = 0;
            while ((at << 1) + 1 < size)
            {
                var left = (at << 1) + 1;
                var right = left + 1;
                var child = right < size && Before(keys, heap[right], heap[left]) ? right : left;
                if (!Before(keys, heap[child], last))
                    break;
                heap[at] = heap[child];
                at = child;
            }

            heap[at] = last;
            return top;
        }

        private static bool NearRiver(HydrologyPlan plan, Vector2 point, float distance)
        {
            if (plan?.Rivers == null)
                return false;
            var limitSq = distance * distance;
            for (var r = 0; r < plan.Rivers.Length; r++)
            {
                var points = plan.Rivers[r]?.PointsXZ;
                if (points == null)
                    continue;
                for (var i = 0; i < points.Length; i++)
                    if ((points[i] - point).sqrMagnitude < limitSq)
                        return true;
            }

            return false;
        }

        /// <summary>One centroid per connected pad cluster, enough to describe every inter-settlement corridor.</summary>
        private static List<Vector2> BuildPadCentres(HydrologyPlan plan, LandformField field)
        {
            var centres = new List<Vector2>(16);
            var pad = plan.PadProtectionMask;
            if (pad == null || pad.Length == 0)
                return centres;

            var width = plan.Width;
            var height = plan.Height;
            var seen = new bool[width * height];
            var stack = new int[width * height];
            for (var i = 0; i < Mathf.Min(pad.Length, seen.Length); i++)
            {
                if (!pad[i] || seen[i])
                    continue;
                var top = 0;
                stack[top++] = i;
                seen[i] = true;
                long sx = 0, sz = 0;
                var cells = 0;
                while (top > 0)
                {
                    var index = stack[--top];
                    var x = index % width;
                    var z = index / width;
                    sx += x;
                    sz += z;
                    cells++;
                    for (var n = 0; n < 4; n++)
                    {
                        var nx = x + (n == 0 ? 1 : n == 1 ? -1 : 0);
                        var nz = z + (n == 2 ? 1 : n == 3 ? -1 : 0);
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                            continue;
                        var ni = nz * width + nx;
                        if (!pad[ni] || seen[ni])
                            continue;
                        seen[ni] = true;
                        stack[top++] = ni;
                    }
                }

                if (cells < 8)
                    continue;
                centres.Add(field.CellCenterXZ(
                    Mathf.FloorToInt(sx / (float)cells), Mathf.FloorToInt(sz / (float)cells)));
            }

            return centres;
        }

        private static bool NearCorridor(Vector2 point, List<Vector2> centres)
        {
            for (var a = 0; a < centres.Count; a++)
            {
                for (var b = a + 1; b < centres.Count; b++)
                {
                    var start = centres[a];
                    var end = centres[b];
                    var ab = end - start;
                    var t = Mathf.Clamp01(Vector2.Dot(point - start, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    if (Vector2.Distance(point, start + ab * t) < 180f)
                        return true;
                }
            }

            return false;
        }

    }
}
