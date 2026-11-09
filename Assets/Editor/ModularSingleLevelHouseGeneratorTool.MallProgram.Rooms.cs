#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private const int MallWidth = 44;
        private const int MallDepth = 34;

        /// <summary>The 87 room rects, ported one call per python room(...) call. Rects are inclusive.</summary>
        private static void BuildMallRooms(List<RoomRegion> rooms, int[,] roomAt)
        {
            MallRoom(rooms, roomAt, "Service corridor N", RoomType.Hallway,
                R(0, 0, 17, 32), R(0, 43, 33, 33), R(43, 43, 17, 32));
            MallRoom(rooms, roomAt, "Service corridor SW", RoomType.Hallway,
                R(0, 14, 0, 0), R(0, 0, 1, 14), R(1, 16, 14, 14), R(16, 16, 15, 20), R(14, 14, 1, 8));
            MallRoom(rooms, roomAt, "Service corridor SE", RoomType.Hallway,
                R(29, 29, 0, 8), R(30, 42, 1, 1), R(43, 43, 0, 14), R(27, 42, 14, 14), R(27, 27, 15, 20));
            MallRoom(rooms, roomAt, "North concourse", RoomType.Concourse, R(1, 42, 21, 22));
            MallRoom(rooms, roomAt, "South concourse", RoomType.Concourse, R(1, 42, 9, 10));
            MallRoom(rooms, roomAt, "West concourse", RoomType.Concourse, R(6, 9, 15, 20));
            MallRoom(rooms, roomAt, "East concourse", RoomType.Concourse, R(34, 37, 15, 20));
            MallRoom(rooms, roomAt, "Atrium", RoomType.Concourse, R(17, 26, 11, 20));
            MallRoom(rooms, roomAt, "Arrival lobby", RoomType.Concourse, R(19, 24, 2, 8));
            MallRoom(rooms, roomAt, "Main entrance", RoomType.Concourse, R(19, 24, 0, 1));
            MallRoom(rooms, roomAt, "West entrance", RoomType.Concourse, R(0, 5, 15, 16));
            MallRoom(rooms, roomAt, "East entrance", RoomType.Concourse, R(38, 43, 15, 16));

            MallRoom(rooms, roomAt, "Toilets W", RoomType.Bathroom, R(1, 5, 19, 20));
            MallRoom(rooms, roomAt, "Accessible WC W", RoomType.Bathroom, R(1, 2, 17, 18));
            MallRoom(rooms, roomAt, "Family room W", RoomType.Bathroom, R(3, 5, 17, 18));
            MallRoom(rooms, roomAt, "Toilets E", RoomType.Bathroom, R(38, 42, 19, 20));
            MallRoom(rooms, roomAt, "Family room E", RoomType.Bathroom, R(38, 40, 17, 18));
            MallRoom(rooms, roomAt, "Accessible WC E", RoomType.Bathroom, R(41, 42, 17, 18));

            MallRoomMinus(rooms, roomAt, "Department store", RoomType.SalesFloor, new[] { R(1, 4, 31, 32) },
                R(1, 12, 23, 32));
            MallRoom(rooms, roomAt, "Department store stockroom", RoomType.Stockroom, R(1, 4, 31, 32));
            MallRoomMinus(rooms, roomAt, "Supermarket", RoomType.SalesFloor, new[] { R(39, 42, 31, 32) },
                R(31, 42, 23, 32));
            MallRoom(rooms, roomAt, "Supermarket stockroom", RoomType.Stockroom, R(39, 42, 31, 32));
            MallRoomMinus(rooms, roomAt, "Home & electronics", RoomType.SalesFloor, new[] { R(1, 3, 1, 2) },
                R(1, 13, 1, 8));
            MallRoom(rooms, roomAt, "Home & electronics stockroom", RoomType.Stockroom, R(1, 3, 1, 2));

            foreach (var (n, a, b) in new[]
                     {
                         ("Fashion N", 13, 14), ("Shoes", 15, 16), ("Books N", 27, 28), ("Toys", 29, 30)
                     })
            {
                MallRoom(rooms, roomAt, n, RoomType.SalesFloor, R(a, b, 23, 29));
                MallRoom(rooms, roomAt, n + " stockroom", RoomType.Stockroom, R(a, b, 30, 32));
            }

            MallRoomMinus(rooms, roomAt, "Cinema foyer", RoomType.Waiting, new[] { R(17, 18, 25, 26) },
                R(17, 26, 23, 26));
            MallRoom(rooms, roomAt, "Concessions", RoomType.SalesFloor, R(17, 18, 25, 26));
            MallRoom(rooms, roomAt, "Screen 1", RoomType.Auditorium, R(17, 19, 27, 32));
            MallRoom(rooms, roomAt, "Screen 2", RoomType.Auditorium, R(20, 23, 27, 32));
            MallRoom(rooms, roomAt, "Screen 3", RoomType.Auditorium, R(24, 26, 27, 32));

            foreach (var (n, z) in new[] { ("Jewellery", 19), ("Beauty W", 17), ("Optical", 15) })
            {
                MallRoom(rooms, roomAt, n, RoomType.SalesFloor, R(10, 13, z, z + 1));
                MallRoom(rooms, roomAt, n + " stockroom", RoomType.Stockroom, R(14, 15, z, z + 1));
            }

            foreach (var (n, z) in new[] { ("Travel", 19), ("Gifts", 17), ("Pharmacy", 15) })
            {
                MallRoom(rooms, roomAt, n, n == "Pharmacy" ? RoomType.Pharmacy : RoomType.SalesFloor,
                    R(30, 33, z, z + 1));
                MallRoom(rooms, roomAt, n + " stockroom", RoomType.Stockroom, R(28, 29, z, z + 1));
            }

            foreach (var (n, a, b) in new[]
                     {
                         ("Sports", 1, 5), ("Fashion W", 6, 10), ("Homewares", 11, 16),
                         ("Fashion E1", 27, 31), ("Fashion E2", 32, 36), ("Variety", 37, 42)
                     })
            {
                MallRoom(rooms, roomAt, n, RoomType.SalesFloor, R(a, b, 11, 12));
                MallRoom(rooms, roomAt, n + " stockroom", RoomType.Stockroom, R(a, b, 13, 13));
            }

            MallRoom(rooms, roomAt, "Phones", RoomType.SalesFloor, R(16, 18, 6, 8));
            MallRoom(rooms, roomAt, "Phones stockroom", RoomType.Stockroom, R(15, 15, 6, 8));
            MallRoom(rooms, roomAt, "Fashion S", RoomType.SalesFloor, R(16, 18, 0, 5));
            MallRoom(rooms, roomAt, "Fashion S stockroom", RoomType.Stockroom, R(15, 15, 0, 5));
            MallRoom(rooms, roomAt, "Books S", RoomType.SalesFloor, R(25, 27, 6, 8));
            MallRoom(rooms, roomAt, "Books S stockroom", RoomType.Stockroom, R(28, 28, 6, 8));
            MallRoom(rooms, roomAt, "Beauty S", RoomType.SalesFloor, R(25, 27, 0, 5));
            MallRoom(rooms, roomAt, "Beauty S stockroom", RoomType.Stockroom, R(28, 28, 0, 5));
            MallRoom(rooms, roomAt, "Food court", RoomType.Dining,
                R(30, 42, 4, 6), R(33, 34, 2, 3), R(38, 39, 2, 3), R(33, 34, 7, 8), R(38, 39, 7, 8));
            foreach (var (n, a) in new[] { ("Cafe", 30), ("Noodles", 35), ("Pizza", 40) })
            {
                MallRoom(rooms, roomAt, n, RoomType.SalesFloor, R(a, a + 2, 7, 7));
                MallRoom(rooms, roomAt, n + " kitchen", RoomType.CommercialKitchen, R(a, a + 2, 8, 8));
            }

            foreach (var (n, a) in new[] { ("Grill", 30), ("Bakery", 35), ("Juice", 40) })
            {
                MallRoom(rooms, roomAt, n, RoomType.SalesFloor, R(a, a + 2, 3, 3));
                MallRoom(rooms, roomAt, n + " kitchen", RoomType.CommercialKitchen, R(a, a + 2, 2, 2));
            }

            foreach (var (n, t, a, b) in new[]
                     {
                         ("Mall office", RoomType.Office, 30, 32), ("First aid", RoomType.ExamRoom, 33, 34),
                         ("Staff room", RoomType.StaffRoom, 35, 37), ("Cleaning", RoomType.Utility, 38, 39),
                         ("Stores", RoomType.Storage, 40, 42)
                     })
                MallRoom(rooms, roomAt, n, t, R(a, b, 0, 0));
        }

        private static int[] R(int x0, int x1, int z0, int z1) => new[] { x0, x1, z0, z1 };

        private static void MallRoom(List<RoomRegion> rooms, int[,] roomAt, string name, RoomType type,
            params int[][] rects) =>
            MallMakeRoom(rooms, roomAt, name, type, rects, null);

        private static void MallRoomMinus(List<RoomRegion> rooms, int[,] roomAt, string name, RoomType type,
            int[][] minus, params int[][] rects) =>
            MallMakeRoom(rooms, roomAt, name, type, rects, minus);

        private static void MallMakeRoom(List<RoomRegion> rooms, int[,] roomAt, string name, RoomType type,
            int[][] rects, int[][] minus)
        {
            var cells = new HashSet<Vector2Int>();
            foreach (var rect in rects)
                for (var x = rect[0]; x <= rect[1]; x++)
                for (var z = rect[2]; z <= rect[3]; z++)
                    cells.Add(new Vector2Int(x, z));
            if (minus != null)
                foreach (var rect in minus)
                    for (var x = rect[0]; x <= rect[1]; x++)
                    for (var z = rect[2]; z <= rect[3]; z++)
                        cells.Remove(new Vector2Int(x, z));

            var list = new List<Vector2Int>(cells);
            list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = int.MinValue;
            var maxZ = int.MinValue;
            foreach (var cell in list)
            {
                minX = Mathf.Min(minX, cell.x);
                minZ = Mathf.Min(minZ, cell.y);
                maxX = Mathf.Max(maxX, cell.x);
                maxZ = Mathf.Max(maxZ, cell.y);
            }

            var index = rooms.Count;
            rooms.Add(new RoomRegion(minX, minZ, maxX + 1, maxZ + 1, name, type));
            foreach (var cell in list)
                if (cell.x >= 0 && cell.y >= 0 && cell.x < roomAt.GetLength(0) && cell.y < roomAt.GetLength(1) &&
                    roomAt[cell.x, cell.y] < 0)
                    roomAt[cell.x, cell.y] = index;
        }
    }
}
#endif
