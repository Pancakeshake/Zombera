#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string ChurchDisplayName = "Church";

        internal static bool UsesChurchProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == ChurchDisplayName;

        /// <summary>The CH1 church as a fixed 16x13 cell grid. No random draws are used here.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceChurchRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 16 || depth != 13)
                return (rooms, roomAt);

            AddChurchRoom(rooms, roomAt, "Narthex", RoomType.Waiting, (4, 0, 7, 1));
            AddChurchRoom(rooms, roomAt, "Cross-aisle", RoomType.Hallway, (3, 1, 8, 2));
            AddChurchRoom(rooms, roomAt, "Nave", RoomType.Chapel, (3, 2, 8, 8));
            AddChurchRoom(rooms, roomAt, "Crossing", RoomType.Hallway, (3, 8, 8, 10));
            AddChurchRoom(rooms, roomAt, "Side chapel", RoomType.Chapel, (0, 8, 3, 10));
            AddChurchRoom(rooms, roomAt, "Choir", RoomType.Chapel, (8, 8, 11, 10));
            AddChurchRoom(rooms, roomAt, "Sanctuary", RoomType.Chapel,
                (4, 10, 7, 12), (5, 12, 6, 13));
            AddChurchRoom(rooms, roomAt, "Vestry", RoomType.Office, (7, 11, 10, 13));
            AddChurchRoom(rooms, roomAt, "Parish corridor", RoomType.Hallway,
                (7, 10, 12, 11), (10, 11, 11, 12), (11, 7, 12, 10));
            AddChurchRoom(rooms, roomAt, "Office", RoomType.Office, (10, 12, 12, 13));
            AddChurchRoom(rooms, roomAt, "Store", RoomType.Storage, (11, 11, 12, 12));
            AddChurchRoom(rooms, roomAt, "Hall foyer", RoomType.Hallway, (10, 2, 11, 8));
            AddChurchRoom(rooms, roomAt, "WC", RoomType.Bathroom, (9, 4, 10, 5));
            AddChurchRoom(rooms, roomAt, "Accessible WC", RoomType.Bathroom, (9, 3, 10, 4));
            AddChurchRoom(rooms, roomAt, "Cleaning", RoomType.Utility, (9, 2, 10, 3));
            AddChurchRoom(rooms, roomAt, "Meeting room", RoomType.Briefing, (9, 0, 12, 2));
            AddChurchRoom(rooms, roomAt, "Community hall", RoomType.Dining, (11, 2, 16, 7));
            AddChurchRoom(rooms, roomAt, "Kitchen passage", RoomType.Hallway, (12, 7, 14, 8));
            AddChurchRoom(rooms, roomAt, "Pantry", RoomType.Storage, (12, 8, 13, 9));
            AddChurchRoom(rooms, roomAt, "Wash-up", RoomType.CommercialKitchen, (13, 8, 14, 9));
            AddChurchRoom(rooms, roomAt, "Kitchen", RoomType.CommercialKitchen, (14, 7, 16, 9));
            return (rooms, roomAt);
        }

        /// <summary>One region for the room's bounding box; only the listed spans are claimed.</summary>
        private static int AddChurchRoom(List<RoomRegion> rooms, int[,] roomAt, string name,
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

        /// <summary>The 75 unowned cells, as footprint cut-outs on the ground level.</summary>
        private static List<RectInt> ChurchFootprintCutouts(GenerationPlan plan,
            ResidentialHouseTemplate template, int level) =>
            level == 0
                ? new List<RectInt>
                {
                    new(0, 0, 3, 8),
                    new(3, 0, 1, 1),
                    new(7, 0, 1, 1),
                    new(8, 0, 1, 8),
                    new(9, 5, 1, 3),
                    new(12, 0, 4, 2),
                    new(12, 9, 4, 4),
                    new(0, 10, 4, 3),
                    new(4, 12, 1, 1),
                    new(6, 12, 1, 1)
                }
                : new List<RectInt>();

        /// <summary>
        ///     The nineteen reference doors; every other shared edge is solid. The thirteen worship
        ///     seams are replaced by three arch spans, so they carry arch tiles instead of walls or doors.
        /// </summary>
        private static List<PlannedInteriorWallSegment> PlanChurchInteriorWalls(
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
                        out var a, out var b) && ChurchDoors.Contains(ChurchEdgeKey(a.x, a.z, b.x, b.z));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !ChurchOpenEdges.Contains(ChurchEdgeKey(a.x, a.z, b.x, b.z)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            AddChurchArch(archSpans, rooms, "Cross-aisle", "Nave", 9f, 4.5f, 5, 0);
            AddChurchArch(archSpans, rooms, "Nave", "Crossing", 9f, 22.5f, 5, 1);
            AddChurchArch(archSpans, rooms, "Crossing", "Sanctuary", 12f, 28.5f, 3, 2);
            return planned;
        }

        private static void AddChurchArch(List<ArchSpan> spans, List<RoomRegion> rooms, string roomA,
            string roomB, float x, float z, int tiles, int ordinal)
        {
            var a = ChurchRoomIndex(rooms, roomA);
            var b = ChurchRoomIndex(rooms, roomB);
            if (a < 0 || b < 0)
                return;
            spans.Add(new ArchSpan(new Vector3(x, 0f, z), Quaternion.Euler(0f, 0f, 0f),
                Vector3.forward, tiles, a, b, ordinal));
        }

        private static int ChurchRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        private static (int ax, int az, int bx, int bz) ChurchEdgeKey(int ax, int az, int bx, int bz) =>
            ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);

        private static readonly HashSet<(int ax, int az, int bx, int bz)> ChurchDoors = new()
        {
            (5, 0, 5, 1), (2, 8, 3, 8), (7, 8, 8, 8), (6, 11, 7, 11),
            (10, 8, 11, 8), (8, 10, 8, 11), (10, 11, 10, 12), (10, 11, 11, 11),
            (11, 7, 12, 7), (12, 7, 12, 8), (13, 7, 13, 8), (13, 7, 14, 7),
            (13, 6, 13, 7), (10, 7, 11, 7), (10, 5, 11, 5), (9, 4, 10, 4),
            (9, 3, 10, 3), (9, 2, 10, 2), (10, 1, 10, 2)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> ChurchOpenEdges = new()
        {
            (3, 1, 3, 2), (4, 1, 4, 2), (5, 1, 5, 2), (6, 1, 6, 2), (7, 1, 7, 2),
            (3, 7, 3, 8), (4, 7, 4, 8), (5, 7, 5, 8), (6, 7, 6, 8), (7, 7, 7, 8),
            (4, 9, 4, 10), (5, 9, 5, 10), (6, 9, 6, 10)
        };

        /// <summary>Front main door at x=5 and the east kitchen service door at z=7.</summary>
        private static HashSet<int> PickChurchDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 16 && groundDepth == 13)
            {
                doors.Add(5);
                doors.Add(52);
            }

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>The hall entrance and the two cross-aisle side doors.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> ChurchCutoutDoors(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var doors = new List<(Vector2Int owned, Vector2Int cut)>();
            if (level != 0)
                return doors;

            doors.Add((new Vector2Int(13, 2), new Vector2Int(13, 1)));
            doors.Add((new Vector2Int(3, 1), new Vector2Int(2, 1)));
            doors.Add((new Vector2Int(7, 1), new Vector2Int(8, 1)));
            return doors;
        }

        /// <summary>One seed per entered zone: narthex, cross-aisle, community hall and kitchen.</summary>
        private static List<int> ChurchReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (level != 0 || width != 16 || depth != 13 || rooms == null)
                return seeds;

            AddChurchReachSeed(seeds, rooms, "Narthex");
            AddChurchReachSeed(seeds, rooms, "Cross-aisle");
            AddChurchReachSeed(seeds, rooms, "Community hall");
            AddChurchReachSeed(seeds, rooms, "Kitchen");
            return seeds;
        }

        private static void AddChurchReachSeed(List<int> seeds, List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
            {
                if (rooms[i].Name != name)
                    continue;
                if (!seeds.Contains(i))
                    seeds.Add(i);
                return;
            }
        }

        /// <summary>A one-storey church has no stair cores.</summary>
        private static List<LargeCoreRect> ChurchCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        private static readonly HashSet<int> ChurchPerimeterWindows = new()
        {
            4, 6, 10, 21, 24, 26, 40, 41, 47, 49, 51, 53
        };

        private static bool ChurchIsPerimeterWindow(int segment) => ChurchPerimeterWindows.Contains(segment);

        private static readonly HashSet<(int ox, int oz, int cx, int cz)> ChurchCutSeamWindows = new()
        {
            (3, 2, 2, 2), (3, 4, 2, 4), (3, 6, 2, 6),
            (7, 2, 8, 2), (7, 4, 8, 4), (7, 6, 8, 6),
            (1, 8, 1, 7), (1, 9, 1, 10),
            (9, 8, 9, 7),
            (4, 10, 3, 10), (4, 11, 3, 11), (4, 11, 4, 12),
            (5, 12, 4, 12), (5, 12, 6, 12), (6, 11, 6, 12),
            (11, 10, 12, 10), (11, 11, 12, 11),
            (12, 8, 12, 9), (13, 8, 13, 9), (14, 8, 14, 9),
            (12, 2, 12, 1), (14, 2, 14, 1),
            (10, 6, 9, 6), (9, 4, 8, 4), (9, 3, 8, 3), (9, 2, 8, 2),
            (11, 1, 12, 1)
        };

        internal static bool ChurchCutSeamWindow(Vector2Int owned, Vector2Int cut) =>
            ChurchCutSeamWindows.Contains((owned.x, owned.y, cut.x, cut.y));

        /// <summary>The CH1 fixture table, one prefab per cell. No random draws.</summary>
        private static List<LargeFixture> PlaceChurchFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0 || roomAt == null ||
                roomAt.GetLength(0) != 16 || roomAt.GetLength(1) != 13)
                return fixtures;

            fixtures.Add(new LargeFixture(new RectInt(3, 2, 2, 6), "Pews", 0f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(6, 2, 2, 6), "Pews", 0f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(6, 1, 1, 1), "Font", 270f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(5, 11, 1, 1), "Altar", 180f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(5, 12, 1, 1), "ClergySeats", 180f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(4, 10, 1, 1), "Lectern", 180f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(1, 9, 1, 1), "ChapelAltar", 180f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(0, 8, 2, 1), "ChapelChairs", 0f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(9, 8, 1, 2), "ChoirStalls", 270f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(10, 9, 1, 1), "Organ", 270f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(4, 0, 1, 1), "WelcomeTable", 0f, 0.4f));
            fixtures.Add(new LargeFixture(new RectInt(6, 0, 1, 1), "NoticeBoard", 0f, 0.2f));
            fixtures.Add(new LargeFixture(new RectInt(12, 3, 3, 1), "TableSet", 0f, 0.8f));
            fixtures.Add(new LargeFixture(new RectInt(12, 5, 3, 1), "TableSet", 0f, 0.8f));
            fixtures.Add(new LargeFixture(new RectInt(9, 0, 3, 1), "MeetingTable", 0f, 0.8f));
            fixtures.Add(new LargeFixture(new RectInt(14, 8, 1, 1), "KitchenCounter", 180f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(15, 8, 1, 1), "Stove", 180f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(7, 12, 1, 1), "VestmentWardrobe", 180f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(8, 12, 1, 1), "Desk", 180f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(9, 12, 1, 1), "FilingCabinet", 180f, 0.5f));
            fixtures.Add(new LargeFixture(new RectInt(11, 12, 1, 1), "Desk", 180f, 0.5f));
            return fixtures;
        }
    }
}
#endif
