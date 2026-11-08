#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private readonly struct LargeRoomSpec
        {
            internal readonly RoomType Type;
            internal readonly int Width;
            internal readonly string Name;

            internal LargeRoomSpec(RoomType type, int width, string name)
            {
                Type = type;
                Width = width;
                Name = name;
            }
        }

        /// <summary>
        ///     Deterministic double-loaded hospital floor: end cores, a z=1 corridor, a one-deep front
        ///     band and a two-deep back band. No random draws are used here.
        /// </summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceHospitalProgramRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            if (HospitalForms.TryGet(width, depth, out var form))
                return PlaceHospitalFormRooms(context, level, form);

            // shortcut: the D=4 path is retired once the template is D=5.
            var cores = LargeCoresForWidth(width);
            if (cores.Count < 2 || depth < 4)
                return (rooms, roomAt);

            // One corridor room across the whole long axis. The core back blocks join it so the
            // stair foot/landing is on the corridor room itself, with no single-edge doorway.
            var corridor = AddLargeRoom(rooms, roomAt, 0, 1, width, 2, "Hallway", RoomType.Hallway);

            for (var c = 0; c < cores.Count; c++)
            {
                var core = cores[c];
                AddLargeRoom(rooms, roomAt, core.X0, 0, core.X1, 1, "Hallway", RoomType.Hallway);
                ClaimLargeCells(roomAt, corridor, core.X0, 2, core.X1, 4);
                if (!context.Plan.NeedsStairs)
                    continue;

                // The stair cell of this level's flight and the hole left by the flight below both
                // become Stairwell rooms; InjectStairwellRooms claims them.
                if (level < context.Plan.FloorCount - 1)
                    ClearLargeStairCell(roomAt, core, level);
                if (level > 0)
                    ClearLargeStairCell(roomAt, core, level - 1);
            }

            PlaceLargeFrontBand(rooms, roomAt, level, width, cores);
            PlaceLargeBackBand(rooms, roomAt, level, width, cores);
            return (rooms, roomAt);
        }

        private static void ClaimLargeCells(int[,] roomAt, int room, int x0, int z0, int x1, int z1)
        {
            for (var x = x0; x < x1; x++)
                for (var z = z0; z < z1; z++)
                {
                    if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                        continue;
                    if (roomAt[x, z] < 0)
                        roomAt[x, z] = room;
                }
        }

        private static void ClearLargeStairCell(int[,] roomAt, LargeCoreRect core, int level)
        {
            var cell = LargeStairCell(core, level);
            if (cell.ix < 0 || cell.iz < 0 || cell.ix >= roomAt.GetLength(0) || cell.iz >= roomAt.GetLength(1))
                return;
            roomAt[cell.ix, cell.iz] = -1;
        }

        private static void PlaceLargeFrontBand(List<RoomRegion> rooms, int[,] roomAt, int level, int width,
            List<LargeCoreRect> cores)
        {
            var intervals = LargeFrontIntervals(width, cores);
            if (intervals.Count == 0)
                return;

            if (level == 0)
            {
                var freeWidth = intervals[0].x1 - intervals[0].x0;
                var entryWidth = Mathf.Min(4, freeWidth);
                var entryStart = intervals.Count == 1
                    ? intervals[0].x0 + (freeWidth - entryWidth) / 2
                    : Mathf.Max(intervals[0].x0, intervals[0].x1 - entryWidth);
                // Keep the left remainder even so 2-wide rooms tile it without a dropped entry.
                if (intervals.Count == 1 && ((entryStart - intervals[0].x0) & 1) != 0 &&
                    entryStart + entryWidth < intervals[0].x1)
                    entryStart++;
                AddLargeRoom(rooms, roomAt, entryStart, 0, entryStart + entryWidth, 1, "Entry", RoomType.Entry);
                intervals = SubtractLargeInterval(intervals, entryStart, entryStart + entryWidth);
            }

            FillLargeBand(rooms, roomAt, intervals, FrontBandSpecs(level, width), FrontFillSpec(level), 0, 1);
        }

        private static List<(int x0, int x1)> LargeFrontIntervals(int width, List<LargeCoreRect> cores)
        {
            var intervals = new List<(int x0, int x1)>(2);
            var start = cores[0].X1;
            var end = cores[1].X0;
            for (var c = 2; c < cores.Count; c++)
            {
                if (cores[c].X0 > start)
                    intervals.Add((start, cores[c].X0));
                start = cores[c].X1;
            }

            if (start < end)
                intervals.Add((start, end));
            return intervals;
        }

        private static List<LargeRoomSpec> FrontBandSpecs(int level, int width)
        {
            var specs = new List<LargeRoomSpec>(6);
            if (level == 0)
            {
                specs.Add(new LargeRoomSpec(RoomType.Office, 2, "Office"));
                specs.Add(new LargeRoomSpec(RoomType.Bathroom, 2, "Bathroom"));
                specs.Add(new LargeRoomSpec(RoomType.Bathroom, 2, "Bathroom"));
                specs.Add(new LargeRoomSpec(RoomType.Storage, 2, "Storage"));
                return specs;
            }

            var corridorLength = Mathf.Max(1, width - 6);
            var offices = Mathf.Max(1, corridorLength / 10);
            var wards = Mathf.Max(1, LargeBandWidth(width) / 2);
            var bathrooms = Mathf.Max(1, wards / 4);
            if (level >= 3)
                offices++;

            var budget = LargeBandWidth(width) - (level == 0 ? 4 : 0);
            while (bathrooms > 1 && offices * 2 + bathrooms * 2 + 4 > budget)
                bathrooms--;

            for (var i = 0; i < offices; i++)
                specs.Add(new LargeRoomSpec(RoomType.Office, 2, "Office"));
            for (var i = 0; i < bathrooms; i++)
                specs.Add(new LargeRoomSpec(RoomType.Bathroom, 2, "Bathroom"));
            specs.Add(new LargeRoomSpec(RoomType.Storage, 2, "Storage"));
            specs.Add(new LargeRoomSpec(RoomType.StaffRoom, 2, "StaffRoom"));
            return specs;
        }

        private static LargeRoomSpec FrontFillSpec(int level) =>
            level == 0
                ? new LargeRoomSpec(RoomType.Bathroom, 2, "Bathroom")
                : new LargeRoomSpec(RoomType.Office, 2, "Office");

        private static void PlaceLargeBackBand(List<RoomRegion> rooms, int[,] roomAt, int level, int width,
            List<LargeCoreRect> cores)
        {
            var intervals = LargeBackIntervals(width, cores);
            if (level == 0)
            {
                var waiting = new LargeRoomSpec(RoomType.LivingRoom, 4, "Waiting");
                var waitingStart = ReserveWaiting(intervals, waiting.Width);
                if (waitingStart < 0)
                    return;
                AddLargeRoom(rooms, roomAt, waitingStart, 2, waitingStart + waiting.Width, 4,
                    waiting.Name, waiting.Type);

                var remaining = SubtractLargeInterval(intervals, waitingStart, waitingStart + waiting.Width);
                var baseSpecs = new List<LargeRoomSpec>(4)
                {
                    new LargeRoomSpec(RoomType.Pharmacy, 2, "Pharmacy"),
                    new LargeRoomSpec(RoomType.Utility, 2, "Utility"),
                    new LargeRoomSpec(RoomType.Bedroom, 2, "ER Bay"),
                    new LargeRoomSpec(RoomType.Bedroom, 2, "ER Bay")
                };
                FillLargeBand(rooms, roomAt, remaining, baseSpecs,
                    new LargeRoomSpec(RoomType.Bedroom, 2, "ER Bay"), 2, 4);
                return;
            }

            FillLargeBand(rooms, roomAt, intervals, new List<LargeRoomSpec>(),
                new LargeRoomSpec(RoomType.Bedroom, 2, "Ward"), 2, 4);
        }

        private static List<(int x0, int x1)> LargeBackIntervals(int width, List<LargeCoreRect> cores)
        {
            return LargeFrontIntervals(width, cores);
        }

        private static int LargeBandWidth(int width) => width - 6 - (width >= 26 ? 3 : 0);

        /// <summary>Centres the waiting room, or parks it against the middle core when there is one.</summary>
        private static int ReserveWaiting(List<(int x0, int x1)> intervals, int waitingWidth)
        {
            if (intervals.Count == 0)
                return -1;

            if (intervals.Count == 1)
            {
                var span = intervals[0].x1 - intervals[0].x0;
                var width = Mathf.Min(waitingWidth, span);
                return intervals[0].x0 + (span - width) / 2;
            }

            var left = intervals[0];
            var at = left.x1 - waitingWidth;
            return at >= left.x0 ? at : intervals[1].x0;
        }

        private static List<(int x0, int x1)> SubtractLargeInterval(
            List<(int x0, int x1)> intervals, int cutX0, int cutX1)
        {
            var result = new List<(int x0, int x1)>(intervals.Count + 1);
            foreach (var interval in intervals)
            {
                if (interval.x1 <= cutX0 || interval.x0 >= cutX1)
                {
                    result.Add(interval);
                    continue;
                }

                if (interval.x0 < cutX0)
                    result.Add((interval.x0, cutX0));
                if (interval.x1 > cutX1)
                    result.Add((cutX1, interval.x1));
            }

            return result;
        }

        /// <summary>
        ///     Fills each interval left to right with the base programme, repeating the fill room for the
        ///     remainder. A remainder too narrow for a room joins the previous room of the same band.
        /// </summary>
        private static void FillLargeBand(List<RoomRegion> rooms, int[,] roomAt,
            List<(int x0, int x1)> intervals, List<LargeRoomSpec> baseSpecs, LargeRoomSpec fillSpec,
            int z0, int z1)
        {
            var specIndex = 0;
            foreach (var interval in intervals)
            {
                var x = interval.x0;
                if (x >= interval.x1)
                    continue;

                var lastRoom = -1;
                while (x < interval.x1)
                {
                    var useFill = specIndex >= baseSpecs.Count;
                    var spec = useFill ? fillSpec : baseSpecs[specIndex];
                    if (x + spec.Width > interval.x1)
                        break;

                    lastRoom = AddLargeRoom(rooms, roomAt, x, z0, x + spec.Width, z1, spec.Name, spec.Type);
                    x += spec.Width;
                    if (!useFill)
                        specIndex++;
                }

                if (x >= interval.x1)
                    continue;

                if (lastRoom >= 0)
                {
                    ExtendLargeRoom(rooms, roomAt, lastRoom, interval.x1, z0, z1);
                    continue;
                }

                AddLargeRoom(rooms, roomAt, x, z0, interval.x1, z1, fillSpec.Name, fillSpec.Type);
            }
        }

        private static int AddLargeRoom(List<RoomRegion> rooms, int[,] roomAt,
            int x0, int z0, int x1, int z1, string name, RoomType type)
        {
            var index = rooms.Count;
            rooms.Add(new RoomRegion(x0, z0, x1, z1, name, type));
            for (var x = x0; x < x1; x++)
                for (var z = z0; z < z1; z++)
                {
                    if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                        continue;
                    if (roomAt[x, z] < 0)
                        roomAt[x, z] = index;
                }

            return index;
        }

        private static void ExtendLargeRoom(List<RoomRegion> rooms, int[,] roomAt, int room,
            int newX1, int z0, int z1)
        {
            var current = rooms[room];
            var from = Mathf.Max(current.Ix1, current.Ix0);
            var to = Mathf.Max(from, newX1);
            for (var x = from; x < to; x++)
                for (var z = z0; z < z1; z++)
                {
                    if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                        continue;
                    if (roomAt[x, z] < 0)
                        roomAt[x, z] = room;
                }

            rooms[room] = new RoomRegion(current.Ix0, current.Iz0, to, current.Iz1,
                current.Name, current.RoomType);
        }

        /// <summary>
        ///     One front door into the Entry and one egress at each end core. Three doors keeps the
        ///     template's 2-4 range.
        /// </summary>
        private static HashSet<int> PickHospitalDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            if (HospitalForms.TryGet(groundWidth, groundDepth, out var form))
                return PickHospitalFormDoorIndices(form, settings, groundWidth, groundDepth);

            var doors = new HashSet<int>();
            var entryX = FindLargeEntryCellX(plan, groundWidth / 2);
            entryX = Mathf.Clamp(entryX, 0, Mathf.Max(0, groundWidth - 1));
            doors.Add(entryX);

            var sideZ = Mathf.Clamp(1, 0, Mathf.Max(0, groundDepth - 1));
            doors.Add(2 * groundWidth + sideZ);
            doors.Add(2 * groundWidth + groundDepth + sideZ);
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        private static HashSet<int> PickHospitalFormDoorIndices(HospitalForm form, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var liftX = form.LiftX(groundWidth);
            var doors = new HashSet<int> { liftX, liftX + 1, 2 * groundWidth + groundDepth + 3 };
            if (form.BayKind == HospitalBayKind.Room)
                doors.Add(groundWidth + 1);
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>Rewrites the planned doorways to the form's fixed list. Only a v2 form acts.</summary>
        private static void ApplyHospitalDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned,
            HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            if (!HospitalForms.TryGet(width, depth, out var form) ||
                !HospitalForms.TryFit(form, width, out var levels) ||
                level < 0 || level >= levels.Count)
                return;

            var wanted = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in HospitalForms.DoorsFor(form, levels[level], level))
                wanted.Add(CanonicalDoor(door.ax, door.az, door.bx, door.bz));

            doorCells?.Clear();
            for (var i = 0; i < planned.Count; i++)
            {
                var wall = planned[i];
                var isDoor = TryWallCellPair(width, depth, wall, out var a, out var b) &&
                             wanted.Contains(CanonicalDoor(a.x, a.z, b.x, b.z));
                if (isDoor && doorCells != null)
                {
                    AddCell(doorCells, a.x, a.z);
                    AddCell(doorCells, b.x, b.z);
                }

                if (wall.IsDoorway == isDoor)
                    continue;
                planned[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoor);
            }
        }

        private static (int ax, int az, int bx, int bz) CanonicalDoor(int ax, int az, int bx, int bz) =>
            ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);

        private static int FindLargeEntryCellX(GenerationPlan plan, int fallback)
        {
            foreach (var floor in plan.FloorRoomPlans)
            {
                if (floor.Level != 0)
                    continue;
                for (var i = 0; i < floor.Rooms.Count; i++)
                {
                    var room = floor.Rooms[i];
                    if (room.RoomType != RoomType.Entry)
                        continue;
                    return (room.Ix0 + room.Ix1 - 1) / 2;
                }
            }

            return fallback;
        }
    }
}
#endif
