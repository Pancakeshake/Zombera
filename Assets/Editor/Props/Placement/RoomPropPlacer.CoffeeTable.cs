// Fits a separate coffee table outside the television and seating footprints.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private const float CoffeeTableClearance = .55f;

        internal static readonly RoomPropModule CoffeeTable = new(
            "Table36", RoomPropRole.Decor, .7281f, .7305f, .36525f, 0f, false, 0f,
            "65cf21ad652fda949930f1873556b3bf", -.36405f, .36405f, -.36525f, .36525f,
            freestanding: true);

        internal static bool TryPlaceCoffeeTable(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> placements, out RoomPropPlacement table)
        {
            foreach (var focus in placements)
            {
                if (focus.Role != RoomPropRole.Table)
                    continue;
                return TryCoffeeTableNearFocus(request, modules, placements, focus, out table);
            }

            table = default;
            return false;
        }

        internal static bool TryPlaceAccessibleCoffeeTable(
            RoomPlacementRequest request, List<RoomPropModule> modules,
            List<RoomPropPlacement> placements, out RoomPropPlacement table)
        {
            if (!TryPlaceCoffeeTable(request, modules, placements, out table))
                return false;

            placements.Add(table);
            modules.Add(CoffeeTable);
            var accessible = HasWalkableAccess(request, modules, placements);
            modules.RemoveAt(modules.Count - 1);
            placements.RemoveAt(placements.Count - 1);
            return accessible;
        }

        private static bool TryCoffeeTableNearFocus(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> placements, in RoomPropPlacement focus, out RoomPropPlacement table)
        {
            table = default;
            var module = FindModuleFor(modules, focus);
            if (!module.IsValid || !placements.Exists(prop => prop.Role == RoomPropRole.Seating))
                return false;

            var box = FootprintOf(focus, module);
            var front = FacingDirection(focus.Yaw, module.FrontIsNegativeZ);
            var facing = new Vector2(front.x, front.z);
            var across = new Vector2(facing.y, -facing.x);
            var distance = (Mathf.Abs(facing.x) < .5f ? box.height : box.width) * .5f + 1.02f;
            var centre = box.center + facing * distance;
            for (var step = 0; step < 5; step++)
            {
                var shift = step == 0 ? 0f : ((step + 1) / 2) * (step % 2 == 0 ? -.55f : .55f);
                var point = centre + across * shift;
                var candidate = new RoomPropPlacement(CoffeeTable.Prefab, new Vector3(point.x, 0f, point.y),
                    focus.Yaw, CoffeeTable.Role, -1, CoffeeTable.Guid);
                var footprint = FootprintOf(candidate, CoffeeTable);
                var clearance = Inset(footprint, -CoffeeTableClearance);
                if (!InsideRoom(clearance, request.Interior) ||
                    BlocksDoorway(footprint, request.Doorways, request.DoorBand) ||
                    ClashesWithAny(request, clearance, placements, modules))
                    continue;

                table = candidate;
                return true;
            }

            return false;
        }
    }
}
#endif
