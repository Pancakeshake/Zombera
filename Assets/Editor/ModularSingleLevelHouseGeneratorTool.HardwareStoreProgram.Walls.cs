#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly HashSet<(int ax, int az, int bx, int bz)> HardwareStoreDoors = new()
        {
            (5, 14, 6, 14),
            (8, 14, 8, 15),
            (11, 14, 11, 15),
            (13, 14, 13, 15),
            (16, 14, 16, 15),
            (18, 14, 18, 15),
            (19, 14, 19, 15),
            (5, 15, 6, 15),
            (10, 15, 11, 15),
            (7, 13, 7, 14),
            (15, 13, 15, 14),
            (4, 1, 5, 1),
            (4, 2, 5, 2),
            (4, 5, 5, 5),
            (5, 1, 5, 2),
            (6, 3, 7, 3),
            (17, 9, 17, 10),
            (17, 2, 17, 3),
            (17, 1, 17, 2),
            (18, 7, 19, 7)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> HardwareStoreOpenEdge = new()
        {
            (15, 10, 16, 10),
            (15, 11, 16, 11),
            (15, 12, 16, 12),
            (17, 8, 17, 9),
            (18, 8, 18, 9)
        };

        private static List<PlannedInteriorWallSegment> PlanHardwareStoreInteriorWalls(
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
                        out var a, out var b) && HardwareStoreDoors.Contains(GasEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !HardwareStoreOpenEdge.Contains(GasEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            var paint = HardwareStoreRoomIndex(rooms, "Paint");
            var sales = HardwareStoreRoomIndex(rooms, "Sales floor");
            if (paint >= 0 && sales >= 0)
                archSpans.Add(new ArchSpan(
                    new Vector3(15f * CellSize + CellSize * 0.5f, 0f, 10f * CellSize),
                    Quaternion.Euler(0f, 90f, 0f), Vector3.right, 3, paint, sales, 0));
            var mixing = HardwareStoreRoomIndex(rooms, "Paint mixing");
            if (mixing >= 0 && sales >= 0)
                archSpans.Add(new ArchSpan(
                    new Vector3(17f * CellSize, 0f, 8f * CellSize + CellSize * 0.5f),
                    Quaternion.identity, Vector3.forward, 2, mixing, sales, 1));

            return planned;
        }

        private static int HardwareStoreRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }
    }
}
#endif
