// Furnishes the prison's compact rooms and the shop's customer and stock areas.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static string FacilityRoomUse(string store, string type, string name) => (store, type, name) switch
        {
            ("prison", "JailCell", _) => "PrisonCell",
            ("prison", "Lounge", _) => "PrisonDayroom",
            ("prison", "Waiting", _) => "StationLounge",
            ("prison", "Reception", _) => "StationReception",
            ("prison", "Booking", _) => "StationBooking",
            ("prison", _, "Changing / Shower") => "ActivityChanging",
            ("prison", "ChangeRoom", _) => "StationLocker",
            ("prison", "ExamRoom", _) => "MedicalExam",
            ("prison", "Briefing" or "Interview", _) => "ConferenceRoom",
            ("prison", "Dining", _) => "DiningGroups",
            ("prison", "CommercialKitchen", _) => "RestaurantKitchen",
            ("prison", _, "Wash-up") => "WashUp",
            ("prison", "Workshop", _) => "StationWorkshop",
            ("prison", "Storage", _) or ("gun-store", "Storage", _) => "Stockroom",
            ("gun-store", "SalesFloor", _) => "ShopSales",
            ("gun-store", "SecureDisplay", _) => "ShopDisplay",
            ("gun-store", _, "Receiving") => "ShopReceiving",
            ("gun-store", _, "Consultation") => "ConferenceRoom",
            _ => type,
        };

        private static bool IsFacilityRoom(string type) =>
            type is "PrisonCell" or "PrisonDayroom" or "ShopSales" or "ShopDisplay" or "ShopReceiving";

        private static IReadOnlyList<RoomPropModule> FacilityModules(string type) => type switch
        {
            "PrisonCell" => new[] { _stationCot, _stationToilet },
            "PrisonDayroom" => new[] { _diningTable, _diningChair, _wallShelf },
            "ShopSales" => new[] { _checkout, _wallShelf, _aisleShelf },
            "ShopDisplay" => new[] { _prep, _wallShelf },
            "ShopReceiving" => new[] { _cementPallet, _wallShelf },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static bool TryPlanFacilityRoom(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            string type, List<RoomPropPlacement> into)
        {
            if (type == "ShopSales")
                return TryPlanShopSales(request, modules, into);

            AddCommercialWallFixtures(request, modules, BuildWallRuns(request), type, into);
            if (type == "PrisonDayroom")
            {
                request.SeatRole = RoomPropRole.Seating;
                request.SeatAnchorRole = RoomPropRole.Table;
                if (TryPlanDiningGroups(request, modules, into, 3))
                    return true;
            }
            else if (HasFacilityEssentials(type, into) && HasCommercialFixtureAccess(request, modules, into))
                return true;

            into.Clear();
            return false;
        }

        private static bool HasFacilityEssentials(string type, List<RoomPropPlacement> into) => type switch
        {
            "PrisonCell" => HasPlacedRole(into, RoomPropRole.Sleeping) && HasPlacedRole(into, RoomPropRole.Sanitary),
            "ShopDisplay" => HasPlacedRole(into, RoomPropRole.Counter) && HasPlacedRole(into, RoomPropRole.Storage),
            _ => HasPlacedRole(into, RoomPropRole.Storage),
        };

        private static bool TryPlanShopSales(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> into)
        {
            if (modules[0].Role != RoomPropRole.Counter)
                return false;

            var queues = new List<Rect>();
            var room = request.Interior;
            foreach (var x in new[] { room.width * .25f, room.width * .4f })
                TryAddCheckout(request, modules, new Vector2(room.xMin + x, room.yMin + 3.25f),
                    180f, -1f, into, queues);
            var checkouts = into.Count;
            AddCommercialWallFixtures(request, modules, BuildWallRuns(request), "ShopSales", into, 1);
            AddCommercialAisles(request, modules, into);
            for (var index = into.Count - 1; index >= checkouts; index--)
                if (OverlapsQueue(FootprintOf(into[index], modules[into[index].ModuleIndex]), queues))
                    into.RemoveAt(index);

            if (checkouts > 0 && HasPlacedRole(into, RoomPropRole.Storage) &&
                HasDedicatedRetailAccess(request, modules, into, checkouts))
                return true;
            into.Clear();
            return false;
        }
    }
}
#endif
