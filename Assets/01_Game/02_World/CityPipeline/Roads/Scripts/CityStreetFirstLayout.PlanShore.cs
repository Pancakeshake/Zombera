using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // The review's shore is the 15 m water-class contour of ocean and lake cells, with ponds under
    // 100 cells dropped. Building the street from that same contour is what keeps the two aligned.
    public static partial class CityStreetFirstLayout
    {
        // The blurred shore distance field depends only on the plan, and was rebuilt for every city.
        private const float ShoreStreetInsetMeters = 10f;
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HydrologyPlan, PlanShoreField>
            PlanShoreFields = new();

        private sealed class PlanShoreField
        {
            public int Stamp;
            public float[] Blurred;
        }

        private static List<ShoreRun> BuildPlanShoreRuns(Surface surface, HydrologyPlan plan,
            Vector2 center, float halfExtent)
        {
            if (plan?.WaterClass == null)
                return new List<ShoreRun>();
            // The stamp rebuilds the field when a stage rewrites the plan's water classes in place.
            var stamp = 17;
            foreach (var cls in plan.WaterClass)
                stamp = stamp * 31 + (int)cls;
            var cached = PlanShoreFields.GetOrCreateValue(plan);
            if (cached.Blurred == null || cached.Stamp != stamp)
            {
                cached.Blurred = BuildPlanShoreField(plan);
                cached.Stamp = stamp;
            }

            var blurred = cached.Blurred;
            var width = plan.Width;
            var height = plan.Height;
            var cell = plan.CellSizeMeters;
            // The review's shore is the half-cell contour (the waterline); the street sits a lane inland of it, on dry ground.
            var level = cell * 0.5f + ShoreStreetInsetMeters;
            var limit = halfExtent + 600f;
            var segments = new List<(Vector2 A, Vector2 B)>();
            for (var z = 0; z < height - 1; z++)
            for (var x = 0; x < width - 1; x++)
            {
                var da = blurred[z * width + x];
                var db = blurred[z * width + x + 1];
                var dc = blurred[(z + 1) * width + x + 1];
                var dd = blurred[(z + 1) * width + x];
                if ((da < level) == (db < level) && (db < level) == (dc < level) &&
                    (dc < level) == (dd < level))
                    continue;
                var points = new List<Vector2>(4);
                PlanCross(plan, level, da, db, x, z, x + 1, z, points);
                PlanCross(plan, level, db, dc, x + 1, z, x + 1, z + 1, points);
                PlanCross(plan, level, dc, dd, x + 1, z + 1, x, z + 1, points);
                PlanCross(plan, level, dd, da, x, z + 1, x, z, points);
                if (points.Count == 4)
                {
                    var middle = (da + db + dc + dd) * 0.25f;
                    if (middle > level)
                    {
                        AddPlanPair(segments, points[0], points[1], center, limit);
                        AddPlanPair(segments, points[2], points[3], center, limit);
                    }
                    else
                    {
                        AddPlanPair(segments, points[0], points[3], center, limit);
                        AddPlanPair(segments, points[1], points[2], center, limit);
                    }
                }
                else
                {
                    for (var p = 0; p + 1 < points.Count; p += 2)
                        AddPlanPair(segments, points[p], points[p + 1], center, limit);
                }
            }

            return ChainSegments(surface, segments);
        }

        private static float[] BuildPlanShoreField(HydrologyPlan plan)
        {
            var width = plan.Width;
            var height = plan.Height;
            var wet = new bool[width * height];
            for (var i = 0; i < wet.Length; i++)
            {
                var cls = plan.WaterClass[i];
                wet[i] = cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake;
            }

            var keep = new bool[wet.Length];
            var seen = new bool[wet.Length];
            var queue = new Queue<int>();
            for (var i = 0; i < wet.Length; i++)
            {
                if (!wet[i] || seen[i])
                    continue;
                var cells = new List<int>(64);
                queue.Enqueue(i);
                seen[i] = true;
                while (queue.Count > 0)
                {
                    var index = queue.Dequeue();
                    cells.Add(index);
                    var x = index % width;
                    var z = index / width;
                    for (var dz = -1; dz <= 1; dz++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = x + dx;
                        var nz = z + dz;
                        if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                            continue;
                        var next = nz * width + nx;
                        if (!wet[next] || seen[next])
                            continue;
                        seen[next] = true;
                        queue.Enqueue(next);
                    }
                }

                if (cells.Count < 100)
                    continue;
                for (var c = 0; c < cells.Count; c++)
                    keep[cells[c]] = true;
            }

            var distance = new float[wet.Length];
            for (var i = 0; i < distance.Length; i++)
                distance[i] = keep[i] ? 0f : 1e9f;
            var cell = plan.CellSizeMeters;
            var diag = cell * 1.41421f;
            for (var z = 1; z < height; z++)
            for (var x = 1; x < width; x++)
            {
                var index = z * width + x;
                var value = distance[index];
                value = Mathf.Min(value, distance[index - 1] + cell);
                value = Mathf.Min(value, distance[index - width] + cell);
                value = Mathf.Min(value, distance[index - width - 1] + diag);
                value = Mathf.Min(value, distance[index - width + 1] + diag);
                distance[index] = value;
            }

            for (var z = height - 2; z >= 0; z--)
            for (var x = width - 2; x >= 0; x--)
            {
                var index = z * width + x;
                var value = distance[index];
                value = Mathf.Min(value, distance[index + 1] + cell);
                value = Mathf.Min(value, distance[index + width] + cell);
                value = Mathf.Min(value, distance[index + width + 1] + diag);
                value = Mathf.Min(value, distance[index + width - 1] + diag);
                distance[index] = value;
            }

            var blurred = new float[distance.Length];
            for (var z = 0; z < height; z++)
            for (var x = 0; x < width; x++)
            {
                var sum = 0f;
                var count = 0;
                for (var dz = -2; dz <= 2; dz++)
                for (var dx = -2; dx <= 2; dx++)
                {
                    var nx = x + dx;
                    var nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                        continue;
                    sum += distance[nz * width + nx];
                    count++;
                }

                blurred[z * width + x] = sum / count;
            }

            return blurred;
        }

        private static void PlanCross(HydrologyPlan plan, float level, float a, float b,
            int x0, int z0, int x1, int z1, List<Vector2> points)
        {
            if ((a < level) == (b < level) || Mathf.Abs(b - a) < 1e-9f)
                return;
            var t = Mathf.Clamp01((level - a) / (b - a));
            points.Add(new Vector2(
                plan.OriginXZ.x + (x0 + t * (x1 - x0) + 0.5f) * plan.CellSizeMeters,
                plan.OriginXZ.y + (z0 + t * (z1 - z0) + 0.5f) * plan.CellSizeMeters));
        }

        private static void AddPlanPair(List<(Vector2 A, Vector2 B)> result, Vector2 a, Vector2 b,
            Vector2 center, float limit)
        {
            if (Vector2.Distance(a, b) <= 0.1f)
                return;
            if (Vector2.Distance((a + b) * 0.5f, center) > limit)
                return;
            result.Add((a, b));
        }
    }
}
