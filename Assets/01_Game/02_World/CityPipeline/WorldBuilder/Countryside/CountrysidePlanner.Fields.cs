using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private sealed class FieldInfo
        {
            public int Id;
            public int Farm;
            public int Cells;
            public Vector2 CentroidSum;
            public float SlopeSum;
            public int ForestCells;
            public float MinYardDistance;
        }

        private static void BuildTerritories(Context context)
        {
            if (context.Farms.Count == 0)
                return;
            var count = context.Cw * context.Ch;
            var distance = new int[count];
            for (var i = 0; i < count; i++)
                distance[i] = -1;
            var queue = new Queue<int>();
            foreach (var farm in context.Farms)
            {
                foreach (var cell in farm.YardCells)
                {
                    if (context.FarmOf[cell] >= 0)
                        continue;
                    context.FarmOf[cell] = farm.Id;
                    distance[cell] = 0;
                    queue.Enqueue(cell);
                }
            }

            var reach = Mathf.Max(1, Mathf.FloorToInt(context.Set.FarmReachMeters / context.Cell));
            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                if (distance[index] >= reach)
                    continue;
                var x = index % context.Cw;
                var z = index / context.Cw;
                ExpandTerritory(context, queue, distance, index, x - 1, z);
                ExpandTerritory(context, queue, distance, index, x + 1, z);
                ExpandTerritory(context, queue, distance, index, x, z - 1);
                ExpandTerritory(context, queue, distance, index, x, z + 1);
            }

            // Farms span the roads they grow across; the road cells themselves stay unfarmed.
            for (var i = 0; i < count; i++)
            {
                if (context.RoadCell[i])
                    context.FarmOf[i] = -1;
            }
        }

        private static void ExpandTerritory(Context context, Queue<int> queue, int[] distance,
            int from, int x, int z)
        {
            if (x < 0 || z < 0 || x >= context.Cw || z >= context.Ch)
                return;
            var index = z * context.Cw + x;
            if (context.FarmOf[index] >= 0 || !context.Eligible[index])
                return;
            context.FarmOf[index] = context.FarmOf[from];
            distance[index] = distance[from] + 1;
            queue.Enqueue(index);
        }

        private static void BuildFields(Context context)
        {
            AccumulateFarmSlopes(context);
            foreach (var farm in context.Farms)
                PrepareFarmFrame(context, farm);
            PrecomputeFieldKeys(context);
            var infos = new List<FieldInfo>();
            for (var i = 0; i < context.FarmOf.Length; i++)
            {
                if (context.FarmOf[i] >= 0 && context.FieldOf[i] < 0 && !context.YardCell[i])
                    BuildFieldComponent(context, i, infos);
            }

            MergeSliverFields(context, infos);
            ClassifyFields(context, infos);
            BuildFringePaddocks(context);
            FillUse(context);
        }

        private static void AccumulateFarmSlopes(Context context)
        {
            foreach (var farm in context.Farms)
            {
                farm.Cells = 0;
                farm.MeanSlope = 0f;
                farm.GradX = 0f;
                farm.GradZ = 0f;
            }

            for (var i = 0; i < context.FarmOf.Length; i++)
            {
                var id = context.FarmOf[i];
                if (id < 0)
                    continue;
                var farm = context.Farms[id];
                farm.Cells++;
                farm.MeanSlope += context.Slope[i];
                farm.GradX += GradientX(context, i);
                farm.GradZ += GradientZ(context, i);
            }

            foreach (var farm in context.Farms)
            {
                if (farm.Cells <= 0)
                    continue;
                farm.MeanSlope /= farm.Cells;
                farm.GradX /= farm.Cells;
                farm.GradZ /= farm.Cells;
            }
        }

        private static float GradientX(Context context, int index)
        {
            var x = index % context.Cw;
            var z = index / context.Cw;
            var x0 = Mathf.Max(0, x - 1);
            var x1 = Mathf.Min(context.Cw - 1, x + 1);
            if (x1 <= x0)
                return 0f;
            return (context.H[z * context.Cw + x1] - context.H[z * context.Cw + x0]) /
                   ((x1 - x0) * context.Cell);
        }

        private static float GradientZ(Context context, int index)
        {
            var x = index % context.Cw;
            var z = index / context.Cw;
            var z0 = Mathf.Max(0, z - 1);
            var z1 = Mathf.Min(context.Ch - 1, z + 1);
            if (z1 <= z0)
                return 0f;
            return (context.H[z1 * context.Cw + x] - context.H[z0 * context.Cw + x]) /
                   ((z1 - z0) * context.Cell);
        }

        private static void PrepareFarmFrame(Context context, Farm farm)
        {
            var seed = context.In.Seed;
            farm.FieldWidth = Mathf.Lerp(context.Set.FieldWidthMin, context.Set.FieldWidthMax,
                Hash01(seed, farm.Id, 1, 7));
            farm.FieldDepth = Mathf.Lerp(context.Set.FieldDepthMin, context.Set.FieldDepthMax,
                Hash01(seed, farm.Id, 2, 8));
            if (farm.MeanSlope <= 4f)
                return;
            var gradient = new Vector2(farm.GradX, farm.GradZ);
            if (gradient.magnitude < 1e-4f)
                return;
            var along = Normalize(new Vector2(-gradient.y, gradient.x));
            var away = Perp(along);
            if (Vector2.Dot(away, farm.V) < 0f)
                away = -away;
            farm.U = along;
            farm.V = away;
        }

        private static void PrecomputeFieldKeys(Context context)
        {
            for (var i = 0; i < context.FarmOf.Length; i++)
            {
                var id = context.FarmOf[i];
                if (id >= 0)
                    context.FieldKey[i] = FieldKeyFor(context, context.Farms[id], CellCenter(context, i));
            }
        }

        private static long FieldKeyFor(Context context, Farm farm, Vector2 point)
        {
            var offset = point - farm.RoadPoint;
            var u = Vector2.Dot(offset, farm.U);
            var v = Vector2.Dot(offset, farm.V);
            var column = Mathf.FloorToInt(u / farm.FieldWidth);
            var columnOffset = Hash01(context.In.Seed, farm.Id, column, 9) * farm.FieldDepth;
            var row = Mathf.FloorToInt((v + columnOffset) / farm.FieldDepth);
            return ((long)(column & 0x3FFFFF) << 22) ^ (long)(row & 0x3FFFFF);
        }

        private static void BuildFieldComponent(Context context, int start, List<FieldInfo> infos)
        {
            var farmId = context.FarmOf[start];
            var farm = context.Farms[farmId];
            var key = context.FieldKey[start];
            var fieldId = infos.Count;
            var info = new FieldInfo
            {
                Id = fieldId,
                Farm = farmId,
                MinYardDistance = float.MaxValue
            };
            var queue = new Queue<int>();
            context.FieldOf[start] = fieldId;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var point = CellCenter(context, index);
                info.Cells++;
                info.CentroidSum += point;
                info.SlopeSum += context.Slope[index];
                if (context.Cover[index] == 1)
                    info.ForestCells++;
                info.MinYardDistance = Mathf.Min(info.MinYardDistance,
                    Vector2.Distance(point, farm.Center));
                var x = index % context.Cw;
                var z = index / context.Cw;
                AddFieldCell(context, queue, fieldId, farmId, key, x - 1, z);
                AddFieldCell(context, queue, fieldId, farmId, key, x + 1, z);
                AddFieldCell(context, queue, fieldId, farmId, key, x, z - 1);
                AddFieldCell(context, queue, fieldId, farmId, key, x, z + 1);
            }

            infos.Add(info);
        }

        private static void AddFieldCell(Context context, Queue<int> queue, int fieldId, int farmId,
            long key, int x, int z)
        {
            if (x < 0 || z < 0 || x >= context.Cw || z >= context.Ch)
                return;
            var index = z * context.Cw + x;
            if (context.FarmOf[index] != farmId || context.FieldOf[index] >= 0 || context.YardCell[index] ||
                context.FieldKey[index] != key)
                return;
            context.FieldOf[index] = fieldId;
            queue.Enqueue(index);
        }

        private static void ClassifyFields(Context context, List<FieldInfo> infos)
        {
            foreach (var info in infos)
            {
                var use = ClassifyField(context, info);
                if (use == CountrysideUse.Orchard)
                    context.Farms[info.Farm].HasOrchard = true;
                context.Plan.Fields.Add(new CountrysideField
                {
                    Id = info.Id,
                    Farm = info.Farm,
                    Use = use,
                    AreaM2 = info.Cells * context.Cell * context.Cell,
                    Centroid = info.CentroidSum / info.Cells
                });
            }
        }

        private static CountrysideUse ClassifyField(Context context, FieldInfo info)
        {
            var meanSlope = info.SlopeSum / info.Cells;
            if (meanSlope > context.Set.WoodlotSlopeDeg || info.ForestCells * 2 > info.Cells)
                return CountrysideUse.Woodlot;
            // Slivers left at the field grid's edge are rough grazing, not wood.
            if (meanSlope > context.Set.PastureSlopeDeg ||
                info.Cells * context.Cell * context.Cell < context.Set.MinFieldAreaM2)
                return CountrysideUse.Pasture;
            var farm = context.Farms[info.Farm];
            if (!farm.HasOrchard && info.MinYardDistance <= 250f &&
                Hash01(context.In.Seed, info.Farm, info.Id, 12) < context.Set.OrchardChance)
                return CountrysideUse.Orchard;
            return Hash01(context.In.Seed, info.Farm, info.Id, 13) < context.Set.PastureChance
                ? CountrysideUse.Pasture
                : CountrysideUse.Arable;
        }

        private static void FillUse(Context context)
        {
            for (var i = 0; i < context.FieldOf.Length; i++)
            {
                var id = context.FieldOf[i];
                if (id >= 0)
                    context.Use[i] = (byte)context.Plan.Fields[id].Use;
            }
        }

        private static void BuildTracks(Context context)
        {
            BuildTrackNetwork(context);
        }
    }
}
