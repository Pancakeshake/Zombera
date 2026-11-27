// Furnishes office work areas and retail tenants while reserving their shared circulation.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static string OfficeMallRoomUse(string store, string type, string name) => (store, type, name) switch
        {
            ("office-tower", _, "Reception") => "StationReception",
            ("office-tower", _, "Flexible offices" or "Open workspace A" or "Open workspace B" or "Open office") => "TowerDesks",
            ("office-tower", "Waiting" or "Lounge", _) => "TowerLobby",
            ("office-tower", "Briefing", "Focus 1" or "Focus 2" or "Phone booth 1" or "Phone booth 2") => "Office",
            ("office-tower", "Briefing", _) => "ConferenceRoom",
            ("office-tower", "Dining", _) => "DiningGroups",
            ("office-tower", _, "Kitchen / dining") => "CafeDining",
            ("office-tower", "CommercialKitchen", _) => "CafeKitchen",
            ("office-tower", "Storage", _) => "StationStore",
            ("mall", _, "Atrium") or ("mall", "Waiting", _) => "MallAtrium",
            ("mall", "Auditorium", _) => "MallScreen",
            ("mall", "ExamRoom", _) => "MedicalExam",
            ("mall", "Storage", _) => "Stockroom",
            ("mall", "CommercialKitchen", _) => "CafeKitchen",
            ("mall", "Dining", _) => "DiningGroups",
            ("mall", "SalesFloor", "Department store") => "MallAnchor",
            ("mall", "SalesFloor", "Supermarket") => "MallGrocery",
            ("mall", "SalesFloor", "Home & electronics" or "Phones" or "Jewellery" or "Optical") => "MallElectronics",
            ("mall", "SalesFloor", "Cafe" or "Noodles" or "Pizza" or "Grill" or "Bakery" or "Juice" or "Concessions") => "MallFoodCounter",
            ("mall", "SalesFloor", "Fashion N" or "Fashion W" or "Fashion E1" or "Fashion E2" or "Fashion S" or "Shoes") => "MallFashion",
            ("mall", "SalesFloor", "Books N" or "Books S") => "MallBooks",
            ("mall", "SalesFloor", _) => "MallGeneral",
            _ => type,
        };

        private static bool IsOfficeMallRoom(string type) => type is "TowerDesks" or "TowerLobby" or "MallAtrium"
            or "MallScreen" or "MallFashion" or "MallBooks" or "MallGeneral" or "MallElectronics"
            or "MallFoodCounter" or "MallAnchor" or "MallGrocery";

        private static IReadOnlyList<RoomPropModule> OfficeMallModules(string type) => type switch
        {
            "TowerDesks" => new[] { _diningTable, _diningChair },
            "TowerLobby" or "MallAtrium" or "MallScreen" => new[] { _seat },
            "MallFashion" => new[] { _checkout, _wallShelf, _clothingRack },
            "MallBooks" or "MallGeneral" or "MallAnchor" => new[] { _checkout, _wallShelf, _aisleShelf },
            "MallElectronics" => new[] { _checkout, _prep, _wallShelf },
            "MallFoodCounter" => new[] { _checkout, _wallShelf },
            "MallGrocery" => new[] { _checkout, _wallShelf, _aisleShelf, _coldCabinet },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static bool TryPlanOfficeMallRoom(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string type, List<RoomPropPlacement> into)
        {
            if (type == "TowerDesks")
                return TryPlanOfficeWorkstations(request, modules, into);
            if (type == "MallScreen")
                return AddAssemblySeats(request, modules, into);
            if (type is "MallAnchor" or "MallGrocery")
                return TryPlanMallAnchor(request, modules, type, into);

            AddCommercialWallFixtures(request, modules, BuildWallRuns(request), type, into);
            AddCommercialAisles(request, modules, into);
            if (type == "MallElectronics" && request.Interior.width >= 24f)
                AddElectronicsDisplays(request, modules, into);
            var furnished = type switch
            {
                "TowerLobby" or "MallAtrium" => HasPlacedRole(into, RoomPropRole.Seating),
                "MallFoodCounter" => HasPlacedRole(into, RoomPropRole.Counter),
                _ => HasPlacedRole(into, RoomPropRole.Counter) && HasPlacedRole(into, RoomPropRole.Storage),
            };
            if (furnished && HasCommercialFixtureAccess(request, modules, into))
                return true;
            into.Clear();
            return false;
        }

        private static void AddElectronicsDisplays(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            var display = FindIndustrialModule(modules, _prep.Guid);
            if (display < 0)
                return;

            var room = request.Interior;
            for (var z = room.yMin + 5f; z < room.yMax - 3f; z += 4.5f)
            for (var x = room.xMin + 4f; x < room.xMax - 3f; x += 5.5f)
            {
                if (Mathf.Abs(x - room.center.x) < 2f)
                    continue;
                TryAddCommercialFixture(request, modules, display, new Vector2(x, z), 0f, into);
            }
        }

        private static bool TryPlanMallAnchor(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            string type, List<RoomPropPlacement> into)
        {
            if (modules[0].Role != RoomPropRole.Counter)
                return false;

            var queues = new List<Rect>();
            var room = request.Interior;
            // Keep the checkout row inside the sales floor and the public entrance strip open.
            var front = room.yMin + 4.4f;
            for (var slot = 0; slot < 4; slot++)
            {
                var x = room.center.x + (slot - 1.5f) * 3f;
                TryAddCheckout(request, modules, new Vector2(x, front), 180f, -1f, into, queues);
            }
            var checkouts = into.Count;
            AddCommercialWallFixtures(request, modules, BuildWallRuns(request), type, into, 1);
            AddMallAnchorShelves(request, modules, into);
            for (var index = into.Count - 1; index >= checkouts; index--)
                if (OverlapsQueue(FootprintOf(into[index], modules[into[index].ModuleIndex]), queues))
                    into.RemoveAt(index);

            if (checkouts >= 3 && HasPlacedRole(into, RoomPropRole.Storage) &&
                (type != "MallGrocery" || HasPlacedRole(into, RoomPropRole.Appliance)) &&
                HasDedicatedRetailAccess(request, modules, into, checkouts))
                return true;
            into.Clear();
            return false;
        }

        private static void AddMallAnchorShelves(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> into)
        {
            var shelf = FindCommercialAisleModule(modules);
            if (shelf < 0)
                return;
            var room = request.Interior;
            var firstShelf = into.Count;
            for (var z = room.yMin + 10f; z < room.yMax - 3f; z += 4.8f)
            for (var x = room.xMin + 3.5f; x < room.xMax - 3f; x += 5.1f)
                AddMallShelf(request, modules, shelf, new Vector2(x, z), into);

            if (!HasCommercialFixtureAccess(request, modules, into))
                into.RemoveRange(firstShelf, into.Count - firstShelf);
        }

        private static void AddMallShelf(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            int index, Vector2 point, List<RoomPropPlacement> into)
        {
            var module = modules[index];
            var shelf = new RoomPropPlacement(module.Prefab, new Vector3(point.x, module.BelowPivot, point.y),
                0f, module.Role, index, module.Guid);
            var footprint = FootprintOf(shelf, module);
            if (!InsideRoom(footprint, request.Interior) ||
                BlocksDoorway(footprint, request.Doorways, request.DoorFrontClearance) ||
                !ClearsCommercialAisle(modules, shelf, into))
                return;
            into.Add(shelf);
        }

        private static bool TryPlanOfficeWorkstations(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            if (modules.Count < 2 || modules[0].Role != RoomPropRole.Table || modules[1].Role != RoomPropRole.Seating)
                return false;

            request.SeatRole = RoomPropRole.Seating;
            request.SeatAnchorRole = RoomPropRole.Table;
            var room = request.Interior;
            for (var z = room.yMin + 1.65f; z <= room.yMax - 1.2f; z += 2.8f)
            for (var x = room.xMin + 1.55f; x <= room.xMax - 1.55f; x += 2.7f)
            {
                if (Mathf.Abs(x - room.center.x) < 1.0f)
                    continue;
                AddTeachingDesk(request, modules, into, new Vector2(x, z));
            }
            if (into.Count > 0)
                return true;

            AddTeachingDesk(request, modules, into, room.center);
            return into.Count > 0;
        }
    }
}
#endif
