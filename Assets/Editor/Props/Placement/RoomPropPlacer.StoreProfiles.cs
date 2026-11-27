// Fixture sets and checkout capacity for the named stores.
#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static readonly RoomPropModule _mixingBench = Module("WorkbenchTable_URP Variant",
            "5141369e6219a61478156ffe94f54427", RoomPropRole.Counter, -1.017f, .984f, -.376f, .375f);
        private static readonly RoomPropModule _cementPallet = Module("SM_PalletCement Variant Variant Variant",
            "7ccffd5e7232174418637b4a29cb908e", RoomPropRole.Storage, -.503f, .511f, -.581f, .624f);
        private static readonly RoomPropModule _diningTable = Module("Table20 Variant",
            "04c119184113b7a46964f1cd7f83bd20", RoomPropRole.Table, -.600f, .600f, -.370f, .370f, true);
        private static readonly RoomPropModule _diningChair = Module("Chair01 Variant",
            "1835c9cb5a26b1f489297678ffcdc49b", RoomPropRole.Seating, -.202f, .202f, -.238f, .235f, true);
        private static readonly RoomPropModule _staffLocker = Module("Locker01Closed_URP Variant",
            "5c1a59b70711f89419f30d16cae660d7", RoomPropRole.Storage, -.26f, .26f, -.26f, .26f);

        internal static int DedicatedCheckoutCount(string store) => store switch
        {
            "hardware" => 3,
            "supermarket" => 4,
            _ => 1,
        };

        internal static void UseRestroomFixtures(RoomPlacementRequest request, List<RoomPropModule> modules)
        {
            modules.RemoveAll(module => module.Role == RoomPropRole.Bathing);
            request.PreferredGroups.RemoveAll(group => group.Role == RoomPropRole.Bathing);
            request.FillRoles.RemoveAll(role => role == RoomPropRole.Bathing);
        }

        internal static IReadOnlyList<RoomPropModule> StoreProfileModules(string roomType, string store) =>
            (store, roomType) switch
            {
                ("gas", "SalesFloor") => new[] { _checkout, _wallShelf, _aisleShelf, _coldCabinet },
                ("gas", "CoffeeCounter") => new[] { _prep, _coldCabinet, _seat },
                ("hardware", "SalesFloor") => new[] { _checkout, _wallShelf, _aisleShelf },
                ("hardware", "Paint") or ("hardware", "GardenCentre") => new[] { _wallShelf, _aisleShelf },
                ("hardware", "PaintMixing") => new[] { _mixingBench, _wallShelf },
                ("hardware", "OrderPickup") => new[] { _checkout, _wallShelf },
                ("hardware", "Receiving") => new[] { _cementPallet },
                (_, "DiningGroups" or "ConferenceRoom") => new[] { _diningTable, _diningChair },
                ("restaurant", "StaffLockers") => new[] { _staffLocker, _diningTable, _diningChair },
                (_, "CafeDining" or "DiningBar") => new[] { _prep, _diningTable, _diningChair },
                (_, "HostWaiting") => new[] { _checkout, _seat },
                (_, "RestaurantKitchen" or "CafeKitchen") => new[] { _prep, _oven, _sink, _fridge },
                (_, "ColdPrep") => new[] { _prep, _sink, _fridge },
                (_, "DishReturn") => new[] { _prep, _wallShelf },
                (_, "WashUp") => new[] { _sink, _prep },
                (_, "ServiceStation") => new[] { _prep, _wallShelf },
                ("bank" or "post-office", _) when IsCivicServiceRoom(roomType) => CivicServiceModules(roomType),
                ("warehouse" or "factory", _) when IsIndustrialFurnitureRoom(roomType) => IndustrialModules(roomType),
                ("hospital" or "clinic" or "police" or "school" or "gym" or "mall" or "prison", _) when IsHealthcareRoom(roomType) => HealthcareModules(roomType),
                ("police" or "fire" or "school" or "library" or "gym" or "office-tower" or "mall" or "prison", _)
                    when IsStationFurnitureRoom(roomType) => StationModules(roomType),
                ("prison", _) when IsActivityRoom(roomType) => ActivityModules(roomType),
                ("prison" or "gun-store", _) when IsFacilityRoom(roomType) => FacilityModules(roomType),
                ("school" or "library", _) when IsEducationFurnitureRoom(roomType) => EducationModules(roomType),
                ("hotel" or "motel", _) when IsHospitalityRoom(roomType) => HospitalityModules(roomType),
                ("gym" or "church", _) when IsActivityRoom(roomType) => ActivityModules(roomType),
                ("office-tower" or "mall", _) when IsOfficeMallRoom(roomType) => OfficeMallModules(roomType),
                ("shed", _) when IsIndustrialFurnitureRoom(roomType) => IndustrialModules(roomType),
                _ => SharedBuildingModules(roomType),
            };
    }
}
#endif
