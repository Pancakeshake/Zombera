#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string SchoolDisplayName = "High School";

        internal static bool UsesSchoolProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Residential && t.DisplayName == SchoolDisplayName;

        /// <summary>True for the school's Workshop rooms, whose furniture stays off every door wall.</summary>
        internal static bool SchoolReservesDoorWalls(string templateName, string roomName) =>
            string.Equals(templateName, SchoolDisplayName, System.StringComparison.Ordinal) &&
            string.Equals(roomName, nameof(RoomType.Workshop), System.StringComparison.Ordinal);

        internal static bool SchoolReservesDoorWalls(ResidentialHouseTemplate template, string roomName) =>
            UsesSchoolProgram(template) && SchoolReservesDoorWalls(template.DisplayName, roomName);

        // Name, type, inclusive cell rect, then extra cells as x/z pairs.
        private static readonly (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra)[]
            s_SchoolRooms = BuildSchoolRooms();

        private static readonly (int Ax, int Az, int Bx, int Bz)[] s_SchoolDoors = BuildSchoolDoors();

        internal readonly struct SchoolPartSpec
        {
            internal readonly string Name;
            internal readonly int Ix0;
            internal readonly int Iz0;
            internal readonly int Ix1;
            internal readonly int Iz1;
            internal readonly Vector2Int[] OpensInto;
            internal readonly bool RoadSide;

            internal SchoolPartSpec(string name, int ix0, int iz0, int ix1, int iz1,
                params Vector2Int[] opensInto)
            {
                Name = name;
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
                OpensInto = opensInto;
                RoadSide = name == "Pedestrian crossing";
            }
        }

        private static readonly SchoolPartSpec[] s_SchoolParts =
        {
            new("Main entrance", 9, -1, 11, -1, new Vector2Int(10, 0)),
            new("Pedestrian crossing", 10, -6, 10, -5),
            new("Visitor parking", 0, -4, 6, -2),
            new("Bicycle racks", 7, -2, 8, -1),
            new("Bus / drop-off bay", 13, -4, 24, -2),
            new("Service yard", 27, 0, 29, 5, new Vector2Int(26, 2)),
            new("Student courtyard", 8, 3, 13, 15, new Vector2Int(7, 9), new Vector2Int(14, 9),
                new Vector2Int(10, 2), new Vector2Int(11, 16)),
            new("Outdoor sports court", 19, 18, 26, 22),
            new("Sports field", 27, 12, 33, 22)
        };

        internal static IReadOnlyList<SchoolPartSpec> SchoolParts() => s_SchoolParts;

        private static (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra)[]
            BuildSchoolRooms()
        {
            var rooms = new List<(string, RoomType, int, int, int, int, int[])>
            {
                ("Principal", RoomType.Office, 1, 0, 3, 0, null),
                ("Office", RoomType.Office, 4, 0, 7, 0, null),
                ("Staff room", RoomType.StaffRoom, 1, 1, 4, 1, null),
                ("Meeting", RoomType.Briefing, 5, 1, 7, 1, null),
                ("Reception", RoomType.Reception, 8, 0, 12, 1, null),
                ("First aid", RoomType.ExamRoom, 13, 0, 14, 0, null),
                ("Counselling", RoomType.Interview, 13, 1, 14, 1, null),
                ("Accessible WC E", RoomType.Bathroom, 15, 0, 16, 1, null),
                ("South corridor", RoomType.Hallway, 1, 2, 18, 2, null),
                ("Accessible WC W", RoomType.Bathroom, 1, 3, 2, 4, null),
                ("West outer corridor", RoomType.Hallway, 3, 3, 3, 19, null),
                ("Student WC W", RoomType.Bathroom, 4, 3, 6, 3, null),
                ("West courtyard corridor", RoomType.Hallway, 7, 3, 7, 15, null),
                ("Student WC E", RoomType.Bathroom, 15, 3, 17, 3, null),
                ("East courtyard corridor", RoomType.Hallway, 14, 3, 14, 15, null),
                ("East outer corridor", RoomType.Hallway, 18, 3, 18, 15, null),
                ("Main corridor", RoomType.Hallway, 4, 16, 18, 16, null),
                ("Science lab 1", RoomType.Laboratory, 4, 17, 6, 18, null),
                ("Science lab 2", RoomType.Laboratory, 4, 19, 6, 20, null),
                ("Prep / store", RoomType.Stockroom, 7, 17, 7, 20, null),
                ("Library", RoomType.Library, 8, 17, 13, 20, null),
                ("Computer lab", RoomType.Office, 14, 17, 15, 20, null),
                ("Technology workshop", RoomType.Workshop, 0, 19, 2, 20, null),
                ("Material store", RoomType.Stockroom, 3, 20, 3, 20, null),
                ("Music room", RoomType.Classroom, 0, 17, 2, 18, new[] { 0, 15, 0, 16, 1, 15, 1, 16 }),
                ("Practice 1", RoomType.Interview, 2, 16, 2, 16, null),
                ("Practice 2", RoomType.Interview, 2, 15, 2, 15, null),
                ("Art studio", RoomType.Workshop, 0, 12, 2, 14, null),
                ("Changing W", RoomType.ChangeRoom, 19, 17, 20, 17, null),
                ("Showers W", RoomType.Bathroom, 21, 17, 22, 17, null),
                ("Showers E", RoomType.Bathroom, 23, 17, 24, 17, null),
                ("Changing E", RoomType.ChangeRoom, 25, 17, 26, 17, null),
                ("Gym", RoomType.Gym, 19, 11, 26, 16, null),
                ("Toilets W", RoomType.Bathroom, 19, 10, 20, 10, null),
                ("Equipment", RoomType.Storage, 21, 10, 24, 10, null),
                ("Toilets E", RoomType.Bathroom, 25, 10, 26, 10, null),
                ("Hall / stage", RoomType.Auditorium, 19, 6, 26, 9, null),
                ("Cafeteria", RoomType.Dining, 19, 0, 22, 5, null),
                ("Kitchen", RoomType.CommercialKitchen, 23, 0, 24, 5, new[] { 25, 2, 25, 3, 26, 2, 26, 3 }),
                ("Pantry", RoomType.Storage, 25, 4, 26, 5, null),
                ("Wash-up", RoomType.Utility, 25, 0, 26, 1, null)
            };

            var classrooms = new (string Name, int X0, int Z)[]
            {
                ("Classroom 1", 4, 14), ("Classroom 2", 4, 12), ("Classroom 3", 4, 10),
                ("Classroom 4", 4, 8), ("Classroom 9", 4, 6), ("Classroom 10", 4, 4),
                ("Classroom 5", 15, 14), ("Classroom 6", 15, 12), ("Classroom 7", 15, 10),
                ("Classroom 8", 15, 8), ("Classroom 11", 15, 6), ("Classroom 12", 15, 4)
            };
            foreach (var (name, x0, z) in classrooms)
                rooms.Add((name, RoomType.Classroom, x0, z, x0 + 2, z + 1, null));
            return rooms.ToArray();
        }

        private static (int Ax, int Az, int Bx, int Bz)[] BuildSchoolDoors()
        {
            var doors = new List<(int, int, int, int)>
            {
                (2, 1, 2, 2), (6, 1, 6, 2), (3, 0, 4, 0), (7, 0, 8, 0),
                (10, 1, 10, 2), (12, 0, 13, 0), (13, 1, 13, 2), (15, 1, 15, 2),
                (2, 3, 3, 3),
                (3, 2, 3, 3), (7, 2, 7, 3), (14, 2, 14, 3), (18, 2, 18, 3),
                (3, 16, 4, 16), (7, 15, 7, 16), (14, 15, 14, 16), (18, 15, 18, 16),
                (6, 3, 7, 3), (15, 3, 14, 3),
                (5, 17, 5, 16), (4, 19, 3, 19), (7, 17, 7, 16), (6, 18, 7, 18),
                (6, 19, 7, 19), (10, 17, 10, 16), (14, 17, 14, 16), (2, 19, 3, 19),
                (3, 20, 2, 20), (2, 17, 3, 17), (2, 16, 1, 16), (2, 15, 1, 15),
                (2, 13, 3, 13),
                (18, 16, 19, 16), (19, 17, 19, 16), (21, 17, 20, 17), (24, 17, 25, 17),
                (25, 17, 25, 16), (19, 10, 19, 11), (22, 10, 22, 11), (26, 10, 26, 11),
                (18, 7, 19, 7), (20, 6, 20, 5), (18, 3, 19, 3), (22, 2, 23, 2),
                (25, 3, 25, 4), (25, 1, 25, 2)
            };
            foreach (var z in new[] { 4, 6, 8, 10, 12, 14 })
            {
                doors.Add((6, z, 7, z));
                doors.Add((15, z, 14, z));
            }

            return doors.ToArray();
        }

        /// <summary>The fixed 27x21 school plan. No random draws are used here.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceSchoolRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>(s_SchoolRooms.Length);
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            foreach (var spec in s_SchoolRooms)
                AddSchoolRoom(context.Plan, level, rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static void AddSchoolRoom(GenerationPlan plan, int level, List<RoomRegion> rooms, int[,] roomAt,
            (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra) spec)
        {
            var index = rooms.Count;
            var minX = spec.Ix0;
            var minZ = spec.Iz0;
            var maxX = spec.Ix1;
            var maxZ = spec.Iz1;
            if (spec.Extra != null)
                for (var i = 0; i + 1 < spec.Extra.Length; i += 2)
                {
                    minX = Mathf.Min(minX, spec.Extra[i]);
                    maxX = Mathf.Max(maxX, spec.Extra[i]);
                    minZ = Mathf.Min(minZ, spec.Extra[i + 1]);
                    maxZ = Mathf.Max(maxZ, spec.Extra[i + 1]);
                }

            rooms.Add(new RoomRegion(minX, minZ, maxX + 1, maxZ + 1, spec.Name, spec.Type));
            for (var x = spec.Ix0; x <= spec.Ix1; x++)
                for (var z = spec.Iz0; z <= spec.Iz1; z++)
                    ClaimSchoolCell(plan, level, roomAt, index, x, z);
            if (spec.Extra == null)
                return;
            for (var i = 0; i + 1 < spec.Extra.Length; i += 2)
                ClaimSchoolCell(plan, level, roomAt, index, spec.Extra[i], spec.Extra[i + 1]);
        }

        private static void ClaimSchoolCell(GenerationPlan plan, int level, int[,] roomAt, int room, int x, int z)
        {
            if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                return;
            if (IsCut(plan, level, x, z)) // high-school dispatch
                return;
            if (roomAt[x, z] < 0)
                roomAt[x, z] = room;
        }

        /// <summary>The reference's two exterior doors: Reception south and Kitchen east.</summary>
        private static HashSet<int> PickSchoolDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>
            {
                10,
                2 * groundWidth + groundDepth + 2
            };
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>One seed per exterior door, so both entrance wings are reachable.</summary>
        private static List<int> SchoolReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (level != 0 || context == null)
                return seeds;

            foreach (var door in PickSchoolDoorIndices(context.Plan, context.Settings, width, depth))
            {
                var cell = SchoolDoorCell(door, width, depth);
                var room = roomAt[cell.ix, cell.iz];
                if (room >= 0 && room < rooms.Count && !seeds.Contains(room))
                    seeds.Add(room);
            }

            return seeds;
        }

        private static (int ix, int iz) SchoolDoorCell(int segment, int width, int depth)
        {
            if (segment < width) return (segment, 0);
            if (segment < 2 * width) return (segment - width, depth - 1);
            if (segment < 2 * width + depth) return (0, segment - 2 * width);
            return (width - 1, segment - 2 * width - depth);
        }

        private static List<LargeCoreRect> SchoolCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>Six authored footprint holes on the ground level.</summary>
        private static List<RectInt> SchoolFootprintCutouts(GenerationPlan plan,
            ResidentialHouseTemplate template, int level) =>
            level == 0
                ? new List<RectInt>
                {
                    new(0, 0, 1, 5), new(0, 5, 3, 7), new(8, 3, 6, 13),
                    new(17, 0, 2, 2), new(16, 17, 3, 4), new(19, 18, 8, 3)
                }
                : new List<RectInt>();

        /// <summary>Four courtyard doors on the ground level, one per courtyard-facing corridor.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> SchoolCutoutDoors(GenerationPlan plan,
            ResidentialHouseTemplate template, int level) =>
            level == 0
                ? new List<(Vector2Int owned, Vector2Int cut)>
                {
                    (new Vector2Int(7, 9), new Vector2Int(8, 9)),
                    (new Vector2Int(14, 9), new Vector2Int(13, 9)),
                    (new Vector2Int(10, 2), new Vector2Int(10, 3)),
                    (new Vector2Int(11, 16), new Vector2Int(11, 15))
                }
                : new List<(Vector2Int owned, Vector2Int cut)>();

        /// <summary>The reference's 58 interior doors; every other shared edge stays solid.</summary>
        private static void ApplySchoolDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in s_SchoolDoors)
                doors.Add(SchoolEdgeKey(door.Ax, door.Az, door.Bx, door.Bz));

            doorCells?.Clear();
            for (var i = 0; i < planned.Count; i++)
            {
                var wall = planned[i];
                if (!TryWallCellPair(width, depth, wall, out var a, out var b))
                    continue;

                var isDoor = doors.Contains(SchoolEdgeKey(a.x, a.z, b.x, b.z));
                planned[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoor);
                if (!isDoor || doorCells == null)
                    continue;
                doorCells.Add((a.x, a.z));
                doorCells.Add((b.x, b.z));
            }
        }

        private static (int ax, int az, int bx, int bz) SchoolEdgeKey(int ax, int az, int bx, int bz) =>
            ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);

        internal static ResidentialHouseTemplate CreateSchoolTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = SchoolDisplayName;
            template.DisplayName = SchoolDisplayName;
            template.LotType = CityDistrictType.Residential;
            template.PreferredFloorCount = 1;
            template.MinFootprintWidth = 27;
            template.MaxFootprintWidth = 27;
            template.MinFootprintDepth = 21;
            template.MaxFootprintDepth = 21;
            template.MinExteriorDoors = 2;
            template.MaxExteriorDoors = 6;
            template.RequiredRooms = new[]
            {
                SchoolEntry(RoomType.Office, 3), SchoolEntry(RoomType.StaffRoom, 1),
                SchoolEntry(RoomType.Briefing, 1), SchoolEntry(RoomType.Reception, 1),
                SchoolEntry(RoomType.ExamRoom, 1), SchoolEntry(RoomType.Interview, 3),
                SchoolEntry(RoomType.Bathroom, 8), SchoolEntry(RoomType.Hallway, 6),
                SchoolEntry(RoomType.Laboratory, 2), SchoolEntry(RoomType.Stockroom, 2),
                SchoolEntry(RoomType.Library, 1), SchoolEntry(RoomType.Workshop, 2),
                SchoolEntry(RoomType.Classroom, 13), SchoolEntry(RoomType.ChangeRoom, 2),
                SchoolEntry(RoomType.Gym, 1), SchoolEntry(RoomType.Storage, 2),
                SchoolEntry(RoomType.Auditorium, 1), SchoolEntry(RoomType.Dining, 1),
                SchoolEntry(RoomType.CommercialKitchen, 1), SchoolEntry(RoomType.Utility, 1)
            };
            return template;
        }

        private static RoomTemplateEntry SchoolEntry(RoomType type, int count) =>
            new() { RoomType = type, MinCount = count, MaxCount = count };
    }
}
#endif
