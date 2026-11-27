using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private static void BuildTerrain(Context context)
        {
            BuildCoarse(context);
            ComputeSlopes(context);
            DistanceToSources(context.WaterDist, context.IsWater, context.Cw, context.Ch, context.Cell);
            DistanceToSources(context.TownDist, context.IsSettled, context.Cw, context.Ch, context.Cell);
            BuildFloodplain(context);
            ClassifyCells(context);
        }

        private static void BuildCoarse(Context context)
        {
            for (var cz = 0; cz < context.Ch; cz++)
            {
                for (var cx = 0; cx < context.Cw; cx++)
                {
                    var fineZ0 = cz * context.Scale;
                    var fineX0 = cx * context.Scale;
                    var fineZ1 = Mathf.Min(fineZ0 + context.Scale, context.In.Height);
                    var fineX1 = Mathf.Min(fineX0 + context.Scale, context.In.Width);
                    var sum = 0f;
                    var count = 0;
                    var water = false;
                    var settled = false;
                    byte cover = 0;
                    for (var z = fineZ0; z < fineZ1; z++)
                    {
                        var row = z * context.In.Width;
                        for (var x = fineX0; x < fineX1; x++)
                        {
                            var fine = row + x;
                            sum += context.In.Heights[fine];
                            count++;
                            water |= context.In.Water != null && context.In.Water[fine];
                            settled |= context.In.Settled != null && context.In.Settled[fine];
                            if (context.In.Cover != null && context.In.Cover[fine] > cover)
                                cover = context.In.Cover[fine];
                        }
                    }

                    var index = cz * context.Cw + cx;
                    context.H[index] = count > 0 ? sum / count : 0f;
                    context.IsWater[index] = water;
                    context.IsSettled[index] = settled;
                    context.Cover[index] = cover;
                }
            }
        }

        private static void ComputeSlopes(Context context)
        {
            for (var z = 0; z < context.Ch; z++)
            {
                var z0 = Mathf.Max(0, z - 1);
                var z1 = Mathf.Min(context.Ch - 1, z + 1);
                for (var x = 0; x < context.Cw; x++)
                {
                    var x0 = Mathf.Max(0, x - 1);
                    var x1 = Mathf.Min(context.Cw - 1, x + 1);
                    var dx = x1 > x0
                        ? (context.H[z * context.Cw + x1] - context.H[z * context.Cw + x0]) /
                          ((x1 - x0) * context.Cell)
                        : 0f;
                    var dz = z1 > z0
                        ? (context.H[z1 * context.Cw + x] - context.H[z0 * context.Cw + x]) /
                          ((z1 - z0) * context.Cell)
                        : 0f;
                    context.Slope[z * context.Cw + x] =
                        Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
                }
            }
        }

        private static void DistanceToSources(float[] distance, bool[] source, int width, int height, float cell)
        {
            var count = width * height;
            for (var i = 0; i < count; i++)
                distance[i] = source[i] ? 0f : float.PositiveInfinity;
            var diagonal = cell * 1.41421356f;
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = z * width + x;
                    if (x > 0)
                        Relax(distance, i, i - 1, cell);
                    if (z > 0)
                    {
                        Relax(distance, i, i - width, cell);
                        if (x > 0)
                            Relax(distance, i, i - width - 1, diagonal);
                        if (x + 1 < width)
                            Relax(distance, i, i - width + 1, diagonal);
                    }
                }
            }

            for (var z = height - 1; z >= 0; z--)
            {
                for (var x = width - 1; x >= 0; x--)
                {
                    var i = z * width + x;
                    if (x + 1 < width)
                        Relax(distance, i, i + 1, cell);
                    if (z + 1 < height)
                    {
                        Relax(distance, i, i + width, cell);
                        if (x > 0)
                            Relax(distance, i, i + width - 1, diagonal);
                        if (x + 1 < width)
                            Relax(distance, i, i + width + 1, diagonal);
                    }
                }
            }
        }

        private static void Relax(float[] distance, int target, int source, float weight)
        {
            var candidate = distance[source] + weight;
            if (candidate < distance[target])
                distance[target] = candidate;
        }

        private static void BuildFloodplain(Context context)
        {
            var count = context.Cw * context.Ch;
            var steps = new int[count];
            var bank = new float[count];
            for (var i = 0; i < count; i++)
                steps[i] = -1;
            var reach = Mathf.Max(1, Mathf.CeilToInt(1.5f * (context.Set.FloodplainReachMeters + context.Cell) / context.Cell)); // 4-way steps: a diamond must hold the circle
            var queue = new Queue<int>();
            for (var i = 0; i < count; i++)
            {
                if (!context.IsWater[i])
                    continue;
                steps[i] = 0;
                bank[i] = BankHeight(context, i);
                queue.Enqueue(i);
            }

            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var step = steps[index];
                if (step >= reach)
                    continue;
                var x = index % context.Cw;
                var z = index / context.Cw;
                ExpandFloodplain(context, queue, steps, bank, index, x, z, step);
            }

            for (var i = 0; i < count; i++)
            {
                if (steps[i] <= 0)
                    continue;
                // + one cell: a building corner can sit a cell nearer the water than its cell centre.
                if (context.WaterDist[i] <= context.Set.FloodplainReachMeters + context.Cell &&
                    context.H[i] - bank[i] < context.Set.FloodplainRiseMeters)
                    context.Floodplain[i] = true;
            }
        }

        // The bank is the highest ground beside a water cell, so a gorge's far side is not counted as dry.
        private static float BankHeight(Context context, int index)
        {
            int x = index % context.Cw, z = index / context.Cw;
            var bank = context.H[index];
            for (var dz = -1; dz <= 1; dz++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx >= 0 && nz >= 0 && nx < context.Cw && nz < context.Ch)
                        bank = Mathf.Max(bank, context.H[nz * context.Cw + nx]);
                }
            }

            return bank;
        }

        // The floodplain BFS keeps only the nearest water's bank; a building corner must also clear every
        // other water within reach (a higher stream behind a deep river).
        private static bool FloodClear(Context context, Vector2 point, int cell)
        {
            var reach = context.Set.FloodplainReachMeters + context.Cell;
            var radius = Mathf.CeilToInt(reach / context.Cell);
            int cx = cell % context.Cw, cz = cell / context.Cw;
            for (var z = Mathf.Max(0, cz - radius); z <= Mathf.Min(context.Ch - 1, cz + radius); z++)
            {
                for (var x = Mathf.Max(0, cx - radius); x <= Mathf.Min(context.Cw - 1, cx + radius); x++)
                {
                    var index = z * context.Cw + x;
                    if (context.IsWater[index] && (CellCenter(context, index) - point).sqrMagnitude <= reach * reach &&
                        context.H[cell] - BankHeight(context, index) < context.Set.FloodplainRiseMeters)
                        return false;
                }
            }

            return true;
        }

        // Building corners are checked on the fine grid: the coarse slope smooths out short steep banks.
        private static bool FineSlopeOk(Context context, Vector2 point)
        {
            var input = context.In;
            var x = Mathf.Clamp(Mathf.FloorToInt((point.x - input.OriginXZ.x) / input.CellSize), 1, input.Width - 3);
            var z = Mathf.Clamp(Mathf.FloorToInt((point.y - input.OriginXZ.y) / input.CellSize), 1, input.Height - 3);
            // The four cells around the point, as a bilinear sample would blend them.
            return FineSlope(input, x, z) <= context.Set.BuildSlopeDeg && FineSlope(input, x + 1, z) <= context.Set.BuildSlopeDeg &&
                   FineSlope(input, x, z + 1) <= context.Set.BuildSlopeDeg && FineSlope(input, x + 1, z + 1) <= context.Set.BuildSlopeDeg;
        }

        private static float FineSlope(CountrysideInput input, int x, int z)
        {
            var row = z * input.Width;
            var gx = (input.Heights[row + x + 1] - input.Heights[row + x - 1]) / (2f * input.CellSize);
            var gz = (input.Heights[row + input.Width + x] - input.Heights[row - input.Width + x]) / (2f * input.CellSize);
            return Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz)) * Mathf.Rad2Deg;
        }

        private static void ExpandFloodplain(Context context, Queue<int> queue, int[] steps, float[] bank,
            int index, int x, int z, int step)
        {
            VisitFloodplain(context, queue, steps, bank, index, x - 1, z, step);
            VisitFloodplain(context, queue, steps, bank, index, x + 1, z, step);
            VisitFloodplain(context, queue, steps, bank, index, x, z - 1, step);
            VisitFloodplain(context, queue, steps, bank, index, x, z + 1, step);
        }

        private static void VisitFloodplain(Context context, Queue<int> queue, int[] steps, float[] bank,
            int from, int x, int z, int step)
        {
            if (x < 0 || z < 0 || x >= context.Cw || z >= context.Ch)
                return;
            var index = z * context.Cw + x;
            if (context.IsWater[index])
                return;
            if (steps[index] >= 0)
            {
                // Same ring: keep the highest bank, so the plain is judged from the highest nearby water.
                if (steps[index] == step + 1)
                    bank[index] = Mathf.Max(bank[index], bank[from]);
                return;
            }

            steps[index] = step + 1;
            bank[index] = bank[from];
            queue.Enqueue(index);
        }

        private static void ClassifyCells(Context context)
        {
            for (var i = 0; i < context.Blocked.Length; i++)
            {
                var blocked = HardBlocked(context, i) || context.Slope[i] > 25f;
                context.Blocked[i] = blocked;
                context.Eligible[i] = !blocked && context.Slope[i] <= context.Set.MaxFarmSlopeDeg;
            }

            FillSteepSpecks(context);
        }

        private static void BuildRoads(Context context)
        {
            if (context.In.Roads == null)
                return;
            context.Roads.AddRange(context.In.Roads);
            context.Roads.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var road in context.Roads)
            {
                if (road.Points == null || road.Points.Length < 2)
                    continue;
                for (var i = 0; i < road.Points.Length - 1; i++)
                {
                    var a = road.Points[i];
                    var b = road.Points[i + 1];
                    if ((b - a).sqrMagnitude < 0.0001f)
                        continue;
                    context.Segments.Add(new Segment
                    {
                        RoadId = road.Id,
                        Rank = road.Rank,
                        HalfWidth = Mathf.Max(0f, road.WidthMeters) * 0.5f,
                        A = a,
                        B = b
                    });
                }
            }

            for (var i = 0; i < context.Segments.Count; i++)
            {
                AddToBuckets(context, i);
                StampRoadCells(context, context.Segments[i]);
            }
        }

        private static void AddToBuckets(Context context, int index)
        {
            var segment = context.Segments[index];
            var min = Vector2.Min(segment.A, segment.B);
            var max = Vector2.Max(segment.A, segment.B);
            var x0 = BucketX(context, min.x);
            var x1 = BucketX(context, max.x);
            var z0 = BucketZ(context, min.y);
            var z1 = BucketZ(context, max.y);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                    context.Buckets[z * context.BucketW + x].Add(index);
            }
        }

        private static int BucketX(Context context, float worldX) =>
            Mathf.Clamp(Mathf.FloorToInt((worldX - context.In.OriginXZ.x) / context.BucketSize),
                0, context.BucketW - 1);

        private static int BucketZ(Context context, float worldZ) =>
            Mathf.Clamp(Mathf.FloorToInt((worldZ - context.In.OriginXZ.y) / context.BucketSize),
                0, context.BucketH - 1);

        private static void StampRoadCells(Context context, Segment segment)
        {
            // Half a cell: a 6 m road must mark every 30 m cell it crosses, or fields run over it.
            var margin = segment.HalfWidth + 0.5f * context.Cell;
            var min = Vector2.Min(segment.A, segment.B);
            var max = Vector2.Max(segment.A, segment.B);
            var x0 = Mathf.Max(0, Mathf.FloorToInt((min.x - context.In.OriginXZ.x - margin) / context.Cell));
            var x1 = Mathf.Min(context.Cw - 1,
                Mathf.CeilToInt((max.x - context.In.OriginXZ.x + margin) / context.Cell));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((min.y - context.In.OriginXZ.y - margin) / context.Cell));
            var z1 = Mathf.Min(context.Ch - 1,
                Mathf.CeilToInt((max.y - context.In.OriginXZ.y + margin) / context.Cell));
            var limit = margin * margin;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var index = z * context.Cw + x;
                    if (DistanceSqToSegment(CellCenter(context, index), segment.A, segment.B) <= limit)
                        context.RoadCell[index] = true;
                }
            }
        }

        /// <summary>True when point is at least width/2 + extra from every road segment.</summary>
        private static bool ClearsRoads(Context context, Vector2 point, float extra)
        {
            var margin = 0f;
            foreach (var segment in context.Segments)
                margin = Mathf.Max(margin, segment.HalfWidth + extra);
            if (margin <= 0f)
                return true;
            var radius = Mathf.CeilToInt(margin / context.BucketSize) + 1;
            var bx = BucketX(context, point.x);
            var bz = BucketZ(context, point.y);
            for (var dz = -radius; dz <= radius; dz++)
            {
                var z = bz + dz;
                if (z < 0 || z >= context.BucketH)
                    continue;
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var x = bx + dx;
                    if (x < 0 || x >= context.BucketW)
                        continue;
                    if (!ClearsBucket(context, context.Buckets[z * context.BucketW + x], point, extra))
                        return false;
                }
            }

            return true;
        }

        private static bool ClearsBucket(Context context, List<int> bucket, Vector2 point, float extra)
        {
            foreach (var index in bucket)
            {
                var segment = context.Segments[index];
                var clear = segment.HalfWidth + extra;
                if (DistanceSqToSegment(point, segment.A, segment.B) < clear * clear)
                    return false;
            }

            return true;
        }
    }
}
