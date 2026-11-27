using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private static void MergeSliverFields(Context context, List<FieldInfo> infos)
        {
            var count = infos.Count;
            var cells = BuildFieldCellLists(context, count);
            var dead = new bool[count];
            var order = new List<int>(count);
            for (var id = 0; id < count; id++)
                order.Add(id);
            order.Sort((a, b) =>
            {
                var delta = infos[a].Cells.CompareTo(infos[b].Cells);
                return delta != 0 ? delta : a.CompareTo(b);
            });

            var shared = new int[count];
            var touched = new List<int>();
            foreach (var id in order)
            {
                if (dead[id] || infos[id].Cells > context.Set.SliverFieldMaxCells)
                    continue;
                MergeIntoBestNeighbour(context, infos, cells, dead, shared, touched, id);
            }

            CompactFields(context, infos, dead);
        }

        private static List<int>[] BuildFieldCellLists(Context context, int count)
        {
            var cells = new List<int>[count];
            for (var id = 0; id < count; id++)
                cells[id] = new List<int>();
            for (var i = 0; i < context.FieldOf.Length; i++)
            {
                var id = context.FieldOf[i];
                if (id >= 0)
                    cells[id].Add(i);
            }

            return cells;
        }

        private static void MergeIntoBestNeighbour(Context context, List<FieldInfo> infos,
            List<int>[] cells, bool[] dead, int[] shared, List<int> touched, int id)
        {
            touched.Clear();
            foreach (var cell in cells[id])
                CountFieldEdges(context, infos, shared, touched, cell, id, infos[id].Farm);
            var best = -1;
            var bestEdges = 0;
            foreach (var other in touched)
            {
                var edges = shared[other];
                shared[other] = 0;
                if (edges > bestEdges || (edges == bestEdges && other < best))
                {
                    best = other;
                    bestEdges = edges;
                }
            }

            if (best >= 0)
                MergeField(context, cells, dead, infos[id], infos[best]);
        }

        private static void CountFieldEdges(Context context, List<FieldInfo> infos, int[] shared,
            List<int> touched, int cell, int id, int farm)
        {
            var x = cell % context.Cw;
            var z = cell / context.Cw;
            CountEdge(context, infos, shared, touched, id, farm, x - 1, z);
            CountEdge(context, infos, shared, touched, id, farm, x + 1, z);
            CountEdge(context, infos, shared, touched, id, farm, x, z - 1);
            CountEdge(context, infos, shared, touched, id, farm, x, z + 1);
        }

        private static void CountEdge(Context context, List<FieldInfo> infos, int[] shared,
            List<int> touched, int id, int farm, int x, int z)
        {
            if (x < 0 || z < 0 || x >= context.Cw || z >= context.Ch)
                return;
            var other = context.FieldOf[z * context.Cw + x];
            if (other < 0 || other == id || infos[other].Farm != farm)
                return;
            if (shared[other]++ == 0)
                touched.Add(other);
        }

        private static void MergeField(Context context, List<int>[] cells, bool[] dead,
            FieldInfo from, FieldInfo into)
        {
            var target = cells[into.Id];
            foreach (var cell in cells[from.Id])
            {
                context.FieldOf[cell] = into.Id;
                target.Add(cell);
            }

            cells[from.Id].Clear();
            into.Cells += from.Cells;
            into.CentroidSum += from.CentroidSum;
            into.SlopeSum += from.SlopeSum;
            into.ForestCells += from.ForestCells;
            if (from.MinYardDistance < into.MinYardDistance)
                into.MinYardDistance = from.MinYardDistance;
            dead[from.Id] = true;
        }

        private static void CompactFields(Context context, List<FieldInfo> infos, bool[] dead)
        {
            var map = new int[infos.Count];
            var write = 0;
            for (var id = 0; id < infos.Count; id++)
            {
                if (dead[id])
                {
                    map[id] = -1;
                    continue;
                }

                map[id] = write;
                infos[write] = infos[id];
                infos[write].Id = write;
                write++;
            }

            infos.RemoveRange(write, infos.Count - write);
            for (var i = 0; i < context.FieldOf.Length; i++)
            {
                var id = context.FieldOf[i];
                if (id >= 0)
                    context.FieldOf[i] = map[id];
            }
        }
    }
}
