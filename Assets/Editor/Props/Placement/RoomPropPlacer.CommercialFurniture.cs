// Places commercial fixtures in usable groups with a protected public aisle.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static bool TryPlanCommercialFurniture(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, List<RoomPropPlacement> into)
        {
            into.Clear();
            if (modules.Count == 0 || !IsCommercialFurnitureRoom(roomType))
                return false;

            var runs = BuildWallRuns(request);
            var clearance = request.DoorFrontClearance;
            request.DoorFrontClearance = request.DoorBand;
            try
            {
                AddCommercialWallFixtures(request, modules, runs, roomType, into);
                if (roomType == "SalesFloor")
                    AddCommercialAisles(request, modules, into);
                if (HasCommercialEssentials(roomType, into) && HasCommercialFixtureAccess(request, modules, into))
                    return true;
                into.Clear();
                return false;
            }
            finally
            {
                request.DoorFrontClearance = clearance;
            }
        }

        private static void AddCommercialWallFixtures(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<WallRun> runs, string roomType, List<RoomPropPlacement> into,
            int firstModule = 0)
        {
            var start = PickIndex(request.Seed, 12605, runs.Count);
            for (var index = firstModule; index < modules.Count; ++index)
            {
                var module = modules[index];
                if (module.Freestanding)
                    continue;

                var limit = CommercialWallFixtureLimit(roomType, module.Role);
                for (var n = 0; n < runs.Count && limit > 0; ++n)
                    limit -= AddCommercialWallRun(request, modules, runs[(start + n) % runs.Count],
                        index, limit, into);
            }
        }

        private static int CommercialWallFixtureLimit(string type, RoomPropRole role) => (type, role) switch
        {
            ("SalesFloor", RoomPropRole.Storage) => 5,
            ("Stockroom", RoomPropRole.Storage) => 8,
            ("Receiving", RoomPropRole.Storage) => 3,
            ("Pharmacy", RoomPropRole.Storage) => 6,
            ("ColdRoom", RoomPropRole.Appliance) => 4,
            ("Paint", RoomPropRole.Storage) => 6,
            ("OrderPickup", RoomPropRole.Storage) => 3,
            ("CoffeeCounter", RoomPropRole.Seating) => 3,
            ("HostWaiting", RoomPropRole.Seating) => 3,
            ("StaffLockers", RoomPropRole.Storage) => 3,
            ("RestaurantKitchen", RoomPropRole.Appliance) => 3,
            ("BankingHall" or "PostalLobby", RoomPropRole.Seating) => 6,
            ("PoBoxLobby" or "RecordsRoom" or "VaultStorage" or "ParcelHold" or "MailDispatch", RoomPropRole.Storage) => 5,
            ("MailReceiving" or "MailSorting" or "RoutePrep", RoomPropRole.Storage) => 6,
            ("MailSorting" or "RoutePrep", RoomPropRole.Counter) => 4,
            ("PostalLockers" or "Packaging", RoomPropRole.Storage) => 3,
            ("IndustrialDock" or "IndustrialStore" or "IndustrialLocker" or "IndustrialStaging", RoomPropRole.Storage) => 6,
            ("IndustrialPacking" or "IndustrialWorkshop" or "IndustrialCharging", RoomPropRole.Counter) => 4,
            ("IndustrialWorkshop" or "IndustrialPacking", RoomPropRole.Storage) => 4,
            ("IndustrialReception", RoomPropRole.Seating) => 3,
            ("MedicalWaiting", RoomPropRole.Seating) => 12,
            ("MedicalReception", RoomPropRole.Seating) => 3,
            ("MedicalDoubleWard", RoomPropRole.Sleeping) => 2,
            ("MedicalStore" or "MedicalLocker", RoomPropRole.Storage) => 5,
            ("StationReception" or "StationBooking", RoomPropRole.Seating) => 2,
            ("StationLounge", RoomPropRole.Seating) => 6,
            ("StationLocker" or "StationStore", RoomPropRole.Storage) => 5,
            ("LibraryStacks" or "LibraryReading" or "LibraryChildren" or "LibraryLounge", RoomPropRole.Storage) => 5,
            ("LibraryLounge" or "SchoolMusic", RoomPropRole.Seating) => 8,
            ("SchoolWorkshop", RoomPropRole.Counter or RoomPropRole.Storage) => 4,
            ("HotelLobby", RoomPropRole.Seating) => 10,
            ("HotelReception", RoomPropRole.Seating) => 3,
            ("HotelService" or "MotelLinen" or "HotelFitness", RoomPropRole.Storage) => 4,
            ("HotelTwin", RoomPropRole.Sleeping) => 2,
            ("ActivityChanging", RoomPropRole.Storage) => 8,
            ("ActivityChanging", RoomPropRole.Bathing) => 2,
            ("ActivityStore" or "ActivityTraining", RoomPropRole.Storage) => 4,
            ("ChurchNarthex", RoomPropRole.Seating) => 3,
            ("TowerLobby" or "MallAtrium", RoomPropRole.Seating) => 8,
            ("MallFashion" or "MallBooks" or "MallGeneral" or "MallElectronics" or "MallAnchor" or "MallGrocery",
                RoomPropRole.Storage) => 6,
            ("MallElectronics", RoomPropRole.Counter) => 2,
            ("MallGrocery", RoomPropRole.Appliance) => 4,
            ("ShopSales" or "ShopDisplay", RoomPropRole.Storage) => 5,
            ("ShopDisplay", RoomPropRole.Counter) => 2,
            _ => 1,
        };

        private static int AddCommercialWallRun(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            WallRun run, int index, int limit, List<RoomPropPlacement> into)
        {
            var module = modules[index];
            var yaw = module.FacingYaw(run.Yaw);
            var bounds = FootprintOf(new RoomPropPlacement(module.Prefab, Vector3.zero, yaw, module.Role, index), module);
            var span = run.RunsAlongX ? bounds.width : bounds.height;
            var offset = run.RunsAlongX ? bounds.center.x : bounds.center.y;
            var direction = run.RunsAlongX ? run.InwardNormal.y : run.InwardNormal.x;
            var back = CommercialBackEdge(bounds, run.RunsAlongX, direction);
            var across = run.WallCoord - back + direction * request.WallBackGap;
            var added = 0;
            var first = run.RunStart + .25f + span * .5f;
            var last = run.RunEnd - .25f - span * .5f;
            if (last < first)
                return 0;
            var slots = Mathf.Min(32, 1 + Mathf.FloorToInt((last - first) / (span + .16f)));
            var slotOffset = PickIndex(request.Seed, 31 * index + 17 * run.Id, slots);
            for (var n = 0; n < slots && added < limit; ++n)
            {
                var slot = (slotOffset + n) % slots;
                var along = slots == 1 ? (first + last) * .5f : Mathf.Lerp(first, last, slot / (float)(slots - 1));
                var centre = run.RunsAlongX ? new Vector2(along - offset, across) : new Vector2(across, along - offset);
                if (TryAddCommercialFixture(request, modules, index, centre, yaw, into))
                    ++added;
            }
            return added;
        }

        private static float CommercialBackEdge(Rect bounds, bool alongX, float direction)
        {
            if (alongX)
                return direction > 0f ? bounds.yMin : bounds.yMax;
            return direction > 0f ? bounds.xMin : bounds.xMax;
        }

        private static void AddCommercialAisles(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            var index = FindCommercialAisleModule(modules);
            var room = request.Interior;
            if (index < 0 || Mathf.Min(room.width, room.height) < 4.3f)
                return;

            var axisX = room.width >= room.height;
            var yaw = axisX ? 0f : 90f;
            var module = modules[index];
            var shape = FootprintOf(new RoomPropPlacement(module.Prefab, Vector3.zero, yaw, module.Role, index), module);
            var alongPitch = (axisX ? shape.width : shape.height) + 1.3f;
            var acrossPitch = (axisX ? shape.height : shape.width) + 1.3f;
            var crossRoom = axisX ? room.height : room.width;
            var crossSize = axisX ? shape.height : shape.width;
            var rows = Mathf.Min(5, 1 + Mathf.FloorToInt((crossRoom - 1.30f - crossSize) / acrossPitch));
            for (var row = 0; row < rows; ++row)
            for (var slot = 0; slot < 3; ++slot)
            {
                var along = (slot - 1) * alongPitch;
                var across = (row - (rows - 1) * .5f) * acrossPitch;
                var centre = room.center + (axisX ? new Vector2(along, across) : new Vector2(across, along));
                var footprint = new Rect(centre.x - shape.width * .5f, centre.y - shape.height * .5f,
                    shape.width, shape.height);
                if (InsideRoom(Inset(footprint, -.65f), room))
                    TryAddCommercialFixture(request, modules, index, centre - shape.center, yaw, into);
            }
        }

        private static int FindCommercialAisleModule(IReadOnlyList<RoomPropModule> modules)
        {
            for (var i = 0; i < modules.Count; ++i)
                if (modules[i].Freestanding)
                    return i;
            return -1;
        }

        private static bool TryAddCommercialFixture(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            int index, Vector2 centre, float yaw, List<RoomPropPlacement> into)
        {
            var module = modules[index];
            var placement = new RoomPropPlacement(module.Prefab,
                new Vector3(centre.x, module.BelowPivot + module.MountHeight, centre.y),
                yaw, module.Role, index, module.Guid);
            var footprint = FootprintOf(placement, module);
            if (!InsideRoom(footprint, request.Interior) ||
                BlocksDoorway(footprint, request.Doorways, request.DoorFrontClearance) ||
                (module.IsWallMounted && BlocksCommercialWindow(request, footprint)))
                return false;

            if (module.Freestanding && !ClearsCommercialAisle(modules, placement, into))
                return false;

            into.Add(placement);
            if (HasCommercialFixtureAccess(request, modules, into))
                return true;
            into.RemoveAt(into.Count - 1);
            return false;
        }

        internal static bool HasCommercialFixtureAccess(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, IReadOnlyList<RoomPropPlacement> placements)
        {
            var obstacles = new List<Rect>(placements.Count);
            var approaches = new List<AccessTarget>(placements.Count);
            if (!CollectFurnitureAccess(request, modules, placements, obstacles, approaches))
                return false;

            foreach (var placement in placements)
            {
                if (placement.ModuleIndex < 0 || placement.ModuleIndex >= modules.Count)
                    return false;
                var module = modules[placement.ModuleIndex];
                if (!module.Freestanding)
                    continue;
                var padded = Inset(FootprintOf(placement, module), -WalkwayRadius);
                approaches.Add(new AccessTarget(FurnitureApproachOnSide(placement.Yaw,
                    module.FrontIsNegativeZ, padded, 2)));
            }

            return HasAccessToTargets(request, obstacles, approaches);
        }

        private static bool BlocksCommercialWindow(RoomPlacementRequest request, Rect footprint)
        {
            var windowBand = Inset(footprint, -request.WindowBand);
            foreach (var window in request.Windows)
                if (windowBand.Contains(window.Position))
                    return true;
            return false;
        }

        private static bool ClearsCommercialAisle(IReadOnlyList<RoomPropModule> modules,
            RoomPropPlacement placement, List<RoomPropPlacement> into)
        {
            var envelope = Inset(FootprintOf(placement, modules[placement.ModuleIndex]), -1.29f);
            foreach (var previous in into)
                if (envelope.Overlaps(FootprintOf(previous, modules[previous.ModuleIndex])))
                    return false;
            return true;
        }

        private static bool HasCommercialEssentials(string roomType,
            List<RoomPropPlacement> into) => roomType switch
        {
            "SalesFloor" => HasPlacedRole(into, RoomPropRole.Counter) && HasPlacedRole(into, RoomPropRole.Storage),
            "Stockroom" => HasPlacedRole(into, RoomPropRole.Storage),
            "CommercialKitchen" => HasPlacedRole(into, RoomPropRole.Counter) &&
                HasPlacedRole(into, RoomPropRole.Appliance) && HasPlacedRole(into, RoomPropRole.Storage) &&
                into.Exists(p => p.Guid == _sink.Guid),
            "ChangeRoom" => HasPlacedRole(into, RoomPropRole.Seating) && HasPlacedRole(into, RoomPropRole.Accessory),
            _ => false
        };
    }
}
#endif
