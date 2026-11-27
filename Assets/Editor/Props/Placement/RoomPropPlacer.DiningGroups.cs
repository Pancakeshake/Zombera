// Tries table groups on both sides of a clear cross-aisle.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static bool TryPlanDiningGroups(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into, int maxGroups)
        {
            var index = IndexOfModuleForRole(modules, RoomPropRole.Table);
            if (index < 0)
                return false;

            var table = modules[index];
            var room = request.Interior;
            var candidate = new List<RoomPropPlacement>(5);
            var groups = 0;
            var large = room.width >= 7f && room.height >= 7f;
            var step = Mathf.Max(2.65f, table.Run + 1.45f);
            var offset = PickIndex(request.Seed, 184, 3) * .18f;
            for (var z = room.yMin + 1.45f + offset; z < room.yMax - .8f && groups < maxGroups; z += step)
            for (var x = room.xMin + 1.45f + offset; x < room.xMax - .8f && groups < maxGroups; x += step)
            {
                if (large && (Mathf.Abs(x - room.center.x) < 1.25f ||
                              Mathf.Abs(z - room.center.y) < 1.25f))
                    continue;
                if (TryDiningTable(request, modules, into, candidate, index, new Vector2(x, z)))
                    groups++;
            }

            return groups > 0 || TryDiningTable(request, modules, into, candidate, index, room.center);
        }

        private static int IndexOfModuleForRole(IReadOnlyList<RoomPropModule> modules, RoomPropRole role)
        {
            for (var index = 0; index < modules.Count; index++)
                if (modules[index].Role == role)
                    return index;
            return -1;
        }

        private static bool TryDiningTable(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> into, List<RoomPropPlacement> candidate, int index, Vector2 centre)
        {
            var table = modules[index];
            for (var turn = 0; turn < 2; turn++)
            {
                candidate.Clear();
                candidate.Add(new RoomPropPlacement(table.Prefab, new Vector3(centre.x, table.BelowPivot, centre.y),
                    turn * 90f, table.Role, index, table.Guid));
                if (FillSeatsAroundAnchor(request, modules, candidate) < 2)
                    continue;
                if (CommitDiningTable(request, modules, into, candidate))
                    return true;
            }
            return false;
        }

        private static bool CommitDiningTable(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> into, List<RoomPropPlacement> candidate)
        {
            var start = into.Count;
            into.AddRange(candidate);
            if (HasWalkableAccess(request, modules, into))
                return true;
            into.RemoveRange(start, candidate.Count);

            into.Add(candidate[0]);
            var seats = candidate.GetRange(1, candidate.Count - 1);
            if (RoomPropPlacementTool.TryAccessibleSeats(request, modules, 2, seats, into))
                return true;
            into.RemoveAt(start);
            return false;
        }
    }
}
#endif
