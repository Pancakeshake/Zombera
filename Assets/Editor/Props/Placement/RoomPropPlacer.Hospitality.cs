// Furnishes lodging rooms while preserving access between their entry, bed and ensuite.
#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static readonly RoomPropModule _guestDouble = new("Bed_Large_183x224x101_White",
            RoomPropRole.Sleeping, 1.82870f, 2.24211f, 1.12132f, 0f, true, 0f,
            "8df73b1513ae7a047bd4753d408a75b1", -.91444f, .91425f, -1.12132f, 1.12079f, frontIsNegativeZ: true);

        internal static string HospitalityRoomUse(string store, string type, string name) => (store, type, name) switch
        {
            ("hotel", "Bedroom", "Twin") => "HotelTwin",
            ("hotel", "Bedroom", _) => "HotelGuest",
            ("motel", "Bedroom", _) => "MotelGuest",
            (_, "Reception", _) => "HotelReception",
            (_, "Waiting" or "Lounge", _) => "HotelLobby",
            ("motel", "CleanUtility", _) => "MotelLinen",
            (_, "Storage" or "Stockroom" or "CleanUtility", _) => "HotelService",
            (_, _, "Laundry") => "HotelService",
            (_, _, "Wash-up") => "WashUp",
            (_, "CommercialKitchen", _) => "RestaurantKitchen",
            (_, _, "Bar") => "DiningBar",
            (_, "Dining", _) => "DiningGroups",
            (_, "Briefing", _) => "ConferenceRoom",
            (_, "Gym", _) => "HotelFitness",
            _ => type,
        };

        private static bool IsHospitalityRoom(string roomType) => roomType is
            "HotelGuest" or "MotelGuest" or "HotelTwin" or "HotelLobby" or "HotelReception"
            or "HotelService" or "MotelLinen" or "HotelFitness";

        private static IReadOnlyList<RoomPropModule> HospitalityModules(string roomType) => roomType switch
        {
            "HotelGuest" or "MotelGuest" => new[] { _guestDouble, _wallShelf, _prep, _seat },
            "HotelTwin" => new[] { _examCouch, _stationCot, _wallShelf, _prep },
            "HotelLobby" => new[] { _seat, _prep },
            "HotelReception" => new[] { _checkout, _seat },
            "HotelService" => new[] { _wallShelf, _prep },
            "MotelLinen" or "HotelFitness" => new[] { _wallShelf },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static bool TryPlanHospitality(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, List<RoomPropPlacement> into)
        {
            var walls = BuildWallRuns(request);
            if (roomType == "HotelTwin")
                return TryPlanTwinRoom(request, modules, walls, into);
            AddCommercialWallFixtures(request, modules, walls, roomType, into);
            var fits = roomType switch
            {
                "HotelGuest" or "MotelGuest" => HasPlacedRole(into, RoomPropRole.Sleeping),
                "HotelLobby" => HasPlacedRole(into, RoomPropRole.Seating),
                "HotelReception" => HasPlacedRole(into, RoomPropRole.Counter),
                _ => HasPlacedRole(into, RoomPropRole.Storage),
            };

            if (fits && HasCommercialFixtureAccess(request, modules, into))
                return true;
            into.Clear();
            return false;
        }

        private static bool TryPlanTwinRoom(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<WallRun> walls, List<RoomPropPlacement> into)
        {
            var preferred = FindIndustrialModule(modules, _examCouch.Guid);
            var compact = FindIndustrialModule(modules, _stationCot.Guid);
            if (!AddTwinBeds(request, modules, walls, preferred, into) &&
                !AddTwinBeds(request, modules, walls, compact, into))
                return false;
            var storage = IndexOfModuleForRole(modules, RoomPropRole.Storage);
            if (storage >= 0)
                AddCommercialWallFixtures(request, modules, walls, "HotelTwin", into, firstModule: storage);
            return true;
        }

        private static bool AddTwinBeds(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<WallRun> walls, int index, List<RoomPropPlacement> into)
        {
            if (index < 0)
                return false;
            foreach (var wall in walls)
            {
                AddCommercialWallRun(request, modules, wall, index, 2 - into.Count, into);
                if (into.Count == 2)
                    return true;
            }
            into.Clear();
            return false;
        }
    }
}
#endif
