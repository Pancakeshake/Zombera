// Defines the compact outpatient clinic's ground-floor program.
#if UNITY_EDITOR
using System.Collections.Generic;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal static bool UsesClinicProgram(ResidentialHouseTemplate template) =>
            template != null && template.LotType == CityDistrictType.Hospital && template.DisplayName == "Clinic";

        private const int ClinicWidth = 8;
        private const int ClinicDepth = 5;

        private static readonly (string Name, RoomType Type, int X0, int Z0, int X1, int Z1)[] ClinicRooms =
        {
            ("Reception", RoomType.Reception, 0, 0, 2, 2),
            ("Waiting", RoomType.Waiting, 2, 0, 6, 2),
            ("Accessible WC", RoomType.Bathroom, 6, 0, 8, 2),
            ("Corridor", RoomType.Hallway, 0, 2, 8, 3),
            ("Exam 1", RoomType.ExamRoom, 0, 3, 2, 5),
            ("Exam 2", RoomType.ExamRoom, 2, 3, 4, 5),
            ("Staff room", RoomType.StaffRoom, 4, 3, 6, 5),
            ("Clinical supplies", RoomType.Storage, 6, 3, 8, 5),
        };

        private static readonly (int Ax, int Az, int Bx, int Bz)[] ClinicDoors =
        {
            (1, 0, 2, 0), (1, 1, 1, 2), (4, 1, 4, 2), (6, 1, 6, 2),
            (1, 2, 1, 3), (3, 2, 3, 3), (5, 2, 5, 3), (6, 2, 6, 3),
        };

        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceClinicRooms(int level, int width, int depth)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != ClinicWidth || depth != ClinicDepth)
                return (rooms, roomAt);

            foreach (var room in ClinicRooms)
                AddLargeRoom(rooms, roomAt, room.X0, room.Z0, room.X1, room.Z1, room.Name, room.Type);
            return (rooms, roomAt);
        }

        private static void ApplyClinicDoors(int[,] roomAt, List<PlannedInteriorWallSegment> planned,
            HashSet<(int ix, int iz)> doorCells)
        {
            var wanted = new HashSet<(int, int, int, int)>(ClinicDoors);
            doorCells?.Clear();
            for (var index = 0; index < planned.Count; index++)
            {
                var wall = planned[index];
                var isDoor = TryWallCellPair(roomAt.GetLength(0), roomAt.GetLength(1), wall, out var a, out var b)
                    && wanted.Contains(CanonicalDoor(a.x, a.z, b.x, b.z));
                if (isDoor && doorCells != null)
                {
                    AddCell(doorCells, a.x, a.z);
                    AddCell(doorCells, b.x, b.z);
                }
                if (wall.IsDoorway != isDoor)
                    planned[index] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                        wall.SegmentIndex, isDoor);
            }
        }

        private static HashSet<int> PickClinicDoorIndices(GenerationPlan plan, GeneratorSettings settings)
        {
            const int publicDoor = 3;
            var doors = new HashSet<int> { publicDoor, 2 * ClinicWidth + ClinicDepth + 2 };
            plan.PrimaryDoorSegmentIndex = publicDoor;
            settings.GroundDoorCount = doors.Count;
            return doors;
        }
    }
}
#endif
