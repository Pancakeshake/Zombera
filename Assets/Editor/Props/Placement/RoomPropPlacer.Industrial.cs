// Fits measured industrial props into the authored rack and production-row envelopes.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static bool IsIndustrialFurnitureRoom(string roomType) => roomType is
            "WarehouseFloor" or "FactoryFloor" or "IndustrialDock" or "IndustrialStore" or
            "IndustrialWorkshop" or "IndustrialPacking" or "IndustrialCharging" or
            "IndustrialLocker" or "IndustrialReception" or "IndustrialStaging";

        private static bool TryPlanIndustrialFurniture(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, List<RoomPropPlacement> into)
        {
            if (roomType is "WarehouseFloor" or "FactoryFloor")
            {
                if (request.IndustrialFixtureAreas == null)
                    return false;
                foreach (var (kind, area, yaw) in request.IndustrialFixtureAreas)
                    AddIndustrialRow(request, modules, kind, area, yaw, into);
            }
            else
            {
                var clearance = request.DoorFrontClearance;
                if (roomType == "IndustrialDock")
                    request.DoorFrontClearance = 3f;
                AddCommercialWallFixtures(request, modules, BuildWallRuns(request), roomType, into);
                if (roomType == "IndustrialStore")
                    AddCommercialAisles(request, modules, into);
                request.DoorFrontClearance = clearance;
            }
            if (HasIndustrialFurniture(roomType, into) && HasCommercialFixtureAccess(request, modules, into))
                return true;

            into.Clear();
            return false;
        }

        private static bool HasIndustrialFurniture(string roomType, List<RoomPropPlacement> into) => roomType switch
        {
            "WarehouseFloor" or "FactoryFloor" or "IndustrialPacking" or "IndustrialWorkshop" =>
                HasPlacedRole(into, RoomPropRole.Counter) && HasPlacedRole(into, RoomPropRole.Storage),
            "IndustrialCharging" or "IndustrialReception" => HasPlacedRole(into, RoomPropRole.Counter),
            _ => HasPlacedRole(into, RoomPropRole.Storage),
        };

        private static void AddIndustrialRow(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            string kind, Rect area, float yaw, List<RoomPropPlacement> into)
        {
            var guid = kind switch
            {
                "PalletRack" or "Shelving" => _aisleShelf.Guid,
                "AssemblyLine" or "PackBench" or "FinalInspection" => _mixingBench.Guid,
                _ => _cementPallet.Guid,
            };
            var index = FindIndustrialModule(modules, guid);
            if (index < 0)
                return;

            var module = modules[index];
            var zero = new RoomPropPlacement(module.Prefab, Vector3.zero, yaw, module.Role, index, module.Guid);
            var shape = FootprintOf(zero, module);
            var alongX = area.width >= area.height;
            var length = alongX ? area.width : area.height;
            var span = alongX ? shape.width : shape.height;
            var step = Mathf.Max(3f, span + .1f);
            var count = 1 + Mathf.FloorToInt((length - span) / step);
            for (var slot = 0; slot < count; slot++)
            {
                var offset = (slot - (count - 1) * .5f) * step;
                var pivot = area.center - shape.center + (alongX ? new Vector2(offset, 0f) : new Vector2(0f, offset));
                var prop = new RoomPropPlacement(module.Prefab, new Vector3(pivot.x, module.BelowPivot, pivot.y),
                    yaw, module.Role, index, module.Guid);
                var footprint = FootprintOf(prop, module);
                if (InsideRoom(footprint, area) && FurnitureFitsFloor(request, footprint) &&
                    !BlocksDoorway(footprint, request.Doorways, request.DoorFrontClearance))
                    into.Add(prop);
            }
        }

        private static int FindIndustrialModule(IReadOnlyList<RoomPropModule> modules, string guid)
        {
            for (var index = 0; index < modules.Count; index++)
                if (modules[index].Guid == guid)
                    return index;
            return -1;
        }

        private static bool FurnitureFitsFloor(RoomPlacementRequest request, Rect footprint)
        {
            if (request.IndustrialFixtureAreas == null || request.FloorParts == null)
                return InsideRoom(footprint, request.Interior);

            var covered = 0f;
            foreach (var floor in request.FloorParts)
                covered += SharedArea(floor, footprint);
            return covered >= footprint.width * footprint.height - .0001f;
        }

        private static IReadOnlyList<RoomPropModule> IndustrialModules(string roomType)
        {
            switch (roomType)
            {
                case "WarehouseFloor":
                    return new[] { _aisleShelf, _mixingBench, _cementPallet };
                case "FactoryFloor":
                    return new[] { _mixingBench, _cementPallet };
                case "IndustrialDock":
                    return new[] { _cementPallet, _wallShelf };
                case "IndustrialStaging":
                    return new[] { _cementPallet };
                case "IndustrialStore":
                    return new[] { _wallShelf, _aisleShelf };
                case "IndustrialWorkshop":
                    return new[] { _mixingBench, _wallShelf };
                case "IndustrialPacking":
                    return new[] { _mixingBench, _cementPallet };
                case "IndustrialCharging":
                    return new[] { _mixingBench };
                case "IndustrialLocker":
                    return new[] { _staffLocker };
                case "IndustrialReception":
                    return new[] { _checkout, _seat };
                default:
                    return System.Array.Empty<RoomPropModule>();
            }
        }
    }
}
#endif
