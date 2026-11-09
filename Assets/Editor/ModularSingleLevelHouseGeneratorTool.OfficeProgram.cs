#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string OfficeDisplayName = "Office Building";

        internal static bool UsesOfficeProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.CityCore && t.DisplayName == OfficeDisplayName;

        /// <summary>Office windows are every non-door ring segment; Planning already excludes doors.</summary>
        private static bool OfficeWindows(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth) => true;

        /// <summary>Ground is the named public programme; every upper level is the typical open floor.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceOfficeRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            foreach (var spec in OfficeLayout.RoomsFor(level))
                AddOfficeRoom(rooms, roomAt, spec);

            var cores = OfficeCoresFor(context.Plan);
            if (!context.Plan.NeedsStairs)
                return (rooms, roomAt);

            foreach (var core in cores)
            {
                if (level < context.Plan.FloorCount - 1)
                    ClearLargeStairCell(roomAt, core, level);
                if (level > 0)
                    ClearLargeStairCell(roomAt, core, level - 1);
            }

            return (rooms, roomAt);
        }

        private static void AddOfficeRoom(List<RoomRegion> rooms, int[,] roomAt, OfficeRoomSpec spec)
        {
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = int.MinValue;
            var maxZ = int.MinValue;
            foreach (var rect in spec.Rects)
            {
                minX = Mathf.Min(minX, rect.x);
                minZ = Mathf.Min(minZ, rect.y);
                maxX = Mathf.Max(maxX, rect.x + rect.width);
                maxZ = Mathf.Max(maxZ, rect.y + rect.height);
            }

            if (minX > maxX)
                return;
            var index = rooms.Count;
            rooms.Add(new RoomRegion(minX, minZ, maxX, maxZ, spec.Name, spec.Type));
            foreach (var rect in spec.Rects)
                for (var x = rect.x; x < rect.x + rect.width; x++)
                    for (var z = rect.y; z < rect.y + rect.height; z++)
                        if (x >= 0 && z >= 0 && x < roomAt.GetLength(0) && z < roomAt.GetLength(1) &&
                            roomAt[x, z] < 0)
                            roomAt[x, z] = index;
        }

        private static List<LargeCoreRect> OfficeCoresFor(GenerationPlan plan) =>
            plan == null || plan.Width < 24 || plan.Depth < 9 ? new List<LargeCoreRect>() : OfficeCores();

        internal static List<LargeCoreRect> OfficeCores()
        {
            var cores = new List<LargeCoreRect>(2)
            {
                new(0, 0, 2, 5, (0, 4), 180f, (1, 2), 0f),
                new(22, 0, 24, 5, (23, 4), 180f, (22, 2), 0f)
            };
            return cores;
        }

        /// <summary>Two entrance leaves and one rear service door; nothing else is allowed through the ring.</summary>
        private static HashSet<int> PickOfficeDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var serviceX = Mathf.Clamp(15, 0, Mathf.Max(0, groundWidth - 1));
            var doors = new HashSet<int> { 11, 12, groundWidth + serviceX };
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>Ground seeds every room the ring doors enter; upper floors seed the corridor.</summary>
        private static List<int> OfficeReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (context == null)
                return seeds;

            if (level == 0)
            {
                foreach (var segment in PickOfficeDoorIndices(context.Plan, context.Settings, width, depth))
                {
                    var cell = OfficeDoorCell(segment, width, depth);
                    var room = roomAt[cell.ix, cell.iz];
                    if (room >= 0 && room < rooms.Count && !seeds.Contains(room))
                        seeds.Add(room);
                }

                return seeds;
            }

            for (var i = 0; i < rooms.Count; i++)
                if (string.Equals(rooms[i].Name, "Corridor", StringComparison.Ordinal))
                {
                    seeds.Add(i);
                    break;
                }

            return seeds;
        }

        private static (int ix, int iz) OfficeDoorCell(int segment, int width, int depth)
        {
            if (segment < width) return (segment, 0);
            if (segment < 2 * width) return (segment - width, depth - 1);
            if (segment < 2 * width + depth) return (0, segment - 2 * width);
            return (width - 1, segment - 2 * width - depth);
        }

        /// <summary>Exactly the authored level's doorways; every other shared edge stays solid.</summary>
        private static void ApplyOfficeDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in OfficeLayout.DoorsFor(level))
                doors.Add(OfficeEdgeKey(door.Ax, door.Az, door.Bx, door.Bz));

            doorCells?.Clear();
            for (var i = 0; i < planned.Count; i++)
            {
                var wall = planned[i];
                if (!TryWallCellPair(width, depth, wall, out var a, out var b))
                    continue;

                var isDoor = doors.Contains(OfficeEdgeKey(a.x, a.z, b.x, b.z));
                planned[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoor);
                if (!isDoor || doorCells == null)
                    continue;
                doorCells.Add((a.x, a.z));
                doorCells.Add((b.x, b.z));
            }
        }

        private static (int ax, int az, int bx, int bz) OfficeEdgeKey(int ax, int az, int bx, int bz) =>
            ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);

        /// <summary>The rear service door is the only vehicle edge, on ground only.</summary>
        private static List<(Vector2Int owned, Vector2Int outside)> OfficeVehicleDoorEdges(
            GenerationPlan plan, ResidentialHouseTemplate template, int level)
        {
            if (level != 0)
                return new List<(Vector2Int owned, Vector2Int outside)>();
            return new List<(Vector2Int owned, Vector2Int outside)>
                { (new Vector2Int(15, 8), new Vector2Int(15, 9)) };
        }

        private static List<LargeFixture> OfficeFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            var fixtures = new List<LargeFixture>();
            foreach (var spec in OfficeLayout.FixturesFor(level))
                fixtures.Add(new LargeFixture(spec.Cells, spec.Kind, spec.Yaw, spec.Depth));
            return fixtures;
        }

        internal static IReadOnlyList<OfficePartSpec> OfficeParts() => OfficeLayout.Parts;

        internal static ResidentialHouseTemplate CreateOfficeTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = "OfficeBuilding";
            template.DisplayName = OfficeDisplayName;
            template.LotType = CityDistrictType.CityCore;
            template.PreferredFloorCount = 4;
            template.MinFootprintWidth = 24;
            template.MaxFootprintWidth = 24;
            template.MinFootprintDepth = 9;
            template.MaxFootprintDepth = 9;
            template.MinExteriorDoors = 3;
            template.MaxExteriorDoors = 3;
            template.RequiredRooms = new[]
            {
                OfficeEntry(RoomType.Entry, 1), OfficeEntry(RoomType.Waiting, 1),
                OfficeEntry(RoomType.Reception, 1), OfficeEntry(RoomType.Hallway, 3),
                OfficeEntry(RoomType.Office, 4), OfficeEntry(RoomType.Briefing, 3),
                OfficeEntry(RoomType.Utility, 3), OfficeEntry(RoomType.Bathroom, 2),
                OfficeEntry(RoomType.LiftShaft, 2), OfficeEntry(RoomType.Storage, 1),
                OfficeEntry(RoomType.StaffRoom, 1), OfficeEntry(RoomType.CommercialKitchen, 1),
                OfficeEntry(RoomType.Dining, 1), OfficeEntry(RoomType.Lounge, 1),
                OfficeEntry(RoomType.Stairwell, 2)
            };
            return template;
        }

        private static RoomTemplateEntry OfficeEntry(RoomType type, int count) =>
            new() { RoomType = type, MinCount = count, MaxCount = count };
    }
}
#endif
