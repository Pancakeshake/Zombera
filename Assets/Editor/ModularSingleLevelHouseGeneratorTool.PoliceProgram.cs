#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string PoliceStationDisplayName = "Police Station";

        internal static bool UsesPoliceProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.CityCore && t.DisplayName == PoliceStationDisplayName;

        // Name, type, inclusive cell rect, then extra cells as x/z pairs.
        private static readonly (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra)[]
            s_PoliceRooms =
            {
                ("Break room", RoomType.StaffRoom, 0, 7, 1, 8, null),
                ("Lockers", RoomType.ChangeRoom, 2, 7, 2, 8, null),
                ("Staff WC", RoomType.Bathroom, 3, 7, 3, 8, null),
                ("Records", RoomType.Records, 4, 7, 4, 8, null),
                ("Evidence", RoomType.Evidence, 5, 7, 6, 8, null),
                ("Property intake", RoomType.Stockroom, 7, 7, 7, 8, null),
                ("Staff corridor", RoomType.Hallway, 0, 6, 7, 6, new[] { 7, 3, 7, 4, 7, 5 }),
                ("Sergeant", RoomType.Office, 0, 3, 1, 5, null),
                ("Briefing", RoomType.Briefing, 2, 3, 3, 5, null),
                ("Report writing", RoomType.Office, 4, 3, 6, 5, null),
                ("Booking", RoomType.Booking, 8, 6, 9, 8, null),
                ("Search / property", RoomType.Stockroom, 10, 7, 10, 8, null),
                ("Cell 1", RoomType.JailCell, 11, 7, 11, 8, null),
                ("Cell 2", RoomType.JailCell, 12, 7, 12, 8, null),
                ("Cell 3", RoomType.JailCell, 13, 7, 13, 8, null),
                ("Cell 4", RoomType.JailCell, 14, 7, 14, 8, null),
                ("Custody corridor", RoomType.Hallway, 10, 6, 14, 6, new[] { 10, 4, 10, 5 }),
                ("Custody interview", RoomType.Interview, 11, 4, 12, 5, null),
                ("Assessment", RoomType.ExamRoom, 13, 4, 14, 5, null),
                ("Public corridor", RoomType.Hallway, 8, 3, 9, 5,
                    new[] { 10, 3, 11, 3, 12, 3, 13, 3, 14, 3 }),
                ("Reception", RoomType.Reception, 6, 2, 9, 2, null),
                ("Public WC", RoomType.Bathroom, 4, 1, 4, 2, null),
                ("Waiting", RoomType.Waiting, 5, 0, 10, 1, new[] { 4, 0, 5, 2, 10, 2 }),
                ("Public interview", RoomType.Interview, 11, 0, 12, 2, null),
                ("Victim support", RoomType.Lounge, 13, 0, 14, 2, null)
            };

        private static readonly (int Ax, int Az, int Bx, int Bz)[] s_PoliceDoors =
        {
            (1, 6, 1, 7), (2, 6, 2, 7), (3, 6, 3, 7), (4, 6, 4, 7),
            (6, 6, 6, 7), (7, 6, 7, 7),
            (1, 6, 1, 5), (3, 6, 3, 5), (5, 6, 5, 5), (6, 6, 6, 5),
            (7, 3, 7, 2), (8, 1, 8, 2),
            (7, 6, 8, 6),
            (9, 6, 10, 6), (9, 8, 10, 8),
            (11, 6, 11, 7), (12, 6, 12, 7), (13, 6, 13, 7), (14, 6, 14, 7),
            (11, 6, 11, 5), (13, 6, 13, 5),
            (10, 3, 10, 2), (11, 3, 11, 2), (13, 3, 13, 2),
            (5, 1, 4, 1)
        };

        internal readonly struct PolicePartSpec
        {
            internal readonly string Name;
            internal readonly int Ix0;
            internal readonly int Iz0;
            internal readonly int Ix1;
            internal readonly int Iz1;
            internal readonly Vector2Int[] OpensInto;

            internal PolicePartSpec(string name, int ix0, int iz0, int ix1, int iz1,
                params Vector2Int[] opensInto)
            {
                Name = name;
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
                OpensInto = opensInto;
            }
        }

        private static readonly PolicePartSpec[] s_PoliceParts =
        {
            new("Vehicle arrival", 8, 9, 9, 10, new Vector2Int(8, 8)),
            new("Exercise court", 15, 5, 16, 8, new Vector2Int(14, 6)),
            new("Public entrance", 7, -1, 8, -1, new Vector2Int(7, 0), new Vector2Int(8, 0)),
            new("Staff entrance", -1, 6, -1, 6, new Vector2Int(0, 6))
        };

        internal static IReadOnlyList<PolicePartSpec> PoliceParts() => s_PoliceParts;

        /// <summary>The fixed 15x9 police plan. No random draws are used here.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlacePoliceRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>(s_PoliceRooms.Length);
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            foreach (var spec in s_PoliceRooms)
                AddPoliceRoom(context.Plan, level, rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static void AddPoliceRoom(GenerationPlan plan, int level, List<RoomRegion> rooms, int[,] roomAt,
            (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra) spec)
        {
            var index = rooms.Count;
            rooms.Add(new RoomRegion(spec.Ix0, spec.Iz0, spec.Ix1 + 1, spec.Iz1 + 1,
                spec.Name, spec.Type));
            for (var x = spec.Ix0; x <= spec.Ix1; x++)
                for (var z = spec.Iz0; z <= spec.Iz1; z++)
                    ClaimPoliceCell(plan, level, roomAt, index, x, z);
            if (spec.Extra == null)
                return;
            for (var i = 0; i + 1 < spec.Extra.Length; i += 2)
                ClaimPoliceCell(plan, level, roomAt, index, spec.Extra[i], spec.Extra[i + 1]);
        }

        private static void ClaimPoliceCell(GenerationPlan plan, int level, int[,] roomAt, int room, int x, int z)
        {
            if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                return;
            if (IsCut(plan, level, x, z)) // police-station dispatch
                return;
            if (roomAt[x, z] < 0)
                roomAt[x, z] = room;
        }

        /// <summary>The six reference doors: public pair, staff, emergency, vehicle and court.</summary>
        private static HashSet<int> PickPoliceDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>
            {
                7,
                8,
                groundWidth + 8,
                2 * groundWidth + 6,
                2 * groundWidth + groundDepth + 3,
                2 * groundWidth + groundDepth + 6
            };
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>One reachability seed per zone, from the exterior doors the picker chose.</summary>
        private static List<int> PoliceReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (level != 0 || context == null)
                return seeds;

            foreach (var door in PickPoliceDoorIndices(context.Plan, context.Settings, width, depth))
            {
                var cell = PoliceDoorCell(door, width, depth);
                var room = roomAt[cell.ix, cell.iz];
                if (room >= 0 && room < rooms.Count && !seeds.Contains(room))
                    seeds.Add(room);
            }

            return seeds;
        }

        /// <summary>The inside cell a perimeter segment fronts, in BuildPerimeterSegments' ring order.</summary>
        private static (int ix, int iz) PoliceDoorCell(int segment, int width, int depth)
        {
            if (segment < width) return (segment, 0);
            if (segment < 2 * width) return (segment - width, depth - 1);
            if (segment < 2 * width + depth) return (0, segment - 2 * width);
            return (width - 1, segment - 2 * width - depth);
        }

        private static List<LargeCoreRect> PoliceCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>The notch is the only footprint cut-out: x=0..3, z=0..2 on the ground level.</summary>
        private static List<RectInt> PoliceFootprintCutouts(GenerationPlan plan,
            ResidentialHouseTemplate template, int level) =>
            level == 0
                ? new List<RectInt> { new(0, 0, 4, 3) }
                : new List<RectInt>();

        /// <summary>Exactly the reference interior doors; every other shared edge stays solid.</summary>
        private static void ApplyPoliceDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in s_PoliceDoors)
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

        private static (int ax, int az, int bx, int bz) EdgeKey(int ax, int az, int bx, int bz) =>
            ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);

        internal static ResidentialHouseTemplate CreatePoliceStationTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = PoliceStationDisplayName;
            template.DisplayName = PoliceStationDisplayName;
            template.LotType = CityDistrictType.CityCore;
            template.PreferredFloorCount = 1;
            template.MinFootprintWidth = 15;
            template.MaxFootprintWidth = 15;
            template.MinFootprintDepth = 9;
            template.MaxFootprintDepth = 9;
            template.MinExteriorDoors = 6;
            template.MaxExteriorDoors = 6;
            template.RequiredRooms = new[]
            {
                Entry(RoomType.StaffRoom, 1), Entry(RoomType.ChangeRoom, 1),
                Entry(RoomType.Bathroom, 2), Entry(RoomType.Records, 1),
                Entry(RoomType.Evidence, 1), Entry(RoomType.Stockroom, 2),
                Entry(RoomType.Hallway, 3), Entry(RoomType.Office, 2),
                Entry(RoomType.Briefing, 1), Entry(RoomType.Booking, 1),
                Entry(RoomType.JailCell, 4), Entry(RoomType.Interview, 2),
                Entry(RoomType.ExamRoom, 1), Entry(RoomType.Reception, 1),
                Entry(RoomType.Waiting, 1), Entry(RoomType.Lounge, 1)
            };
            return template;
        }

        private static RoomTemplateEntry Entry(RoomType type, int count) =>
            new() { RoomType = type, MinCount = count, MaxCount = count };
    }
}
#endif
