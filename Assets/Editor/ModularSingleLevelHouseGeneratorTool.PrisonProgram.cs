#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string PrisonDisplayName = "Prison";

        internal static bool UsesPrisonProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Industrial && t.DisplayName == PrisonDisplayName;

        // Name, type, inclusive cell rect. The three wings are generated like PrisonLayout's.
        private static readonly (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1)[]
            s_PrisonRooms = BuildPrisonRooms();

        private static readonly (int Ax, int Az, int Bx, int Bz)[] s_PrisonDoors = BuildPrisonDoors();

        private static readonly (int X, int Z, int W, int D)[] s_PrisonCutouts =
        {
            (0, 3, 6, 2),
            (14, 3, 5, 2),
            (0, 8, 10, 3),
            (0, 14, 10, 3),
            (18, 13, 1, 7)
        };

        private static readonly (int OwnedX, int OwnedZ, int CutX, int CutZ)[] s_PrisonCutDoors =
        {
            (7, 7, 7, 8), (7, 11, 7, 10), (7, 13, 7, 14), (7, 17, 7, 16),
            (17, 16, 18, 16), (17, 17, 18, 17), (17, 18, 18, 18)
        };

        private static readonly PolicePartSpec[] s_PrisonParts =
        {
            new("Visitor parking", 6, -5, 13, -1, new Vector2Int(9, 0)),
            new("Staff entrance", -1, 2, -1, 2, new Vector2Int(0, 2)),
            new("Exercise yard 1", 0, 8, 9, 10,
                new Vector2Int(7, 7), new Vector2Int(7, 11)),
            new("Exercise yard 2", 0, 14, 9, 16,
                new Vector2Int(7, 13), new Vector2Int(7, 17)),
            new("Yard 1 fence", -1, 8, -1, 10),
            new("Yard 2 fence", -1, 14, -1, 16),
            new("Service court", 18, 13, 21, 19,
                new Vector2Int(17, 16), new Vector2Int(17, 17), new Vector2Int(17, 18))
        };

        private static (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1)[] BuildPrisonRooms()
        {
            var rooms = new List<(string, RoomType, int, int, int, int)>
            {
                ("Administration", RoomType.Office, 0, 0, 1, 1),
                ("Briefing", RoomType.Briefing, 2, 0, 3, 1),
                ("Staff room", RoomType.StaffRoom, 4, 0, 5, 1),
                ("Lockers", RoomType.ChangeRoom, 6, 0, 6, 1),
                ("Staff WC", RoomType.Bathroom, 7, 0, 7, 1),
                ("Reception", RoomType.Reception, 8, 0, 10, 1),
                ("Waiting", RoomType.Waiting, 11, 0, 13, 1),
                ("Public WC", RoomType.Bathroom, 14, 0, 14, 1),
                ("Visitation 1", RoomType.Interview, 15, 0, 16, 1),
                ("Visitation 2", RoomType.Interview, 17, 0, 18, 1),
                ("Staff corridor", RoomType.Hallway, 0, 2, 9, 2),
                ("Public corridor", RoomType.Hallway, 10, 2, 18, 2),
                ("Intake", RoomType.Booking, 6, 3, 7, 4),
                ("Property", RoomType.Stockroom, 8, 3, 9, 4),
                ("Changing / Shower", RoomType.ChangeRoom, 10, 3, 11, 4),
                ("Assessment", RoomType.ExamRoom, 12, 3, 13, 4),
                ("Main spine", RoomType.Hallway, 10, 5, 11, 19),
                ("Healthcare", RoomType.Waiting, 12, 5, 13, 7),
                ("Exam 1", RoomType.ExamRoom, 14, 5, 14, 7),
                ("Exam 2", RoomType.ExamRoom, 15, 5, 15, 7),
                ("Treatment", RoomType.ExamRoom, 16, 5, 17, 7),
                ("Medicine / Store", RoomType.Storage, 18, 5, 18, 7),
                ("Healthcare corridor", RoomType.Hallway, 12, 8, 18, 8),
                ("Classroom / Library", RoomType.Briefing, 12, 9, 15, 11),
                ("Workshop", RoomType.Workshop, 16, 9, 18, 11),
                ("Education corridor", RoomType.Hallway, 12, 12, 18, 12),
                ("Dining hall", RoomType.Dining, 12, 13, 15, 16),
                ("Wash-up", RoomType.Utility, 16, 13, 17, 13),
                ("Pantry", RoomType.Storage, 16, 14, 17, 14),
                ("Kitchen", RoomType.CommercialKitchen, 16, 15, 17, 16),
                ("Service corridor", RoomType.Hallway, 12, 17, 17, 17),
                ("Laundry", RoomType.Utility, 12, 18, 13, 19),
                ("Stores", RoomType.Stockroom, 14, 18, 15, 19),
                ("Refuse", RoomType.Storage, 16, 18, 17, 19)
            };
            AddPrisonWingRooms(rooms, 'A', 5);
            AddPrisonWingRooms(rooms, 'B', 11);
            AddPrisonWingRooms(rooms, 'C', 17);
            return rooms.ToArray();
        }

        private static void AddPrisonWingRooms(
            List<(string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1)> rooms,
            char letter, int baseZ)
        {
            for (var n = 1; n <= 7; n++)
                rooms.Add(("Cell " + letter + n, RoomType.JailCell, n - 1, baseZ, n - 1, baseZ));
            for (var n = 8; n <= 14; n++)
                rooms.Add(("Cell " + letter + n, RoomType.JailCell, n - 8, baseZ + 2, n - 8, baseZ + 2));
            rooms.Add(("Wing " + letter + " corridor", RoomType.Hallway, 0, baseZ + 1, 6, baseZ + 1));
            rooms.Add(("Dayroom " + letter, RoomType.Lounge, 7, baseZ, 8, baseZ + 2));
            rooms.Add(("Utility " + letter, RoomType.Storage, 9, baseZ, 9, baseZ));
            rooms.Add(("Wing " + letter + " gate", RoomType.Hallway, 9, baseZ + 1, 9, baseZ + 1));
            rooms.Add(("Showers " + letter, RoomType.Bathroom, 9, baseZ + 2, 9, baseZ + 2));
        }

        private static (int Ax, int Az, int Bx, int Bz)[] BuildPrisonDoors()
        {
            var doors = new List<(int, int, int, int)>
            {
                (8, 1, 8, 2), (10, 1, 11, 1), (1, 2, 1, 1), (3, 2, 3, 1),
                (4, 2, 4, 1), (6, 2, 6, 1), (7, 2, 7, 1), (7, 2, 7, 3),
                (12, 1, 12, 2), (14, 2, 14, 1), (15, 2, 15, 1), (17, 2, 17, 1),
                (7, 3, 8, 3), (9, 3, 10, 3), (11, 3, 12, 3), (10, 4, 10, 5),
                (11, 8, 12, 8), (11, 12, 12, 12), (11, 17, 12, 17),
                (12, 8, 12, 7), (14, 8, 14, 7), (15, 8, 15, 7), (16, 8, 16, 7),
                (17, 6, 18, 6), (13, 12, 13, 11), (17, 12, 17, 11), (13, 12, 13, 13),
                (15, 13, 16, 13), (15, 15, 16, 15), (16, 15, 16, 14), (16, 17, 16, 16),
                (13, 17, 13, 16), (12, 17, 12, 18), (14, 17, 14, 18), (16, 17, 16, 18)
            };
            AddPrisonWingDoors(doors, 5);
            AddPrisonWingDoors(doors, 11);
            AddPrisonWingDoors(doors, 17);
            return doors.ToArray();
        }

        private static void AddPrisonWingDoors(List<(int Ax, int Az, int Bx, int Bz)> doors, int baseZ)
        {
            for (var x = 0; x <= 6; x++)
            {
                doors.Add((x, baseZ, x, baseZ + 1));
                doors.Add((x, baseZ + 2, x, baseZ + 1));
            }

            doors.Add((6, baseZ + 1, 7, baseZ + 1));
            doors.Add((8, baseZ + 1, 9, baseZ + 1));
            doors.Add((9, baseZ + 1, 10, baseZ + 1));
            doors.Add((8, baseZ, 9, baseZ));
            doors.Add((8, baseZ + 2, 9, baseZ + 2));
        }

        internal static IReadOnlyList<PolicePartSpec> PrisonParts() => s_PrisonParts;

        /// <summary>The fixed 19x20 prison plan. No random draws are used here.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlacePrisonRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>(s_PrisonRooms.Length);
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            foreach (var spec in s_PrisonRooms)
                AddPrisonRoom(context.Plan, level, rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static void AddPrisonRoom(GenerationPlan plan, int level, List<RoomRegion> rooms, int[,] roomAt,
            (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1) spec)
        {
            var index = rooms.Count;
            rooms.Add(new RoomRegion(spec.Ix0, spec.Iz0, spec.Ix1 + 1, spec.Iz1 + 1,
                spec.Name, spec.Type));
            for (var x = spec.Ix0; x <= spec.Ix1; x++)
                for (var z = spec.Iz0; z <= spec.Iz1; z++)
                    ClaimPrisonCell(plan, level, roomAt, index, x, z);
        }

        private static void ClaimPrisonCell(GenerationPlan plan, int level, int[,] roomAt, int room, int x, int z)
        {
            if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                return;
            if (IsCut(plan, level, x, z))
                return;
            if (roomAt[x, z] < 0)
                roomAt[x, z] = room;
        }

        /// <summary>Reception on the south face (9) and the staff corridor on the west face (2*width+2).</summary>
        private static HashSet<int> PickPrisonDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int> { 9, 2 * groundWidth + 2 };
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>One reachability seed per perimeter door: Reception and the staff corridor.</summary>
        private static List<int> PrisonReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (level != 0 || context == null)
                return seeds;

            foreach (var door in PickPrisonDoorIndices(context.Plan, context.Settings, width, depth))
            {
                var cell = PoliceDoorCell(door, width, depth);
                var room = roomAt[cell.ix, cell.iz];
                if (room >= 0 && room < rooms.Count && !seeds.Contains(room))
                    seeds.Add(room);
            }

            return seeds;
        }

        private static List<LargeCoreRect> PrisonCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>The five yard/service-court holes; the prison has no upper floor cut-outs.</summary>
        private static List<RectInt> PrisonFootprintCutouts(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var rects = new List<RectInt>();
            if (level != 0)
                return rects;
            foreach (var (x, z, w, d) in s_PrisonCutouts)
                rects.Add(new RectInt(x, z, w, d));
            return rects;
        }

        /// <summary>Exactly the reference interior doors; every other shared edge stays solid.</summary>
        private static void ApplyPrisonDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in s_PrisonDoors)
                doors.Add(EdgeKey(door.Ax, door.Az, door.Bx, door.Bz));

            doorCells?.Clear();
            for (var i = 0; i < planned.Count; i++)
            {
                var wall = planned[i];
                if (!TryWallCellPair(width, depth, wall, out var a, out var b))
                    continue;

                var isDoor = doors.Contains(EdgeKey(a.x, a.z, b.x, b.z));
                planned[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoor);
                if (!isDoor || doorCells == null)
                    continue;
                doorCells.Add((a.x, a.z));
                doorCells.Add((b.x, b.z));
            }
        }

        /// <summary>Cut-edge doors are owned cell first, yard/court cell second. LB1e consumes this.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> PrisonCutoutDoors(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var doors = new List<(Vector2Int owned, Vector2Int cut)>();
            if (level != 0)
                return doors;
            foreach (var (ownedX, ownedZ, cutX, cutZ) in s_PrisonCutDoors)
                doors.Add((new Vector2Int(ownedX, ownedZ), new Vector2Int(cutX, cutZ)));
            return doors;
        }

        internal static ResidentialHouseTemplate CreatePrisonTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = PrisonDisplayName;
            template.DisplayName = PrisonDisplayName;
            template.LotType = CityDistrictType.Industrial;
            template.PreferredFloorCount = 1;
            template.MinFootprintWidth = 19;
            template.MaxFootprintWidth = 19;
            template.MinFootprintDepth = 20;
            template.MaxFootprintDepth = 20;
            template.MinExteriorDoors = 9; // 2 perimeter + 7 cut-edge doors
            template.MaxExteriorDoors = 9;
            template.RequiredRooms = new[]
            {
                PrisonEntry(RoomType.Office, 1), PrisonEntry(RoomType.Briefing, 2),
                PrisonEntry(RoomType.StaffRoom, 1), PrisonEntry(RoomType.ChangeRoom, 2),
                PrisonEntry(RoomType.Bathroom, 5), PrisonEntry(RoomType.Reception, 1),
                PrisonEntry(RoomType.Waiting, 2), PrisonEntry(RoomType.Interview, 2),
                PrisonEntry(RoomType.Hallway, 12), PrisonEntry(RoomType.Booking, 1),
                PrisonEntry(RoomType.Stockroom, 2), PrisonEntry(RoomType.ExamRoom, 4),
                PrisonEntry(RoomType.Storage, 6), PrisonEntry(RoomType.Workshop, 1),
                PrisonEntry(RoomType.Dining, 1), PrisonEntry(RoomType.Utility, 2),
                PrisonEntry(RoomType.CommercialKitchen, 1), PrisonEntry(RoomType.JailCell, 42),
                PrisonEntry(RoomType.Lounge, 3)
            };
            return template;
        }

        private static RoomTemplateEntry PrisonEntry(RoomType type, int count) =>
            new() { RoomType = type, MinCount = count, MaxCount = count };
    }
}
#endif
