// Searches for an accessible table and seats when the room has no room for a centered set.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static readonly float[] CompactSeatOffsets = { 0f, -0.25f, 0.25f };

        internal static bool TryPlanCompactSeating(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            IReadOnlyList<RoomPropRole> required, int minimumSeats, List<RoomPropPlacement> placements)
        {
            if (!request.HasSeatGroup || required.Count != 1 || required[0] != request.SeatAnchorRole)
                return false;

            foreach (var module in modules)
            {
                if (module.IsValid && module.Role == request.SeatAnchorRole &&
                    TryCompactAnchor(request, modules, module, minimumSeats, placements))
                    return true;
            }

            return false;
        }

        private static bool TryCompactAnchor(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules, RoomPropModule module,
            int minimumSeats, List<RoomPropPlacement> placements)
        {
            var centred = BuildCentredPlacement(request, module, module.Role);
            var candidates = new List<RoomPropPlacement>(8);
            var seats = new List<RoomPropPlacement>(6);
            for (var turn = 0; turn < 2; turn++)
            foreach (var z in CompactSeatOffsets)
            foreach (var x in CompactSeatOffsets)
            {
                var position = centred.Pivot + new Vector3(x * request.Interior.width, 0f, z * request.Interior.height);
                var anchor = new RoomPropPlacement(module.Prefab, position, centred.Yaw + 90f * turn,
                    module.Role, IndexOfModule(modules, module.Prefab), module.Guid);
                if (TryCompactSeatGroup(request, modules, module, anchor, minimumSeats, candidates, seats, placements))
                    return true;
            }

            return false;
        }

        private static bool TryCompactSeatGroup(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules, RoomPropModule module,
            RoomPropPlacement anchor, int minimumSeats, List<RoomPropPlacement> candidates,
            List<RoomPropPlacement> seats, List<RoomPropPlacement> placements)
        {
            var footprint = FootprintOf(anchor, module);
            if (!InsideRoom(footprint, request.Interior) ||
                BlocksDoorway(footprint, request.Doorways, request.DoorFrontClearance))
                return false;

            candidates.Clear();
            candidates.Add(anchor);
            if (FillSeatsAroundAnchor(request, modules, candidates) < minimumSeats)
                return false;

            seats.Clear();
            for (var index = 1; index < candidates.Count; index++)
                seats.Add(candidates[index]);
            placements.Add(anchor);
            if (RoomPropPlacementTool.TryAccessibleSeats(request, modules, minimumSeats, seats, placements))
                return true;

            placements.Clear();
            return false;
        }
    }
}
#endif
