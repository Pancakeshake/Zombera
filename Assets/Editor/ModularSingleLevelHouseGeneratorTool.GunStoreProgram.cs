#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string GunStoreDisplayName = "Gun Store";

        internal static bool UsesGunStoreProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == GunStoreDisplayName;

        /// <summary>The GN1 gun store as a fixed 10x8 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceGunStoreRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 10 || depth != 8)
                return (rooms, roomAt);

            AddGasStationRoom(rooms, roomAt, "Sales floor", RoomType.SalesFloor,
                (0, 1, 10, 4), (0, 0, 6, 1));
            AddGasStationRoom(rooms, roomAt, "Entrance vestibule", RoomType.Entry, (6, 0, 8, 1));
            AddGasStationRoom(rooms, roomAt, "Public passage", RoomType.Hallway, (8, 0, 9, 1));
            AddGasStationRoom(rooms, roomAt, "Public WC", RoomType.Bathroom, (9, 0, 10, 1));
            AddGasStationRoom(rooms, roomAt, "Staff workspace", RoomType.Office, (0, 4, 3, 6));
            AddGasStationRoom(rooms, roomAt, "Sporting firearms", RoomType.SecureDisplay, (3, 4, 6, 6));
            AddGasStationRoom(rooms, roomAt, "Ammunition", RoomType.SecureDisplay, (6, 4, 8, 6));
            AddGasStationRoom(rooms, roomAt, "Consultation", RoomType.Office, (8, 4, 10, 6));
            AddGasStationRoom(rooms, roomAt, "Staff corridor", RoomType.Hallway, (0, 6, 10, 7));
            AddGasStationRoom(rooms, roomAt, "Receiving", RoomType.Stockroom, (1, 7, 2, 8));
            AddGasStationRoom(rooms, roomAt, "Inventory storage", RoomType.Stockroom, (2, 7, 4, 8));
            AddGasStationRoom(rooms, roomAt, "Office", RoomType.Office, (4, 7, 6, 8));
            AddGasStationRoom(rooms, roomAt, "Staff room", RoomType.StaffRoom, (6, 7, 8, 8));
            AddGasStationRoom(rooms, roomAt, "Staff WC", RoomType.Bathroom, (8, 7, 9, 8));
            AddGasStationRoom(rooms, roomAt, "Cleaning", RoomType.Storage, (9, 7, 10, 8));
            // Cell (0,7) stays unowned: the service alcove is a footprint cut-out.
            return (rooms, roomAt);
        }

        /// <summary>
        ///     Thirteen fixed doors plus three arch spans over the seven open seams. Same walk as the gas
        ///     program, with its own sets.
        /// </summary>
        private static List<PlannedInteriorWallSegment> PlanGunStoreInteriorWalls(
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
                        out var a, out var b) && GunStoreDoors.Contains(GasEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !GunStoreOpenEdges.Contains(GasEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            var sales = GunStoreRoomIndex(rooms, "Sales floor");
            var workspace = GunStoreRoomIndex(rooms, "Staff workspace");
            var rack = GunStoreRoomIndex(rooms, "Sporting firearms");
            var seamZ = 4 * CellSize - CellSize * 0.5f;
            var seamX = 2 * CellSize + CellSize * 0.5f;
            if (sales >= 0 && workspace >= 0)
                archSpans.Add(new ArchSpan(new Vector3(1 * CellSize, 0f, seamZ), Quaternion.identity,
                    Vector3.forward, 2, workspace, sales, 0));
            if (sales >= 0 && rack >= 0)
                archSpans.Add(new ArchSpan(new Vector3(3 * CellSize, 0f, seamZ), Quaternion.identity,
                    Vector3.forward, 3, sales, rack, 1));
            if (workspace >= 0 && rack >= 0)
                archSpans.Add(new ArchSpan(new Vector3(seamX, 0f, 4 * CellSize), Quaternion.Euler(0f, 90f, 0f),
                    Vector3.right, 2, workspace, rack, 2));

            return planned;
        }

        private static readonly HashSet<(int ax, int az, int bx, int bz)> GunStoreDoors = new()
        {
            (6, 0, 6, 1),
            (7, 0, 7, 1),
            (8, 0, 8, 1),
            (8, 0, 9, 0),
            (8, 3, 8, 4),
            (2, 5, 2, 6),
            (6, 5, 6, 6),
            (1, 6, 1, 7),
            (3, 6, 3, 7),
            (5, 6, 5, 7),
            (6, 6, 6, 7),
            (8, 6, 8, 7),
            (9, 6, 9, 7)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> GunStoreOpenEdges = new()
        {
            (1, 3, 1, 4),
            (2, 3, 2, 4),
            (3, 3, 3, 4),
            (4, 3, 4, 4),
            (5, 3, 5, 4),
            (2, 4, 3, 4),
            (2, 5, 3, 5)
        };

        private static int GunStoreRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        /// <summary>Front double door at x=6,7 and the east staff exit at z=6.</summary>
        private static HashSet<int> PickGunStoreDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 10 && groundDepth == 8)
            {
                doors.Add(6);
                doors.Add(7);
                doors.Add(34);
            }

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>Fixtures come from LargeFixtures, so the retail layout places none.</summary>
        private static RetailFixturePlan BuildGunStorePlan(IReadOnlyList<RetailRoomRect> rooms) => new();

        // Prefab names: the lab has no InteriorPropConfig entries for these commercial room types.
        private const string GunCounterPrefab = "CabinetBase_E01_042x060x092_White";
        private const string GunWallShelvingPrefab = "Shelf_URP Variant";
        private const string GunGondolaPrefab = "Shelf3m_URP Variant";
        private const string GunCheckoutPrefab = "SM_Desk";
        private const string GunQueueBarrierPrefab = "SM_RailwayBarrier Variant";
        private const string GunServiceDeskPrefab = "Building_Desk";
        private const string GunDeskPrefab = "Building_Desk";
        private const string GunRackPrefab = "SM_Racks01";
        private const string GunAmmoCasePrefab = "Bookcase_Doored_113x49x235_White";
        private const string GunTablePrefab = "Table20";

        /// <summary>One prefab per cell; shallow depths keep the aisle inside the cell.</summary>
        private static List<LargeFixture> GunStoreFixtures(int level)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0)
                return fixtures;

            AddGunFixture(fixtures, 1, 3, 5, 1, GunCounterPrefab, 180f, 0.5f);
            AddGunFixture(fixtures, 0, 1, 1, 3, GunWallShelvingPrefab, 90f, 0.5f);
            AddGunFixture(fixtures, 1, 2, 2, 1, GunGondolaPrefab, 0f, 0.5f);
            AddGunFixture(fixtures, 3, 2, 2, 1, GunGondolaPrefab, 0f, 0.5f);
            AddGunFixture(fixtures, 5, 2, 2, 1, GunGondolaPrefab, 0f, 0.5f);
            AddGunFixture(fixtures, 8, 2, 2, 1, GunCheckoutPrefab, 180f, 0.5f);
            AddGunFixture(fixtures, 9, 1, 1, 1, GunQueueBarrierPrefab, 0f, 0.2f);
            AddGunFixture(fixtures, 9, 3, 1, 1, GunServiceDeskPrefab, 180f, 0.5f);
            AddGunFixture(fixtures, 0, 5, 1, 1, GunDeskPrefab, 180f, 0.5f);
            AddGunFixture(fixtures, 1, 5, 1, 1, GunDeskPrefab, 180f, 0.5f);
            AddGunFixture(fixtures, 3, 5, 3, 1, GunRackPrefab, 180f, 0.5f);
            AddGunFixture(fixtures, 6, 4, 2, 1, GunAmmoCasePrefab, 180f, 0.5f);
            AddGunFixture(fixtures, 9, 5, 1, 1, GunTablePrefab, 0f, 0.5f);
            return fixtures;
        }

        private static void AddGunFixture(List<LargeFixture> fixtures, int x, int z, int width, int height,
            string kind, float yaw, float depth) =>
            fixtures.Add(new LargeFixture(new RectInt(x, z, width, height), kind, yaw, depth));

        /// <summary>Both SecureDisplay rooms and Inventory storage carry loot.</summary>
        private static Dictionary<int, string> GunStoreLootTags(List<RoomRegion> rooms)
        {
            var tags = new Dictionary<int, string>();
            if (rooms == null)
                return tags;
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].RoomType == RoomType.SecureDisplay || rooms[i].Name == "Inventory storage")
                    tags[i] = "high-value";
            return tags;
        }

        /// <summary>A one-storey shop has no stair cores.</summary>
        private static List<LargeCoreRect> GunStoreCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>The rooms that own an exterior door or the receiving cut door.</summary>
        private static List<int> GunStoreReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (level != 0 || rooms == null)
                return seeds;
            foreach (var name in GunStoreReachRoomNames)
            {
                var index = GunStoreRoomIndex(rooms, name);
                if (index >= 0)
                    seeds.Add(index);
            }

            return seeds;
        }

        private static readonly string[] GunStoreReachRoomNames =
        {
            "Entrance vestibule", "Staff corridor", "Receiving"
        };
    }
}
#endif
