// Plans teaching stations, study furniture and browseable library shelves.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static string EducationRoomUse(string store, string type, string name) => (store, type, name) switch
        {
            ("school", _, "Music room") => "SchoolMusic",
            ("school", _, "Practice 1" or "Practice 2") => "SchoolPractice",
            ("school", _, "Computer lab") => "SchoolComputers",
            ("school", _, "Wash-up") => "WashUp",
            ("school", "Auditorium", _) => "SchoolAssembly",
            ("school", "Laboratory", _) => "SchoolScience",
            ("school", "Dining", _) => "DiningGroups",
            ("school", "CommercialKitchen", _) => "CafeKitchen",
            ("library", _, "Stack hall") => "LibraryStacks",
            ("library", _, "Children's library") => "LibraryChildren",
            ("library", _, "Computer area") => "LibraryComputers",
            ("library", _, "Self-service") => "StationReception",
            (_, "Library", _) => "LibraryReading",
            (_, "Waiting" or "Lounge", _) => "LibraryLounge",
            (_, "Briefing" or "Interview", _) => "ConferenceRoom",
            (_, "Reception", _) => "StationReception",
            (_, "Workshop", _) => "SchoolWorkshop",
            (_, "Storage" or "Stockroom", _) => "StationStore",
            (_, "ChangeRoom", _) => "StationLocker",
            (_, "ExamRoom", _) => "MedicalExam",
            _ => type,
        };

        private static IReadOnlyList<RoomPropModule> EducationModules(string roomType) => roomType switch
        {
            "Classroom" => new[] { _diningTable, _diningChair, _checkout },
            "LibraryStacks" => new[] { _aisleShelf, _wallShelf },
            "LibraryReading" or "LibraryChildren" => new[] { _diningTable, _diningChair, _wallShelf },
            "LibraryLounge" => new[] { _seat, _wallShelf },
            "LibraryComputers" or "SchoolComputers" => new[] { _diningTable, _diningChair },
            "SchoolScience" => new[] { _diningTable, _diningChair, _sink, _wallShelf },
            "SchoolAssembly" or "SchoolPractice" => new[] { _seat },
            "SchoolMusic" => new[] { _seat, _wallShelf },
            "SchoolWorkshop" => new[] { _mixingBench, _wallShelf },
            _ => System.Array.Empty<RoomPropModule>(),
        };

        private static bool IsEducationFurnitureRoom(string roomType) => roomType is
            "Classroom" or "LibraryStacks" or "LibraryReading" or "LibraryChildren" or "LibraryLounge"
            or "LibraryComputers" or "SchoolComputers" or "SchoolScience" or "SchoolAssembly" or "SchoolMusic"
            or "SchoolPractice" or "SchoolWorkshop";

        private static bool TryPlanEducationRoom(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, List<RoomPropPlacement> into)
        {
            if (roomType is "Classroom" or "LibraryComputers" or "SchoolComputers")
                return TryPlanTeachingDesks(request, modules, roomType, into);

            if (AddEducationFixtures(request, modules, roomType, into))
                return true;

            into.Clear();
            return false;
        }

        private static bool AddEducationFixtures(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, List<RoomPropPlacement> into)
        {
            if (roomType == "SchoolAssembly")
                return AddAssemblySeats(request, modules, into);

            AddCommercialWallFixtures(request, modules, BuildWallRuns(request), roomType, into);
            switch (roomType)
            {
                case "LibraryStacks":
                    AddCommercialAisles(request, modules, into);
                    return into.Exists(p => p.Guid == _aisleShelf.Guid);
                case "LibraryReading":
                case "LibraryChildren":
                case "SchoolScience":
                    request.SeatRole = RoomPropRole.Seating;
                    request.SeatAnchorRole = RoomPropRole.Table;
                    return (roomType != "SchoolScience" || into.Exists(p => p.Guid == _sink.Guid)) &&
                           TryPlanDiningGroups(request, modules, into, roomType == "SchoolScience" ? 2 : 4);
                default:
                    return into.Count > 0;
            }
        }

        private static bool TryPlanTeachingDesks(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, string roomType, List<RoomPropPlacement> into)
        {
            request.SeatRole = RoomPropRole.Seating;
            request.SeatAnchorRole = RoomPropRole.Table;
            var teachingRoom = roomType == "Classroom";
            if (teachingRoom && !AddTeacherDesk(request, modules, into))
                return false;

            var room = request.Interior;
            var columns = room.width >= 8f ? 4 : 2;
            var back = room.yMax - (teachingRoom ? 1.85f : 1.1f);
            for (var z = room.yMin + 1.65f; z <= back; z += 2.15f)
                for (var column = 0; column < columns; column++)
                {
                    var x = Mathf.Lerp(room.xMin, room.xMax, (column + .5f) / columns);
                    AddTeachingDesk(request, modules, into, new Vector2(x, z));
                }
            if (into.Count >= (teachingRoom ? 13 : 4))
                return true;

            into.Clear();
            return false;
        }

        private static bool AddTeacherDesk(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            if (modules.Count < 3 || modules[2].Role != RoomPropRole.Counter)
                return false;

            var room = request.Interior;
            return TryAddCommercialFixture(request, modules, 2,
                new Vector2(room.center.x, room.yMax - .8f), 180f, into);
        }

        private static void AddTeachingDesk(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into, Vector2 point)
        {
            var table = modules[0];
            var chair = modules[1];
            var desk = new RoomPropPlacement(table.Prefab, new Vector3(point.x, table.BelowPivot, point.y),
                0f, table.Role, 0, table.Guid);
            var seat = BuildSeat(modules, request, desk, table, chair, false, 0f);
            into.Add(desk);
            into.Add(seat);
            if (!HasWalkableAccess(request, modules, into))
                into.RemoveRange(into.Count - 2, 2);
        }

        private static bool AddAssemblySeats(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, List<RoomPropPlacement> into)
        {
            var room = request.Interior;
            for (var z = room.yMin + 1.65f; z < room.yMax - 2.5f; z += 1.6f)
                for (var x = room.xMin + 1.4f; x < room.xMax - 1.2f; x += 1.25f)
                {
                    if (Mathf.Abs(x - room.center.x) < 1.25f)
                        continue;
                    TryAddCommercialFixture(request, modules, 0, new Vector2(x, z), 0f, into);
                }
            return into.Count > 0;
        }
    }
}
#endif
