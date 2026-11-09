#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string GymDisplayName = "Gym";

        internal static bool UsesGymProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == GymDisplayName;

        /// <summary>The GY2 reference gym as a fixed 16x11 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceGymRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 16 || depth != 11)
                return (rooms, roomAt);

            AddGymRoom(rooms, roomAt, "Training floor", RoomType.Gym, (0, 0, 5, 3), (0, 3, 8, 11));
            AddGymRoom(rooms, roomAt, "Circulation", RoomType.Hallway,
                (5, 2, 11, 3), (8, 3, 12, 5), (12, 4, 13, 10), (8, 5, 9, 8));
            AddGymRoom(rooms, roomAt, "Vestibule", RoomType.Entry, (7, 0, 9, 1));
            AddGymRoom(rooms, roomAt, "Reception", RoomType.Reception, (5, 0, 7, 1), (5, 1, 9, 2));
            AddGymRoom(rooms, roomAt, "Personal training", RoomType.Physio, (9, 0, 11, 2));
            AddGymRoom(rooms, roomAt, "Office", RoomType.Office, (11, 0, 13, 2));
            AddGymRoom(rooms, roomAt, "First aid", RoomType.ExamRoom, (13, 0, 14, 2));
            AddGymRoom(rooms, roomAt, "Staff room", RoomType.StaffRoom, (14, 0, 16, 2));
            AddGymRoom(rooms, roomAt, "Staff corridor", RoomType.Hallway, (11, 2, 16, 3));
            AddGymRoom(rooms, roomAt, "Cleaning", RoomType.Utility, (12, 3, 14, 4));
            AddGymRoom(rooms, roomAt, "Equipment store", RoomType.Storage, (14, 3, 16, 4));
            AddGymRoom(rooms, roomAt, "Accessible changing / WC", RoomType.Bathroom, (13, 4, 16, 5));
            AddGymRoom(rooms, roomAt, "Changing B", RoomType.LockerRoom, (13, 5, 16, 8));
            AddGymRoom(rooms, roomAt, "Changing A", RoomType.LockerRoom, (13, 8, 16, 11));
            AddGymRoom(rooms, roomAt, "Spin studio", RoomType.Gym, (9, 5, 12, 8));
            AddGymRoom(rooms, roomAt, "Group fitness studio", RoomType.Gym, (8, 8, 12, 11));
            AddGymRoom(rooms, roomAt, "Studio store", RoomType.Storage, (12, 10, 13, 11));
            return (rooms, roomAt);
        }

        private static int AddGymRoom(List<RoomRegion> rooms, int[,] roomAt, string name,
            RoomType type, params (int x0, int z0, int x1, int z1)[] spans)
        {
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = int.MinValue;
            var maxZ = int.MinValue;
            foreach (var span in spans)
            {
                minX = Mathf.Min(minX, span.x0);
                minZ = Mathf.Min(minZ, span.z0);
                maxX = Mathf.Max(maxX, span.x1);
                maxZ = Mathf.Max(maxZ, span.z1);
            }

            var index = rooms.Count;
            rooms.Add(new RoomRegion(minX, minZ, maxX, maxZ, name, type));
            foreach (var span in spans)
            for (var x = span.x0; x < span.x1; x++)
            for (var z = span.z0; z < span.z1; z++)
                if (x >= 0 && z >= 0 && x < roomAt.GetLength(0) && z < roomAt.GetLength(1) &&
                    roomAt[x, z] < 0)
                    roomAt[x, z] = index;
            return index;
        }

        /// <summary>Front double door x=7,8; fire exit west at Training floor z=10; staff exit east at z=2.</summary>
        private static HashSet<int> PickGymDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 16 && groundDepth == 11)
            {
                doors.Add(7);
                doors.Add(8);
                doors.Add(42);
                doors.Add(45);
            }

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>A one-storey gym has no stair cores.</summary>
        private static List<LargeCoreRect> GymCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>The vestibule, training floor and staff corridor own the four exterior doors.</summary>
        private static List<int> GymReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>(3);
            if (level != 0 || width != 16 || depth != 11)
                return seeds;
            AddGymSeed(seeds, roomAt, 7, 0);
            AddGymSeed(seeds, roomAt, 8, 0);
            AddGymSeed(seeds, roomAt, 0, 10);
            AddGymSeed(seeds, roomAt, 15, 2);
            return seeds;
        }

        private static void AddGymSeed(List<int> seeds, int[,] roomAt, int ix, int iz)
        {
            var room = roomAt[ix, iz];
            if (room >= 0 && !seeds.Contains(room))
                seeds.Add(room);
        }
    }
}
#endif
