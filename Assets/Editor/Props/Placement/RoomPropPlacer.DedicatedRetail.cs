// Plans checkout stations with queue space, then fits the shelf and service-room fixtures.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static bool TryPlanDedicatedRetail(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, string store, List<RoomPropPlacement> into)
        {
            into.Clear();
            if (modules.Count == 0 || !IsDedicatedRetailRoom(roomType))
                return false;
            if (IsCivicServiceRoom(roomType))
                return TryPlanCivicService(request, modules, roomType, into);
            if (IsIndustrialFurnitureRoom(roomType))
                return TryPlanIndustrialFurniture(request, modules, roomType, into);
            if (IsHealthcareRoom(roomType))
                return TryPlanHealthcare(request, modules, roomType, into);
            if (IsStationFurnitureRoom(roomType))
                return TryPlanStationRoom(request, modules, roomType, into);
            if (IsEducationFurnitureRoom(roomType))
                return TryPlanEducationRoom(request, modules, roomType, into);
            if (IsHospitalityRoom(roomType))
                return TryPlanHospitality(request, modules, roomType, into);
            if (IsActivityRoom(roomType))
                return TryPlanActivityRoom(request, modules, roomType, into);
            if (IsOfficeMallRoom(roomType))
                return TryPlanOfficeMallRoom(request, modules, roomType, into);
            if (IsFacilityRoom(roomType))
                return TryPlanFacilityRoom(request, modules, roomType, into);
            if (roomType == "CommercialKitchen")
                return TryPlanCommercialFurniture(request, modules, roomType, into);
            if (roomType == "ConferenceRoom")
            {
                request.SeatRole = RoomPropRole.Seating;
                request.SeatAnchorRole = RoomPropRole.Table;
                return TryDiningTable(request, modules, into, new List<RoomPropPlacement>(5), 0, request.Interior.center) ||
                    TryPlanDiningGroups(request, modules, into, 1);
            }

            var walls = BuildWallRuns(request);
            if (roomType is "DiningGroups" or "DiningBar" or "CafeDining" or "StaffLockers")
            {
                request.SeatRole = RoomPropRole.Seating;
                request.SeatAnchorRole = RoomPropRole.Table;
                AddCommercialWallFixtures(request, modules, walls, roomType, into);
                var ready = roomType switch
                {
                    "DiningGroups" => true,
                    "StaffLockers" => HasPlacedRole(into, RoomPropRole.Storage),
                    _ => HasPlacedRole(into, RoomPropRole.Counter),
                };
                var tables = roomType == "DiningGroups" ? 24 : roomType == "StaffLockers" ? 1 : 5;
                if (ready && TryPlanDiningGroups(request, modules, into, tables))
                    return true;
                into.Clear();
                return false;
            }
            var queues = new List<Rect>(4);
            if (roomType == "SalesFloor")
                AddCheckoutLine(request, modules, DedicatedCheckoutCount(store), store == "hardware", into, queues);

            var checkoutCount = into.Count;
            AddCommercialWallFixtures(request, modules, walls, roomType, into, checkoutCount > 0 ? 1 : 0);
            if (roomType is "SalesFloor" or "GardenCentre" or "Paint")
                AddCommercialAisles(request, modules, into);

            for (var i = into.Count - 1; i >= checkoutCount; --i)
                if (OverlapsQueue(FootprintOf(into[i], modules[into[i].ModuleIndex]), queues))
                    into.RemoveAt(i);

            if (HasDedicatedEssentials(roomType, into, checkoutCount) &&
                HasDedicatedRetailAccess(request, modules, into, checkoutCount))
                return true;

            into.Clear();
            return false;
        }

        private static void AddCheckoutLine(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            int count, bool hardware, List<RoomPropPlacement> into, List<Rect> queues)
        {
            if (modules[0].Role != RoomPropRole.Counter)
                return;
            const float spacing = 2.75f;
            var bounds = request.Interior;
            for (var attempt = 0; attempt < 8; ++attempt)
            {
                var yaw = attempt % 2 == 0 ? 180f : 0f;
                var front = yaw == 180f ? -1f : 1f;
                var frontOffset = hardware ? 6.65f : 2.65f;
                var row = front < 0f ? bounds.yMin + frontOffset : bounds.yMax - frontOffset;
                var shift = (attempt / 2 - 1) * 1.15f;
                for (var slot = 0; slot < count; ++slot)
                {
                    var pivot = new Vector2(bounds.center.x + shift + (slot - (count - 1) * .5f) * spacing, row);
                    TryAddCheckout(request, modules, pivot, yaw, front, into, queues);
                }
                if (into.Count == count)
                    return;
                if (into.Count > 0 && attempt == 7)
                    return;
                into.Clear();
                queues.Clear();
            }
        }

        internal static bool HasDedicatedRetailAccess(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into, int checkouts)
        {
            if (!HasCommercialFixtureAccess(request, modules, into))
                return false;
            if (checkouts == 0)
                return true;

            var obstacles = new List<Rect>(into.Count);
            var approaches = new List<AccessTarget>(into.Count + checkouts);
            if (!CollectFurnitureAccess(request, modules, into, obstacles, approaches))
                return false;
            for (var i = 0; i < into.Count; ++i)
            {
                var item = into[i];
                var module = modules[item.ModuleIndex];
                if (i >= checkouts && !module.Freestanding)
                    continue;
                var padded = Inset(FootprintOf(item, module), -WalkwayRadius);
                approaches.Add(new AccessTarget(FurnitureApproachOnSide(item.Yaw, module.FrontIsNegativeZ, padded, 2)));
            }
            return HasAccessToTargets(request, obstacles, approaches);
        }

        private static void TryAddCheckout(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            Vector2 pivot, float yaw, float front, List<RoomPropPlacement> into, List<Rect> queues)
        {
            var module = modules[0];
            var trial = new RoomPropPlacement(module.Prefab, new Vector3(pivot.x, module.BelowPivot, pivot.y),
                yaw, module.Role, 0, module.Guid);
            var box = FootprintOf(trial, module);
            var queue = CheckoutQueue(box, front);
            var back = front < 0f
                ? Rect.MinMaxRect(box.xMin, box.yMax, box.xMax, box.yMax + .8f)
                : Rect.MinMaxRect(box.xMin, box.yMin - .8f, box.xMax, box.yMin);
            if (!InsideRoom(queue, request.Interior) || !InsideRoom(back, request.Interior) ||
                BlocksDoorway(queue, request.Doorways, request.DoorBand) ||
                BlocksDoorway(back, request.Doorways, request.DoorBand) ||
                OverlapsQueue(queue, queues) || OverlapsQueue(box, queues))
                return;
            if (!TryAddCommercialFixture(request, modules, 0, pivot, yaw, into))
                return;
            queues.Add(queue);
            queues.Add(back);
        }

        internal static Rect CheckoutQueue(Rect box, float front)
        {
            const float queueDepth = 1.75f;
            var edge = front < 0f ? box.yMin : box.yMax;
            var end = edge + front * queueDepth;
            return Rect.MinMaxRect(box.center.x - .55f, Mathf.Min(end, edge),
                box.center.x + .55f, Mathf.Max(end, edge));
        }

        private static bool OverlapsQueue(Rect box, List<Rect> queues)
        {
            foreach (var queue in queues)
                if (queue.Overlaps(box))
                    return true;
            return false;
        }

        private static bool HasDedicatedEssentials(string roomType, List<RoomPropPlacement> placements, int checkouts) =>
            roomType switch
            {
                "SalesFloor" => checkouts > 0 && HasPlacedRole(placements, RoomPropRole.Storage),
                "Pharmacy" => HasPlacedRole(placements, RoomPropRole.Counter) && HasPlacedRole(placements, RoomPropRole.Storage),
                "Stockroom" or "Receiving" => HasPlacedRole(placements, RoomPropRole.Storage),
                "ColdRoom" => HasPlacedRole(placements, RoomPropRole.Appliance),
                "ExamRoom" => HasPlacedRole(placements, RoomPropRole.Counter) && HasPlacedRole(placements, RoomPropRole.Seating),
                "Reception" => HasPlacedRole(placements, RoomPropRole.Counter),
                "HostWaiting" => HasPlacedRole(placements, RoomPropRole.Counter) && HasPlacedRole(placements, RoomPropRole.Seating),
                "RestaurantKitchen" or "CafeKitchen" => HasPlacedRole(placements, RoomPropRole.Counter) &&
                    HasPlacedRole(placements, RoomPropRole.Appliance) && HasPlacedRole(placements, RoomPropRole.Storage) &&
                    placements.Exists(p => p.Guid == _sink.Guid),
                "ColdPrep" => placements.Exists(p => p.Guid == _sink.Guid) && placements.Exists(p => p.Guid == _prep.Guid)
                    && HasPlacedRole(placements, RoomPropRole.Storage),
                "DishReturn" or "ServiceStation" => HasPlacedRole(placements, RoomPropRole.Counter) &&
                    HasPlacedRole(placements, RoomPropRole.Storage),
                "WashUp" => placements.Exists(p => p.Guid == _sink.Guid),
                "CoffeeCounter" => HasPlacedRole(placements, RoomPropRole.Counter) && HasPlacedRole(placements, RoomPropRole.Appliance),
                "Paint" or "GardenCentre" => HasPlacedRole(placements, RoomPropRole.Storage),
                "PaintMixing" or "OrderPickup" => HasPlacedRole(placements, RoomPropRole.Counter) &&
                    HasPlacedRole(placements, RoomPropRole.Storage),
                _ => false,
            };
    }
}
#endif
