#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     The reference doors, the 9 Training floor|Circulation open edges and the three arches,
        ///     with no random draws.
        /// </summary>
        private static List<PlannedInteriorWallSegment> PlanGymInteriorWalls(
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
                        out var a, out var b) && GymDoors.Contains(GymEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !GymOpenEdges.Contains(GymEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            AddGymArch(archSpans, rooms, "Training floor", "Circulation",
                5f * CellSize, 2f * CellSize + CellSize * 0.5f, true, 3);
            AddGymArch(archSpans, rooms, "Training floor", "Circulation",
                7f * CellSize + CellSize * 0.5f, 3f * CellSize, false, 5);
            AddGymArch(archSpans, rooms, "Training floor", "Circulation",
                4f * CellSize + CellSize * 0.5f, 2f * CellSize, false, 1);
            return planned;
        }

        private static void AddGymArch(List<ArchSpan> archSpans, List<RoomRegion> rooms,
            string roomA, string roomB, float x, float z, bool alongX, int tiles)
        {
            var a = GymRoomIndex(rooms, roomA);
            var b = GymRoomIndex(rooms, roomB);
            if (a < 0 || b < 0)
                return;
            archSpans.Add(new ArchSpan(
                new Vector3(x, 0f, z),
                alongX ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f),
                alongX ? Vector3.forward : Vector3.right,
                tiles, a, b, archSpans.Count));
        }

        private static int GymRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        private static (int ax, int az, int bx, int bz) GymEdge((int x, int z) a, (int x, int z) b) =>
            a.x < b.x || (a.x == b.x && a.z < b.z)
                ? (a.x, a.z, b.x, b.z)
                : (b.x, b.z, a.x, a.z);

        private static readonly HashSet<(int ax, int az, int bx, int bz)> GymDoors = new()
        {
            (7, 0, 7, 1),
            (8, 0, 8, 1),
            (5, 1, 5, 2),
            (6, 1, 6, 2),
            (9, 1, 9, 2),
            (10, 2, 11, 2),
            (12, 1, 12, 2),
            (13, 1, 13, 2),
            (14, 1, 14, 2),
            (13, 2, 13, 3),
            (15, 2, 15, 3),
            (12, 4, 13, 4),
            (12, 6, 13, 6),
            (12, 9, 13, 9),
            (8, 6, 9, 6),
            (8, 7, 8, 8),
            (11, 10, 12, 10)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> GymOpenEdges = new()
        {
            (4, 2, 5, 2),
            (5, 2, 5, 3),
            (6, 2, 6, 3),
            (7, 2, 7, 3),
            (7, 3, 8, 3),
            (7, 4, 8, 4),
            (7, 5, 8, 5),
            (7, 6, 8, 6),
            (7, 7, 8, 7)
        };
    }
}
#endif
