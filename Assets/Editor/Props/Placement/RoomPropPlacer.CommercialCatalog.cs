// Curated, reusable fixture envelopes for ordinary commercial rooms.
#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static readonly RoomPropModule _checkout = Module("Table43 Variant",
            "72e3cbcfb269f4f449f1dbeb40d930b7", RoomPropRole.Counter, -.600f, .600f, -.301f, .301f);
        private static readonly RoomPropModule _wallShelf = Module("Bookcase_112x46x235_Cream",
            "255489ea31fad524baeccb7ba9452172", RoomPropRole.Storage, -.561f, .561f, -.237f, .222f);
        private static readonly RoomPropModule _aisleShelf = Module("Shelf3m_URP Variant",
            "fd31aa4274dea0c4cbc6f32378f1ac17", RoomPropRole.Storage, -1.5f, 1.5f, -.75f, .75f, true);
        private static readonly RoomPropModule _prep = Module("Table02_URP Variant",
            "93b83cce5e9c63542955749069469ac5", RoomPropRole.Counter, -.619f, .624f, -.35f, .35f);
        private static readonly RoomPropModule _oven = Module("KitchenOven_061x043x070_White",
            "146907243551bde44a49ba657b92ff96", RoomPropRole.Appliance, -.3041f, .3041f, -.264f, .172f);
        private static readonly RoomPropModule _sink = Module("CabinetBase_E_Sink_084x060x092_White",
            "4f099b94baf3921438e4e61edad71a03", RoomPropRole.Counter, -.839f, .003f, -.05f, .547f);
        private static readonly RoomPropModule _fridge = Module("Refrigerator_093x093x185_White",
            "cd4199ccc375bdf448a3657265959402", RoomPropRole.Storage, -.465f, .465f, -.51f, .42f);
        private static readonly RoomPropModule _seat = Module("Chair01 Variant",
            "1835c9cb5a26b1f489297678ffcdc49b", RoomPropRole.Seating, -.202f, .202f, -.238f, .235f);
        private static readonly RoomPropModule _clothingRack = Module("Hanger_URP Variant",
            "a638e939d96415642bb6c12775040b43", RoomPropRole.Storage, -.75f, .75f, -.32f, .32f, true);
        private static readonly RoomPropModule _fittingMirror = Module("SM_Mirror Variant Variant",
            "a15296e787ec1e54f8411a2769cb5adb", RoomPropRole.Accessory, -.38f, .38f, -.10f, .10f,
            mountHeight: 1.05f);

        internal static bool IsCommercialFurnitureRoom(string roomType) =>
            roomType is "SalesFloor" or "Stockroom" or "CommercialKitchen" or "ChangeRoom";

        private static readonly RoomPropModule _coldCabinet = Module("Refrigerator_093x093x185_White",
            "cd4199ccc375bdf448a3657265959402", RoomPropRole.Appliance, -.465f, .465f, -.51f, .42f);

        internal static bool IsDedicatedRetailRoom(string roomType) =>
            IsCivicServiceRoom(roomType) || IsIndustrialFurnitureRoom(roomType) || IsHealthcareRoom(roomType) ||
            IsStationFurnitureRoom(roomType) || IsEducationFurnitureRoom(roomType) || IsHospitalityRoom(roomType) ||
            IsActivityRoom(roomType) || IsOfficeMallRoom(roomType) || IsFacilityRoom(roomType) ||
            roomType is "SalesFloor" or "Stockroom" or "Receiving" or "CommercialKitchen" or "Pharmacy" or "ColdRoom"
                or "ExamRoom" or "Reception" or "CoffeeCounter" or "Paint" or "GardenCentre" or "PaintMixing" or "OrderPickup"
                or "DiningGroups" or "DiningBar" or "HostWaiting" or "RestaurantKitchen" or "ColdPrep"
                or "DishReturn" or "WashUp" or "ServiceStation" or "CafeDining" or "CafeKitchen" or "StaffLockers"
                or "ConferenceRoom";

        internal static IReadOnlyList<RoomPropModule> DedicatedRetailModules(string roomType) => roomType switch
        {
            "SalesFloor" => new[] { _checkout, _wallShelf, _aisleShelf },
            "Pharmacy" => new[] { _prep, _wallShelf, _coldCabinet },
            "ColdRoom" => new[] { _coldCabinet, _wallShelf },
            "ExamRoom" => new[] { _prep, _seat, _wallShelf },
            "Reception" => new[] { _checkout, _seat },
            "Receiving" => new[] { _wallShelf },
            _ => CommercialModules(roomType),
        };

        internal static IReadOnlyList<RoomPropModule> CommercialModules(string roomType, bool clothingShop = false) => roomType switch
        {
            "SalesFloor" when clothingShop => new[] { _checkout, _wallShelf, _clothingRack },
            "SalesFloor" => new[] { _checkout, _wallShelf, _aisleShelf },
            "Stockroom" => new[] { _wallShelf },
            "CommercialKitchen" => new[] { _prep, _oven, _sink, _fridge },
            "ChangeRoom" => new[] { _seat, _fittingMirror, _wallShelf },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static RoomPropModule Module(string name, string guid, RoomPropRole role,
            float minX, float maxX, float minZ, float maxZ, bool freestanding = false, float mountHeight = 0f) =>
            new(name, role, maxX - minX, maxZ - minZ, -minZ, 0f, !freestanding, mountHeight, guid,
                minX, maxX, minZ, maxZ, freestanding: freestanding);
    }
}
#endif
