#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string GasStationDisplayName = "Gas Station";

        internal static bool UsesGasStationProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == GasStationDisplayName;

        /// <summary>The GS1a reference shop as a fixed cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceGasStationRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 14 || depth != 6)
                return (rooms, roomAt);

            AddGasStationRoom(rooms, roomAt, "Shop", RoomType.SalesFloor,
                (4, 0, 12, 4), (4, 4, 10, 6));
            AddGasStationRoom(rooms, roomAt, "Coffee / food", RoomType.CommercialKitchen, (0, 0, 4, 3));
            AddGasStationRoom(rooms, roomAt, "Lobby", RoomType.Hallway, (0, 3, 4, 4));
            AddGasStationRoom(rooms, roomAt, "WC", RoomType.Bathroom, (0, 4, 2, 6));
            AddGasStationRoom(rooms, roomAt, "Accessible WC", RoomType.Bathroom, (2, 4, 4, 6));
            AddGasStationRoom(rooms, roomAt, "Stockroom", RoomType.Stockroom, (10, 4, 14, 6));
            AddGasStationRoom(rooms, roomAt, "Staff", RoomType.StaffRoom, (12, 2, 14, 4));
            AddGasStationRoom(rooms, roomAt, "Office", RoomType.Office, (12, 0, 14, 2));
            return (rooms, roomAt);
        }

        private static int AddGasStationRoom(List<RoomRegion> rooms, int[,] roomAt, string name,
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
                if (x >= 0 && z >= 0 && x < roomAt.GetLength(0) && z < roomAt.GetLength(1) && roomAt[x, z] < 0)
                    roomAt[x, z] = index;
            return index;
        }

        /// <summary>
        ///     The seven reference doors, plus the coffee-to-shop run which is an arch and no wall.
        ///     Replaces the random doorway pass only for the gas-station program.
        /// </summary>
        private static List<PlannedInteriorWallSegment> PlanGasStationInteriorWalls(
            Dictionary<(int, int), List<InteriorWallSegment>> boundaries,
            List<RoomRegion> rooms, int[,] roomAt, int width, int depth,
            HashSet<(int ix, int iz)> doorCells,
            List<ArchSpan> archSpans, List<PlannedInteriorWallSegment> archRemoved)
        {
            var planned = new List<PlannedInteriorWallSegment>();
            foreach (var kv in boundaries)
            {
                var segments = kv.Value;
                for (var i = 0; i < segments.Count; i++)
                {
                    var interior = segments[i];
                    var isDoor = TryWallCellPair(width, depth,
                        new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i, false),
                        out var a, out var b) && GasStationDoors.Contains(GasEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !GasStationOpenEdge.Contains(GasEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            var shop = GasRoomIndex(rooms, RoomType.SalesFloor);
            var coffee = GasRoomIndex(rooms, RoomType.CommercialKitchen);
            if (shop >= 0 && coffee >= 0)
                archSpans.Add(new ArchSpan(
                    new Vector3(3f * CellSize + CellSize * 0.5f, 0f, 0f),
                    Quaternion.Euler(0f, 90f, 0f), Vector3.right, 3, coffee, shop, 0));

            return planned;
        }

        private static readonly HashSet<(int ax, int az, int bx, int bz)> GasStationDoors = new()
        {
            (3, 3, 4, 3),
            (9, 4, 10, 4),
            (11, 3, 12, 3),
            (11, 1, 12, 1),
            (1, 3, 1, 4),
            (2, 3, 2, 4),
            (3, 2, 3, 3)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> GasStationOpenEdge = new()
        {
            (3, 0, 4, 0),
            (3, 1, 4, 1),
            (3, 2, 4, 2)
        };

        private static (int ax, int az, int bx, int bz) GasEdge((int x, int z) a, (int x, int z) b) =>
            a.x < b.x || (a.x == b.x && a.z < b.z)
                ? (a.x, a.z, b.x, b.z)
                : (b.x, b.z, a.x, a.z);

        private static int GasRoomIndex(List<RoomRegion> rooms, RoomType type)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].RoomType == type)
                    return i;
            return -1;
        }

        /// <summary>Front double door at x=6,7 and the rear service door at x=13.</summary>
        private static HashSet<int> PickGasStationDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 14 && groundDepth == 6)
            {
                doors.Add(6);
                doors.Add(7);
                doors.Add(27);
            }

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>A one-storey shop has no stair cores.</summary>
        private static List<LargeCoreRect> GasStationCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();
    }
}
#endif
