#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>CityCore skyscrapers use the tower programme; police stay on the default path.</summary>
        internal static bool UsesTowerProgram(ResidentialHouseTemplate template) =>
            template != null &&
            template.LotType == CityDistrictType.CityCore &&
            template.DisplayName != null &&
            template.DisplayName.IndexOf("skyscraper", System.StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        ///     The smallest centred shaft: one 1x1 stair well whose flight alternates direction every
        ///     level, ringed by a Hallway lobby so each foot and landing lands on a circulation cell.
        /// </summary>
        private static List<LargeCoreRect> TowerCoresFor(GenerationPlan plan)
        {
            var cores = new List<LargeCoreRect>(1);
            if (plan == null || plan.Width < 3 || plan.Depth < 3)
                return cores;

            var x0 = Mathf.Clamp((plan.Width - 1) / 2, 1, plan.Width - 2);
            var z0 = Mathf.Clamp(plan.Depth / 2, 1, plan.Depth - 2);
            cores.Add(new LargeCoreRect(x0, z0, x0 + 1, z0 + 1,
                (x0, z0), 0f, (x0, z0), 180f));
            return cores;
        }

        /// <summary>
        ///     L0: a front lobby, a back office and one bath. Upper floors: an open office wrapping the
        ///     core, one bath and a two-cell meeting room at the left end. The stair cell stays free for
        ///     the stairwell pass, which runs after this method.
        /// </summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceTowerProgramRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            var cores = TowerCoresFor(context.Plan);
            if (cores.Count == 0)
                return (rooms, roomAt);

            var core = cores[0];
            AddLargeRoom(rooms, roomAt, core.X1, core.Z0, core.X1 + 1, core.Z0 + 1,
                "Bathroom", RoomType.Bathroom);

            // A Hallway ring around the core keeps every flight's foot and landing on a circulation
            // cell and gives the bath its required Hallway edge. On L0 it also takes the left column
            // so the Entry stays a single front-band room.
            var lobbyX0 = level == 0 ? 0 : core.X0 - 1;
            AddLargeRoom(rooms, roomAt, lobbyX0, core.Z0 - 1, core.X1 + 1, core.Z1 + 1,
                "Stair lobby", RoomType.Hallway);

            if (level == 0)
            {
                AddLargeRoom(rooms, roomAt, 0, 0, width, 1, "Entry lobby", RoomType.Entry);
                AddLargeRoom(rooms, roomAt, core.X1 + 1, 1, width, depth,
                    "Reception", RoomType.Office);
            }
            else
            {
                AddLargeRoom(rooms, roomAt, 0, Mathf.Max(0, depth - 2), core.X0 - 1, depth,
                    "Staff room", RoomType.StaffRoom);
                AddLargeRoom(rooms, roomAt, 0, 0, width, depth, "Open office", RoomType.Office);
            }

            ClearTowerStairCell(roomAt, core, level, context.Plan);
            ClearTowerStairCell(roomAt, core, level - 1, context.Plan);
            return (rooms, roomAt);
        }

        private static void ClearTowerStairCell(int[,] roomAt, LargeCoreRect core, int level,
            GenerationPlan plan)
        {
            if (level < 0 || level >= plan.FloorCount - 1)
                return;
            var cell = LargeStairCell(core, level);
            if (cell.ix >= 0 && cell.iz >= 0 && cell.ix < roomAt.GetLength(0) &&
                cell.iz < roomAt.GetLength(1))
                roomAt[cell.ix, cell.iz] = -1;
        }

        /// <summary>
        ///     The staff room meets the office along one edge, which the doorway pass keeps solid for
        ///     want of a second panel. Mark that edge a doorway so the meeting room opens into the office.
        /// </summary>
        private static void EnsureTowerStaffDoor(List<RoomRegion> rooms,
            List<PlannedInteriorWallSegment> walls)
        {
            var staff = -1;
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].RoomType == RoomType.StaffRoom)
                {
                    staff = i;
                    break;
                }

            if (staff < 0)
                return;
            for (var i = 0; i < walls.Count; i++)
            {
                var wall = walls[i];
                if (wall.IsDoorway)
                    continue;
                var other = wall.RoomA == staff ? wall.RoomB : wall.RoomB == staff ? wall.RoomA : -1;
                if (other < 0 || other >= rooms.Count || rooms[other].RoomType != RoomType.Office)
                    continue;
                walls[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, true);
                return;
            }
        }

        /// <summary>Two doors: the lobby's front door and one rear office exit. The template allows 2-5.</summary>
        private static HashSet<int> PickTowerDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            var entryX = FindLargeEntryCellX(plan, groundWidth / 2);
            entryX = Mathf.Clamp(entryX, 0, Mathf.Max(0, groundWidth - 1));
            doors.Add(entryX);

            var rearX = Mathf.Max(0, groundWidth - 1);
            doors.Add(groundWidth + rearX);
            settings.GroundDoorCount = doors.Count;
            return doors;
        }
    }
}
#endif
