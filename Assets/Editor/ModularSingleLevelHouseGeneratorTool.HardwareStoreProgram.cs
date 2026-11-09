#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string HardwareStoreDisplayName = "Hardware Store";

        internal static bool UsesHardwareStoreProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == HardwareStoreDisplayName;

        /// <summary>The approved 24x17 hardware store as a fixed cell grid. Spans are end-exclusive.</summary>
        private static readonly (string Name, RoomType Type, (int x0, int z0, int x1, int z1)[] Spans)[]
            HardwareStoreRooms =
            {
                ("Receiving", RoomType.Stockroom,
                    new[] { (2, 14, 6, 17) }),
                ("Stockroom", RoomType.Stockroom,
                    new[] { (6, 15, 11, 17) }),
                ("Order pickup", RoomType.Stockroom,
                    new[] { (11, 15, 13, 17) }),
                ("Office", RoomType.Office,
                    new[] { (13, 15, 15, 17) }),
                ("Staff room", RoomType.StaffRoom,
                    new[] { (15, 15, 18, 17) }),
                ("Staff WC", RoomType.Bathroom,
                    new[] { (18, 15, 19, 17) }),
                ("Cleaning", RoomType.Utility,
                    new[] { (19, 15, 20, 17) }),
                ("Staff / service corridor", RoomType.Hallway,
                    new[] { (6, 14, 20, 15) }),
                ("Covered materials yard", RoomType.Yard,
                    new[] { (0, 0, 5, 14) }),
                ("Trade counter", RoomType.Reception,
                    new[] { (5, 0, 8, 2) }),
                ("Order pickup / dispatch", RoomType.Stockroom,
                    new[] { (5, 2, 7, 4) }),
                ("Paint", RoomType.SalesFloor,
                    new[] { (16, 10, 19, 14) }),
                ("Paint mixing", RoomType.Workshop,
                    new[] { (17, 9, 19, 10) }),
                ("Accessible WC", RoomType.Bathroom,
                    new[] { (17, 3, 19, 4) }),
                ("Entrance / exit", RoomType.Entry,
                    new[] { (16, 0, 19, 2) }),
                ("Garden centre", RoomType.SalesFloor,
                    new[] { (19, 2, 24, 14) }),
                ("Sales floor", RoomType.SalesFloor,
                    new[] { (8, 0, 16, 2), (7, 2, 19, 3), (7, 3, 17, 4),
                        (5, 4, 19, 9), (5, 9, 17, 10), (5, 10, 16, 14) })
            };

        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceHardwareStoreRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 24 || depth != 17)
                return (rooms, roomAt);

            foreach (var row in HardwareStoreRooms)
                AddGasStationRoom(rooms, roomAt, row.Name, row.Type, row.Spans);
            return (rooms, roomAt);
        }

        /// <summary>Front and back doors on the reference ring segments; cut doors add their own count later.</summary>
        private static HashSet<int> PickHardwareStoreDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 24 && groundDepth == 17)
                foreach (var index in HardwareStoreExteriorDoorSegments)
                    doors.Add(index);

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>A one-storey store has no stair cores.</summary>
        private static List<LargeCoreRect> HardwareStoreCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>Every room with an exterior ring door or a cut door can start its own flood.</summary>
        private static List<int> HardwareStoreReachSeeds(List<RoomRegion> rooms, int[,] roomAt,
            int width, int depth)
        {
            var seeds = new List<int>();
            foreach (var index in HardwareStoreExteriorDoorSegments)
            {
                RingCellIndex(index, width, depth, out var ix, out var iz);
                AddReachSeed(seeds, roomAt, ix, iz);
            }

            foreach (var (ax, az, _, _) in HardwareStoreCutDoorEdges)
                AddReachSeed(seeds, roomAt, ax, az);
            return seeds;
        }

        private static void AddReachSeed(List<int> seeds, int[,] roomAt, int ix, int iz)
        {
            if (ix < 0 || iz < 0 || ix >= roomAt.GetLength(0) || iz >= roomAt.GetLength(1))
                return;
            var room = roomAt[ix, iz];
            if (room >= 0 && !seeds.Contains(room))
                seeds.Add(room);
        }
    }
}
#endif
