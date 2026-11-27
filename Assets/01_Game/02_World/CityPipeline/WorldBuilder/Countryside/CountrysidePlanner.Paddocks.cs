using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private static void BuildFringePaddocks(Context context)
        {
            var count = context.Cw * context.Ch;
            var tried = new bool[count];
            var queue = new Queue<int>();
            var cells = new List<int>();
            for (var i = 0; i < count; i++)
            {
                if (tried[i] || !IsPaddockCandidate(context, i))
                    continue;
                GrowPaddock(context, i, tried, queue, cells);
                FinishPaddock(context, tried, cells);
            }
        }

        private static void GrowPaddock(Context context, int start, bool[] tried, Queue<int> queue,
            List<int> cells)
        {
            var fieldId = context.Plan.Fields.Count;
            queue.Clear();
            cells.Clear();
            context.FieldOf[start] = fieldId;
            cells.Add(start);
            queue.Enqueue(start);
            while (queue.Count > 0 && cells.Count < context.Set.PaddockMaxCells)
            {
                var cell = queue.Dequeue();
                var x = cell % context.Cw;
                var z = cell / context.Cw;
                TryAddPaddockCell(context, tried, queue, cells, fieldId, x - 1, z);
                TryAddPaddockCell(context, tried, queue, cells, fieldId, x + 1, z);
                TryAddPaddockCell(context, tried, queue, cells, fieldId, x, z - 1);
                TryAddPaddockCell(context, tried, queue, cells, fieldId, x, z + 1);
            }
        }

        private static void TryAddPaddockCell(Context context, bool[] tried, Queue<int> queue,
            List<int> cells, int fieldId, int x, int z)
        {
            if (cells.Count >= context.Set.PaddockMaxCells)
                return;
            if (x < 0 || z < 0 || x >= context.Cw || z >= context.Ch)
                return;
            var index = z * context.Cw + x;
            if (tried[index] || !IsPaddockCandidate(context, index))
                return;
            context.FieldOf[index] = fieldId;
            cells.Add(index);
            queue.Enqueue(index);
        }

        private static void FinishPaddock(Context context, bool[] tried, List<int> cells)
        {
            if (cells.Count >= context.Set.PaddockMinCells)
            {
                AddPaddockField(context, cells);
                return;
            }

            // Too small to fence: leave the grass unfarmed and never seed from it again.
            foreach (var cell in cells)
            {
                context.FieldOf[cell] = -1;
                tried[cell] = true;
            }
        }

        private static void AddPaddockField(Context context, List<int> cells)
        {
            var centroid = Vector2.zero;
            foreach (var cell in cells)
                centroid += CellCenter(context, cell);
            context.Plan.Fields.Add(new CountrysideField
            {
                Id = context.Plan.Fields.Count,
                Farm = -1,
                Use = CountrysideUse.Pasture,
                AreaM2 = cells.Count * context.Cell * context.Cell,
                Centroid = centroid / cells.Count
            });
        }

        private static bool IsPaddockCandidate(Context context, int index) =>
            context.Eligible[index] && !context.RoadCell[index] && context.FarmOf[index] < 0 &&
            context.FieldOf[index] < 0 && context.Cover[index] == 0 &&
            context.TownDist[index] <= context.Set.PaddockMaxTownMeters;
    }
}
