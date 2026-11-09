#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     The reference doors, the bar and host arches and the two pass seams, with no random draws.
        ///     Replaces the random doorway pass only for the restaurant program.
        /// </summary>
        private static List<PlannedInteriorWallSegment> PlanRestaurantInteriorWalls(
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
                        out var a, out var b) && RestaurantDoors.Contains(RestaurantEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !RestaurantOpenEdges.Contains(RestaurantEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            AddRestaurantArch(archSpans, rooms, "Bar", "Main dining",
                7.5f * CellSize, 2f * CellSize, false, 3);
            AddRestaurantArch(archSpans, rooms, "Host / waiting", "Main dining",
                4f * CellSize, 1.5f * CellSize, true, 3);
            AddRestaurantArch(archSpans, rooms, "Kitchen", "Main dining",
                5f * CellSize, 7.5f * CellSize, true, 2);
            return planned;
        }

        private static void AddRestaurantArch(List<ArchSpan> archSpans, List<RoomRegion> rooms,
            string roomA, string roomB, float x, float z, bool alongX, int tiles)
        {
            var a = RestaurantRoomIndex(rooms, roomA);
            var b = RestaurantRoomIndex(rooms, roomB);
            if (a < 0 || b < 0)
                return;
            archSpans.Add(new ArchSpan(
                new Vector3(x, 0f, z),
                alongX ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f),
                alongX ? Vector3.forward : Vector3.right,
                tiles, a, b, archSpans.Count));
        }

        private static int RestaurantRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        private static (int ax, int az, int bx, int bz) RestaurantEdge((int x, int z) a, (int x, int z) b) =>
            a.x < b.x || (a.x == b.x && a.z < b.z)
                ? (a.x, a.z, b.x, b.z)
                : (b.x, b.z, a.x, a.z);

        private static readonly HashSet<(int ax, int az, int bx, int bz)> RestaurantDoors = new()
        {
            (1, 11, 2, 11),
            (1, 10, 2, 10),
            (3, 10, 3, 11),
            (1, 9, 2, 9),
            (1, 8, 2, 8),
            (3, 9, 4, 9),
            (8, 10, 9, 10),
            (8, 9, 8, 10),
            (9, 9, 9, 10),
            (9, 11, 10, 11),
            (10, 9, 10, 10),
            (12, 9, 12, 10),
            (10, 8, 10, 9),
            (12, 8, 12, 9),
            (7, 7, 8, 7),
            (3, 6, 3, 7),
            (8, 5, 8, 6),
            (9, 5, 9, 6),
            (7, 5, 8, 5),
            (3, 2, 4, 2),
            (5, 0, 5, 1)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> RestaurantOpenEdges = new()
        {
            (7, 2, 8, 2),
            (7, 3, 8, 3),
            (7, 4, 8, 4),
            (4, 1, 4, 2),
            (5, 1, 5, 2),
            (6, 1, 6, 2),
            (5, 7, 5, 8),
            (6, 7, 6, 8)
        };
    }
}
#endif
