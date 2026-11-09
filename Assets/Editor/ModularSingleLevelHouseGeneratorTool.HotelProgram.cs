#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string HotelDisplayName = "Hotel";

        internal static bool UsesHotelProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.CityCore && t.DisplayName == HotelDisplayName;

        /// <summary>
        ///     The fixed hotel plan: the ground programme or the 19-bay guest floor. The two stair flights
        ///     are cleared so InjectStairwellRooms claims them, exactly like the hospital programme.
        /// </summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceHotelRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>(45);
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            var specs = level == 0
                ? HotelLayout.GroundRooms()
                : HotelLayout.GuestRooms(context.RandomSeed, level);
            foreach (var spec in specs)
                AddHotelRoom(context.Plan, level, rooms, roomAt, spec);

            if (context.Plan.NeedsStairs)
                foreach (var core in HotelCoresFor(context.Plan, context.ActiveTemplate))
                {
                    if (level < context.Plan.FloorCount - 1)
                        ClearLargeStairCell(roomAt, core, level);
                    if (level > 0)
                        ClearLargeStairCell(roomAt, core, level - 1);
                }

            return (rooms, roomAt);
        }

        private static void AddHotelRoom(GenerationPlan plan, int level, List<RoomRegion> rooms,
            int[,] roomAt, HotelLayout.RoomSpec spec)
        {
            var index = rooms.Count;
            rooms.Add(new RoomRegion(spec.Ix0, spec.Iz0, spec.Ix1 + 1, spec.Iz1 + 1,
                spec.Name, spec.Type));
            for (var x = spec.Ix0; x <= spec.Ix1; x++)
                for (var z = spec.Iz0; z <= spec.Iz1; z++)
                    ClaimHotelCell(plan, level, roomAt, index, x, z);
            if (spec.Extra == null)
                return;
            for (var i = 0; i + 1 < spec.Extra.Length; i += 2)
                ClaimHotelCell(plan, level, roomAt, index, spec.Extra[i], spec.Extra[i + 1]);
        }

        private static void ClaimHotelCell(GenerationPlan plan, int level, int[,] roomAt, int room, int x, int z)
        {
            if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                return;
            if (IsCut(plan, level, x, z))
                return;
            if (roomAt[x, z] < 0)
                roomAt[x, z] = room;
        }

        /// <summary>The service entry: the west wall segment fronting (0,10).</summary>
        private static HashSet<int> PickHotelDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int> { 2 * groundWidth + 10 };
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        private static List<LargeCoreRect> HotelCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template)
        {
            var cores = new List<LargeCoreRect>(HotelLayout.Cores.Length);
            foreach (var core in HotelLayout.Cores)
                cores.Add(new LargeCoreRect(core.X0, core.Z0, core.X1, core.Z1,
                    core.EvenStair, core.EvenRotation, core.OddStair, core.OddRotation));
            return cores;
        }

        /// <summary>The U-shaped courtyard is cut on every level.</summary>
        private static List<RectInt> HotelFootprintCutouts(GenerationPlan plan,
            ResidentialHouseTemplate template, int level) =>
            new() { HotelLayout.Courtyard };

        /// <summary>The two main-entrance doors and the bar terrace door, level 0 only.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> HotelCutoutDoors(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            if (level != 0)
                return new List<(Vector2Int owned, Vector2Int cut)>();
            return new List<(Vector2Int owned, Vector2Int cut)>
            {
                (new Vector2Int(8, 9), new Vector2Int(8, 8)),
                (new Vector2Int(9, 9), new Vector2Int(9, 8)),
                (new Vector2Int(2, 1), new Vector2Int(3, 1))
            };
        }

        /// <summary>The ground floor seeds every exterior-door zone; guest floors seed the corridor.</summary>
        private static List<int> HotelReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (context == null)
                return seeds;

            if (level != 0)
            {
                AddHotelSeed(seeds, rooms, FindHotelRoom(rooms, "Corridor"));
                return seeds;
            }

            foreach (var door in PickHotelDoorIndices(context.Plan, context.Settings, width, depth))
            {
                var cell = HotelDoorCell(door, width, depth);
                if (cell.ix < 0 || cell.iz < 0 || cell.ix >= width || cell.iz >= depth)
                    continue;
                AddHotelSeed(seeds, rooms, roomAt[cell.ix, cell.iz]);
            }

            foreach (var (owned, cut) in HotelCutoutDoors(context.Plan, context.ActiveTemplate, 0))
                AddHotelSeed(seeds, rooms, roomAt[owned.x, owned.y]);
            return seeds;
        }

        private static void AddHotelSeed(List<int> seeds, List<RoomRegion> rooms, int room)
        {
            if (room >= 0 && room < rooms.Count && !seeds.Contains(room))
                seeds.Add(room);
        }

        private static int FindHotelRoom(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        /// <summary>The inside cell a perimeter segment fronts, in BuildPerimeterSegments' ring order.</summary>
        private static (int ix, int iz) HotelDoorCell(int segment, int width, int depth)
        {
            if (segment < width) return (segment, 0);
            if (segment < 2 * width) return (segment - width, depth - 1);
            if (segment < 2 * width + depth) return (0, segment - 2 * width);
            return (width - 1, segment - 2 * width - depth);
        }

        /// <summary>Exactly the level's door table; every other shared room edge stays solid.</summary>
        private static void ApplyHotelDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in HotelLayout.DoorsFor(level))
                doors.Add(HotelEdgeKey(door.Ax, door.Az, door.Bx, door.Bz));

            doorCells?.Clear();
            for (var i = 0; i < planned.Count; i++)
            {
                var wall = planned[i];
                if (!TryWallCellPair(width, depth, wall, out var a, out var b))
                    continue;

                var isDoor = doors.Contains(HotelEdgeKey(a.x, a.z, b.x, b.z));
                planned[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoor);
                if (!isDoor || doorCells == null)
                    continue;
                doorCells.Add((a.x, a.z));
                doorCells.Add((b.x, b.z));
            }
        }

        private static (int ax, int az, int bx, int bz) HotelEdgeKey(int ax, int az, int bx, int bz) =>
            ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);

        internal static IReadOnlyList<HotelLayout.PartSpec> HotelParts() => HotelLayout.Parts;

        internal static ResidentialHouseTemplate CreateHotelTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = HotelDisplayName;
            template.DisplayName = HotelDisplayName;
            template.LotType = CityDistrictType.CityCore;
            template.PreferredFloorCount = 4;
            template.MinFootprintWidth = HotelLayout.Width;
            template.MaxFootprintWidth = HotelLayout.Width;
            template.MinFootprintDepth = HotelLayout.Depth;
            template.MaxFootprintDepth = HotelLayout.Depth;
            template.MinExteriorDoors = 4;
            template.MaxExteriorDoors = 4;
            template.RequiredRooms = new[]
            {
                HotelRoomEntry(RoomType.Hallway, 3), HotelRoomEntry(RoomType.Bedroom, 19),
                HotelRoomEntry(RoomType.Bathroom, 19),
                HotelRoomEntry(RoomType.Waiting, 1), HotelRoomEntry(RoomType.Reception, 1),
                HotelRoomEntry(RoomType.Lounge, 1), HotelRoomEntry(RoomType.Briefing, 1),
                HotelRoomEntry(RoomType.Gym, 1), HotelRoomEntry(RoomType.Dining, 3),
                HotelRoomEntry(RoomType.CommercialKitchen, 2), HotelRoomEntry(RoomType.Stockroom, 1),
                HotelRoomEntry(RoomType.Storage, 1), HotelRoomEntry(RoomType.Office, 1),
                HotelRoomEntry(RoomType.CleanUtility, 2), HotelRoomEntry(RoomType.Utility, 1),
                HotelRoomEntry(RoomType.StaffRoom, 1), HotelRoomEntry(RoomType.LiftShaft, 2)
            };
            return template;
        }

        private static RoomTemplateEntry HotelRoomEntry(RoomType type, int count) =>
            new() { RoomType = type, MinCount = count, MaxCount = count };
    }
}
#endif
