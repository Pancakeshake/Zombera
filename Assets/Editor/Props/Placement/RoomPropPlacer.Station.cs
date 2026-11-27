// Fits station furnishings around public, staff and apparatus circulation.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static readonly RoomPropModule _stationCot = new("Cot_139x75x82_White",
            RoomPropRole.Sleeping, 1.38536f, .75133f, .37567f, 0f, true, 0f,
            "61e3a6983a68bd94a90b90080e53cc04", -.69268f, .69268f, -.37567f, .37567f, frontIsNegativeZ: true);
        private static readonly RoomPropModule _stationToilet = new("Toilet_039x059x081_White",
            RoomPropRole.Sanitary, .38978f, .59339f, .34081f, 0f, true, 0f,
            "3a5fd55b6aa0c0148ad2222a4f94d761", -.19489f, .19489f, -.34081f, .25258f, frontIsNegativeZ: true);

        internal static string StationRoomUse(string station, string type, string name) => (station, type, name) switch
        {
            ("fire", _, "Decontamination") => "StationWash",
            ("fire", _, "Laundry") => "StationLaundry",
            ("fire", _, "Medical supplies") => "StationStore",
            ("fire", "Bedroom", _) => "StationBunk",
            ("fire", "CommercialKitchen", _) => "CafeKitchen",
            ("fire", "Dining", _) => "ConferenceRoom",
            ("police", "Office", "Report writing") => "StationReportWriting",
            (_, "Reception", _) => "StationReception",
            (_, "Booking", _) => "StationBooking",
            (_, "ChangeRoom" or "LockerRoom", _) => "StationLocker",
            (_, "Records" or "Evidence" or "Storage" or "Stockroom", _) => "StationStore",
            (_, "Workshop", _) => "StationWorkshop",
            (_, "Briefing" or "Interview", _) => "ConferenceRoom",
            (_, "Waiting" or "Lounge", _) => "StationLounge",
            (_, "Gym", _) => "StationGym",
            (_, "JailCell", _) => "StationHolding",
            (_, "ExamRoom", _) => "MedicalExam",
            _ => type,
        };

        internal static bool IsStationFurnitureRoom(string roomType) => roomType is
            "StationReception" or "StationBooking" or "StationLocker" or "StationStore" or "StationWorkshop"
            or "StationWash" or "StationLaundry" or "StationLounge" or "StationGym" or "StationBunk" or "StationHolding"
            or "StationReportWriting";

        private static IReadOnlyList<RoomPropModule> StationModules(string roomType) => roomType switch
        {
            "StationReception" or "StationBooking" => new[] { _checkout, _seat },
            "StationLocker" => new[] { _staffLocker },
            "StationStore" or "StationGym" => new[] { _wallShelf },
            "StationWorkshop" => new[] { _mixingBench, _wallShelf },
            "StationWash" => new[] { _sink, _prep },
            "StationLaundry" => new[] { _prep, _wallShelf },
            "StationLounge" => new[] { _seat, _prep },
            "StationBunk" => new[] { _stationCot },
            "StationHolding" => new[] { _stationCot, _stationToilet },
            "StationReportWriting" => new[] { _diningTable, _diningChair },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static bool TryPlanStationRoom(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, List<RoomPropPlacement> into)
        {
            if (roomType == "StationReportWriting")
                return TryPlanReportDesks(request, modules, into);

            var clearance = request.DoorFrontClearance;
            if (roomType == "StationBooking")
                request.DoorFrontClearance = 1.4f;
            AddCommercialWallFixtures(request, modules, BuildWallRuns(request), roomType, into);
            request.DoorFrontClearance = clearance;
            if (HasStationFixtures(roomType, into) && HasCommercialFixtureAccess(request, modules, into))
                return true;

            into.Clear();
            return false;
        }

        private static bool TryPlanReportDesks(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            var table = modules[0];
            if (table.Role != RoomPropRole.Table)
                return false;
            request.SeatRole = RoomPropRole.Seating;
            request.SeatAnchorRole = RoomPropRole.Table;
            var room = request.Interior;
            for (var i = 0; i < 3; i++)
            {
                var point = new Vector2(Mathf.Lerp(room.xMin, room.xMax, (i + 1f) / 4f), room.yMin + 1.15f);
                AddReportDesk(request, modules, into, point);
            }
            if (into.Count >= 4)
                return true;
            into.Clear();
            return false;
        }

        private static void AddReportDesk(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> into, Vector2 point)
        {
            var table = modules[0];
            var desk = new RoomPropPlacement(table.Prefab, new Vector3(point.x, table.BelowPivot, point.y),
                0f, table.Role, 0, table.Guid);
            var group = new List<RoomPropPlacement> { desk };
            FillSeatsAroundAnchor(request, modules, group);
            for (var i = 1; i < group.Count; i++)
            {
                if (group[i].Pivot.z <= point.y)
                    continue;
                into.Add(desk);
                into.Add(group[i]);
                if (!HasWalkableAccess(request, modules, into))
                    into.RemoveRange(into.Count - 2, 2);
                return;
            }
        }

        private static bool HasStationFixtures(string roomType, List<RoomPropPlacement> into) => roomType switch
        {
            "StationReception" or "StationBooking" or "StationWorkshop" or "StationLaundry" =>
                HasPlacedRole(into, RoomPropRole.Counter),
            "StationLocker" or "StationStore" or "StationGym" => HasPlacedRole(into, RoomPropRole.Storage),
            "StationWash" => into.Exists(prop => prop.Guid == _sink.Guid),
            "StationLounge" => HasPlacedRole(into, RoomPropRole.Seating),
            "StationBunk" => HasPlacedRole(into, RoomPropRole.Sleeping),
            "StationHolding" => HasPlacedRole(into, RoomPropRole.Sleeping) && HasPlacedRole(into, RoomPropRole.Sanitary),
            _ => false,
        };
    }
}
#endif
