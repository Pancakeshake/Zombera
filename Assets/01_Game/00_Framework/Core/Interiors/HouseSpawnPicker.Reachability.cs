// Reachability half of HouseSpawnPicker: floods ground-floor cells from the cell inside the front door across
// open, arch and door edges, reusing one visited buffer and one queue array (no per-call allocation after growth).

using System;
using UnityEngine;

namespace Zombera.Interiors
{
    public static partial class HouseSpawnPicker
    {
        private static byte[] _visited = Array.Empty<byte>();
        private static int[] _queue = Array.Empty<int>();

        private static bool TryMarkReachable(HouseInstance house)
        {
            var plan = house.Plan;
            var cellCount = plan.width * plan.depth;
            if (cellCount <= 0) return false;

            EnsureBfsScratch(cellCount);
            Array.Clear(_visited, 0, cellCount);

            if (!TryFindFrontDoorCell(plan, out var startX, out var startZ)) return false;

            var start = plan.CellIndex(0, startX, startZ);
            _visited[start] = 1;
            _queue[0] = start;
            var head = 0;
            var tail = 1;
            while (head < tail)
            {
                var cell = _queue[head++];
                tail = VisitNeighbours(plan, cell % plan.width, cell / plan.width, tail);
            }

            return true;
        }

        private static void EnsureBfsScratch(int cellCount)
        {
            if (_visited.Length < cellCount) _visited = new byte[cellCount];
            if (_queue.Length < cellCount) _queue = new int[cellCount];
        }

        private static int VisitNeighbours(HousePlanData plan, int x, int z, int tail)
        {
            if (plan.IsOccupied(0, x - 1, z) && IsWalkable(plan.GetVEdge(0, x, z)))
                tail = TryVisit(plan, x - 1, z, tail);
            if (plan.IsOccupied(0, x + 1, z) && IsWalkable(plan.GetVEdge(0, x + 1, z)))
                tail = TryVisit(plan, x + 1, z, tail);
            if (plan.IsOccupied(0, x, z - 1) && IsWalkable(plan.GetHEdge(0, z, x)))
                tail = TryVisit(plan, x, z - 1, tail);
            if (plan.IsOccupied(0, x, z + 1) && IsWalkable(plan.GetHEdge(0, z + 1, x)))
                tail = TryVisit(plan, x, z + 1, tail);
            return tail;
        }

        private static int TryVisit(HousePlanData plan, int x, int z, int tail)
        {
            var cell = plan.CellIndex(0, x, z);
            if (_visited[cell] != 0) return tail;

            _visited[cell] = 1;
            _queue[tail] = cell;
            return tail + 1;
        }

        private static bool IsReachable(HousePlanData plan, int x, int z) =>
            _visited[plan.CellIndex(0, x, z)] != 0;

        private static bool TryFindFrontDoorCell(HousePlanData plan, out int x, out int z)
        {
            x = -1;
            z = -1;
            if (plan.doors == null || plan.doors.Length == 0) return false;

            var door = FindFrontDoor(plan);
            if (door == null) return false;

            var negativeX = door.vertical ? door.line - 1 : door.span;
            var negativeZ = door.vertical ? door.span : door.line - 1;
            var positiveX = door.vertical ? door.line : door.span;
            var positiveZ = door.vertical ? door.span : door.line;
            var negative = plan.IsOccupied(0, negativeX, negativeZ);
            var positive = plan.IsOccupied(0, positiveX, positiveZ);
            if (!negative && !positive) return false;

            // Both occupied means an interior door: the negative side is a deterministic start and the flood
            // reaches the whole connected interior anyway.
            x = negative ? negativeX : positiveX;
            z = negative ? negativeZ : positiveZ;
            return true;
        }

        private static HouseDoorRecord FindFrontDoor(HousePlanData plan)
        {
            HouseDoorRecord firstGroundDoor = null;
            for (var i = 0; i < plan.doors.Length; i++)
            {
                var door = plan.doors[i];
                if (door == null || door.storey != 0) continue;
                if (door.isFront) return door;
                firstGroundDoor ??= door;
            }

            return firstGroundDoor;
        }
    }
}
