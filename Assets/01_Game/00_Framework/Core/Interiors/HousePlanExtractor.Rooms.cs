// Room half of HousePlanExtractor: rooms are connected components of occupied cells joined only through open
// (None) edges. RoomVolume rectangles are kept solely as the name source for the component covering most cells.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public static partial class HousePlanExtractor
    {
        private struct RoomRect
        {
            public string Name;
            public int Storey;
            public int X0;
            public int X1;
            public int Z0;
            public int Z1;
        }

        private struct RoomNameCount
        {
            public string Name;
            public int Count;
        }

        private static void BuildRooms(
            IReadOnlyList<HouseRoomRecord> records,
            GridInfo grid,
            HousePlanExtractResult result)
        {
            var rects = BuildRoomRects(records, grid, result);
            var plan = grid.Plan;
            var rooms = new List<HouseRoom>(8);
            var stack = new Stack<int>(64);
            var cells = new List<int>(64);
            var names = new List<RoomNameCount>(4);

            for (var storey = 0; storey < plan.storeyCount; storey++)
            for (var z = 0; z < plan.depth; z++)
            for (var x = 0; x < plan.width; x++)
                AddComponentPlan(plan, rects, storey, x, z, rooms, stack, cells, names);

            plan.rooms = rooms.Count == 0 ? Array.Empty<HouseRoom>() : rooms.ToArray();
        }

        private static void AddComponentPlan(
            HousePlanData plan,
            List<RoomRect> rects,
            int storey,
            int x,
            int z,
            List<HouseRoom> rooms,
            Stack<int> stack,
            List<int> cells,
            List<RoomNameCount> names)
        {
            var start = plan.CellIndex(storey, x, z);
            if (plan.occupied[start] == 0 || plan.roomAt[start] != -1) return;

            var index = (short)rooms.Count;
            CollectComponent(plan, storey, start, index, stack, cells);
            rooms.Add(new HouseRoom { name = DominantName(plan, rects, storey, cells, names), storey = storey });
        }

        private static void CollectComponent(
            HousePlanData plan,
            int storey,
            int start,
            short index,
            Stack<int> stack,
            List<int> cells)
        {
            stack.Clear();
            cells.Clear();
            plan.roomAt[start] = index;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var cell = stack.Pop();
                cells.Add(cell);
                var x = cell % plan.width;
                var z = (cell / plan.width) % plan.depth;
                PushOpenNeighbours(plan, storey, x, z, index, stack);
            }
        }

        private static void PushOpenNeighbours(
            HousePlanData plan,
            int storey,
            int x,
            int z,
            short index,
            Stack<int> stack)
        {
            if (x > 0 && plan.GetVEdge(storey, x, z) == HouseEdgeKind.None)
                TryPush(plan, storey, x - 1, z, index, stack);
            if (x + 1 < plan.width && plan.GetVEdge(storey, x + 1, z) == HouseEdgeKind.None)
                TryPush(plan, storey, x + 1, z, index, stack);
            if (z > 0 && plan.GetHEdge(storey, z, x) == HouseEdgeKind.None)
                TryPush(plan, storey, x, z - 1, index, stack);
            if (z + 1 < plan.depth && plan.GetHEdge(storey, z + 1, x) == HouseEdgeKind.None)
                TryPush(plan, storey, x, z + 1, index, stack);
        }

        private static void TryPush(HousePlanData plan, int storey, int x, int z, short index, Stack<int> stack)
        {
            var next = plan.CellIndex(storey, x, z);
            if (plan.occupied[next] == 0 || plan.roomAt[next] != -1) return;

            plan.roomAt[next] = index;
            stack.Push(next);
        }

        private static string DominantName(
            HousePlanData plan,
            List<RoomRect> rects,
            int storey,
            List<int> cells,
            List<RoomNameCount> names)
        {
            names.Clear();
            for (var i = 0; i < cells.Count; i++) AddCellName(plan, rects, storey, cells[i], names);
            return BestName(names);
        }

        private static void AddCellName(
            HousePlanData plan,
            List<RoomRect> rects,
            int storey,
            int cell,
            List<RoomNameCount> names)
        {
            var x = cell % plan.width;
            var z = (cell / plan.width) % plan.depth;
            for (var i = 0; i < rects.Count; i++)
            {
                var rect = rects[i];
                if (rect.Storey != storey || x < rect.X0 || x > rect.X1 || z < rect.Z0 || z > rect.Z1) continue;

                IncrementName(names, rect.Name);
                return;
            }
        }

        private static void IncrementName(List<RoomNameCount> names, string name)
        {
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i].Name != name) continue;

                var entry = names[i];
                entry.Count++;
                names[i] = entry;
                return;
            }

            names.Add(new RoomNameCount { Name = name, Count = 1 });
        }

        /// <summary>Most-covered name; ties keep the name first encountered (input order of the cells).</summary>
        private static string BestName(List<RoomNameCount> names)
        {
            var best = -1;
            var bestCount = 0;
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i].Count <= bestCount) continue;

                bestCount = names[i].Count;
                best = i;
            }

            return best >= 0 ? names[best].Name : "Room";
        }

        private static List<RoomRect> BuildRoomRects(
            IReadOnlyList<HouseRoomRecord> records,
            GridInfo grid,
            HousePlanExtractResult result)
        {
            var rects = new List<RoomRect>(records?.Count ?? 0);
            if (records == null) return rects;

            for (var i = 0; i < records.Count; i++) AddRoomRect(records[i], grid, result, rects);
            return rects;
        }

        private static void AddRoomRect(
            in HouseRoomRecord record,
            GridInfo grid,
            HousePlanExtractResult result,
            List<RoomRect> rects)
        {
            var plan = grid.Plan;
            if (record.floorIndex < 0 || record.floorIndex >= plan.storeyCount)
            {
                AddWarning(result, "room storey out of range: " + record.floorIndex);
                return;
            }

            // RoomVolume bounds are cell corners: min = ix0*Cell - Cell/2, max = (ix1+1)*Cell - Cell/2.
            var x0 = ToCell(record.boundsMin.x, grid.Origin.x, grid.Cell);
            var x1 = ToCell(record.boundsMax.x, grid.Origin.x, grid.Cell) - 1;
            var z0 = ToCell(record.boundsMin.z, grid.Origin.z, grid.Cell);
            var z1 = ToCell(record.boundsMax.z, grid.Origin.z, grid.Cell) - 1;
            if (x1 < x0 || z1 < z0)
            {
                AddWarning(result, "degenerate room rect for " + record.roomName);
                return;
            }

            var cx0 = Mathf.Max(x0, 0);
            var cx1 = Mathf.Min(x1, plan.width - 1);
            var cz0 = Mathf.Max(z0, 0);
            var cz1 = Mathf.Min(z1, plan.depth - 1);
            if (cx1 < cx0 || cz1 < cz0)
            {
                AddWarning(result, "room rect outside the plan: " + record.roomName);
                return;
            }

            rects.Add(new RoomRect
            {
                Name = string.IsNullOrEmpty(record.roomName) ? "Room" : record.roomName,
                Storey = record.floorIndex,
                X0 = cx0,
                X1 = cx1,
                Z0 = cz0,
                Z1 = cz1,
            });
        }

        private static int ToCell(float coordinate, float origin, float cell) =>
            Mathf.RoundToInt((coordinate - origin) / cell);
    }
}
