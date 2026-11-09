#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string RestaurantDisplayName = "Restaurant";

        internal static bool UsesRestaurantProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == RestaurantDisplayName;

        /// <summary>The RS1a reference restaurant as a fixed cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceRestaurantRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 14 || depth != 12)
                return (rooms, roomAt);

            AddRestaurantRoom(rooms, roomAt, "Receiving", RoomType.Stockroom, (0, 10, 2, 12));
            AddRestaurantRoom(rooms, roomAt, "Dry store", RoomType.Stockroom, (2, 11, 4, 12));
            AddRestaurantRoom(rooms, roomAt, "Freezer", RoomType.Storage, (0, 9, 2, 10));
            AddRestaurantRoom(rooms, roomAt, "Cold store", RoomType.Storage, (0, 8, 2, 9));
            AddRestaurantRoom(rooms, roomAt, "Cold prep", RoomType.CommercialKitchen, (2, 8, 4, 11));
            AddRestaurantRoom(rooms, roomAt, "Kitchen", RoomType.CommercialKitchen,
                (4, 8, 8, 12), (8, 10, 9, 12));
            AddRestaurantRoom(rooms, roomAt, "Dish return", RoomType.CommercialKitchen, (9, 10, 10, 12));
            AddRestaurantRoom(rooms, roomAt, "Wash-up", RoomType.CommercialKitchen, (10, 11, 14, 12));
            AddRestaurantRoom(rooms, roomAt, "Cleaning", RoomType.Utility, (10, 10, 12, 11));
            AddRestaurantRoom(rooms, roomAt, "Staff WC", RoomType.Bathroom, (12, 10, 14, 11));
            AddRestaurantRoom(rooms, roomAt, "Service passage", RoomType.Hallway,
                (8, 9, 14, 10), (8, 7, 9, 9));
            AddRestaurantRoom(rooms, roomAt, "Staff / lockers", RoomType.StaffRoom, (9, 7, 12, 9));
            AddRestaurantRoom(rooms, roomAt, "Office", RoomType.Office, (12, 7, 14, 9));
            AddRestaurantRoom(rooms, roomAt, "Service station", RoomType.Storage, (3, 7, 5, 8));
            AddRestaurantRoom(rooms, roomAt, "WC", RoomType.Bathroom, (8, 6, 9, 7));
            AddRestaurantRoom(rooms, roomAt, "Accessible WC", RoomType.Bathroom, (9, 6, 11, 7));
            AddRestaurantRoom(rooms, roomAt, "Toilet lobby", RoomType.Hallway, (8, 5, 11, 6));
            AddRestaurantRoom(rooms, roomAt, "Bar", RoomType.Dining, (8, 2, 11, 5));
            AddRestaurantRoom(rooms, roomAt, "Private dining", RoomType.Dining, (0, 0, 4, 3));
            AddRestaurantRoom(rooms, roomAt, "Vestibule", RoomType.Entry, (4, 0, 7, 1));
            AddRestaurantRoom(rooms, roomAt, "Host / waiting", RoomType.LivingRoom, (4, 1, 7, 2));
            AddRestaurantRoom(rooms, roomAt, "Main dining", RoomType.Dining,
                (0, 7, 3, 8), (5, 7, 8, 8), (0, 3, 8, 7), (4, 2, 8, 3), (7, 0, 10, 2));
            return (rooms, roomAt);
        }

        private static int AddRestaurantRoom(List<RoomRegion> rooms, int[,] roomAt, string name,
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

        /// <summary>Front door at x=5, receiving at left z=11 and the staff exit at right z=9.</summary>
        private static HashSet<int> PickRestaurantDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 14 && groundDepth == 12)
            {
                doors.Add(5);
                doors.Add(39);
                doors.Add(49);
            }

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>A one-storey restaurant has no stair cores.</summary>
        private static List<LargeCoreRect> RestaurantCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>SE-A car park and SE-B terrace on the ground floor.</summary>
        private static List<RectInt> RestaurantCutouts(int level) =>
            level == 0
                ? new List<RectInt> { new(10, 0, 4, 2), new(11, 2, 3, 5) }
                : new List<RectInt>();

        /// <summary>The two cut-edge doors: Main dining to car park and Bar to terrace.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> RestaurantCutoutDoors(int level) =>
            level == 0
                ? new List<(Vector2Int owned, Vector2Int cut)>
                {
                    (new Vector2Int(9, 0), new Vector2Int(10, 0)),
                    (new Vector2Int(10, 2), new Vector2Int(11, 2))
                }
                : new List<(Vector2Int owned, Vector2Int cut)>();
    }
}
#endif
