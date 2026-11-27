// Defines a single-storey motel with exterior guest entries and a separate service entrance.
#if UNITY_EDITOR
using System.Collections.Generic;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private const int MotelWidth = 14;
        private const int MotelDepth = 3;
        private const int MotelGuestBays = 6;

        internal static bool UsesMotelProgram(ResidentialHouseTemplate template) =>
            template != null && template.LotType == CityDistrictType.CityCore && template.DisplayName == "Motel";

        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceMotelRooms(int level, int width, int depth)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != MotelWidth || depth != MotelDepth)
                return (rooms, roomAt);

            for (var bay = 0; bay < MotelGuestBays; bay++)
            {
                var x = bay * 2;
                AddLargeRoom(rooms, roomAt, x + 1, 2, x + 2, 3, "Ensuite", RoomType.Bathroom);
                AddLargeRoom(rooms, roomAt, x, 0, x + 2, 3, $"Guest {bay + 1}", RoomType.Bedroom);
            }
            AddLargeRoom(rooms, roomAt, 12, 0, 14, 2, "Reception", RoomType.Reception);
            AddLargeRoom(rooms, roomAt, 12, 2, 14, 3, "Linen / housekeeping", RoomType.CleanUtility);
            return (rooms, roomAt);
        }

        private static HashSet<int> PickMotelDoorIndices(GenerationPlan plan, GeneratorSettings settings)
        {
            const int receptionDoor = 13;
            var doors = new HashSet<int> { receptionDoor, MotelWidth + 13 };
            for (var bay = 0; bay < MotelGuestBays; bay++)
                doors.Add(bay * 2);

            plan.PrimaryDoorSegmentIndex = receptionDoor;
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        private static List<int> MotelReachSeeds(int[,] roomAt, int level)
        {
            var starts = new List<int>(MotelGuestBays + 2);
            if (level != 0 || roomAt.GetLength(0) != MotelWidth || roomAt.GetLength(1) != MotelDepth)
                return starts;

            for (var bay = 0; bay < MotelGuestBays; bay++)
                starts.Add(roomAt[bay * 2, 0]);
            starts.Add(roomAt[13, 0]);
            starts.Add(roomAt[13, MotelDepth - 1]);
            return starts;
        }

        private static void ApplyMotelDoors(List<PlannedInteriorWallSegment> planned,
            HashSet<(int ix, int iz)> doorCells)
        {
            doorCells?.Clear();
            for (var index = 0; index < planned.Count; index++)
            {
                var wall = planned[index];
                var isDoor = TryWallCellPair(MotelWidth, MotelDepth, wall, out var a, out var b) &&
                    IsMotelEnsuiteDoor(CanonicalDoor(a.x, a.z, b.x, b.z));
                if (isDoor)
                {
                    AddCell(doorCells, a.x, a.z);
                    AddCell(doorCells, b.x, b.z);
                }
                if (wall.IsDoorway != isDoor)
                    planned[index] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                        wall.SegmentIndex, isDoor);
            }
        }

        private static bool IsMotelEnsuiteDoor((int ax, int az, int bx, int bz) edge) =>
            edge.ax == edge.bx && edge.ax < MotelGuestBays * 2 && edge.ax % 2 == 1 && edge.az == 1 && edge.bz == 2;
    }
}
#endif

