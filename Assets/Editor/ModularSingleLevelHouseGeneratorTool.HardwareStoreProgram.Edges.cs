#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly int[] HardwareStoreExteriorDoorSegments = { 1, 2, 17, 18, 27, 28, 35 };

        private static readonly (int X, int Z, int W, int H)[] HardwareStoreCutoutRects =
        {
            (0, 14, 2, 3),
            (20, 14, 4, 3),
            (19, 0, 5, 2)
        };

        private static readonly (int ax, int az, int bx, int bz)[] HardwareStoreCutDoorEdges =
        {
            (0, 13, 0, 14),
            (1, 13, 1, 14),
            (19, 14, 20, 14),
            (23, 13, 23, 14)
        };

        private static readonly (int ax, int az, int bx, int bz)[] HardwareStoreVehicleCutDoorEdges =
        {
            (0, 13, 0, 14),
            (1, 13, 1, 14),
            (23, 13, 23, 14)
        };

        private static readonly (int ownedIx, int ownedIz, int outIx, int outIz)[] HardwareStoreOpenEdgePairs =
        {
            (0, 0, 0, -1), (3, 0, 3, -1), (4, 0, 4, -1),
            (0, 0, -1, 0), (0, 1, -1, 1), (0, 2, -1, 2), (0, 3, -1, 3), (0, 4, -1, 4),
            (0, 5, -1, 5), (0, 6, -1, 6), (0, 7, -1, 7), (0, 8, -1, 8), (0, 9, -1, 9),
            (0, 10, -1, 10), (0, 11, -1, 11), (0, 12, -1, 12), (0, 13, -1, 13),
            (23, 2, 24, 2), (23, 3, 24, 3), (23, 4, 24, 4), (23, 5, 24, 5), (23, 6, 24, 6),
            (23, 7, 24, 7), (23, 8, 24, 8), (23, 9, 24, 9), (23, 10, 24, 10), (23, 11, 24, 11),
            (23, 12, 24, 12), (23, 13, 24, 13),
            (20, 13, 20, 14), (21, 13, 21, 14), (22, 13, 22, 14),
            (19, 2, 19, 1), (20, 2, 20, 1), (21, 2, 21, 1), (22, 2, 22, 1), (23, 2, 23, 1)
        };

        private static List<RectInt> HardwareStoreCutouts()
        {
            var rects = new List<RectInt>(HardwareStoreCutoutRects.Length);
            foreach (var (x, z, w, h) in HardwareStoreCutoutRects)
                rects.Add(new RectInt(x, z, w, h));
            return rects;
        }

        private static List<(Vector2Int owned, Vector2Int cut)> HardwareStoreCutoutDoors()
        {
            var doors = new List<(Vector2Int owned, Vector2Int cut)>(HardwareStoreCutDoorEdges.Length);
            foreach (var (ax, az, bx, bz) in HardwareStoreCutDoorEdges)
                doors.Add((new Vector2Int(ax, az), new Vector2Int(bx, bz)));
            return doors;
        }

        private static List<(Vector2Int owned, Vector2Int outside)> HardwareStoreVehicleDoorEdges(int level)
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>();
            if (level != 0)
                return edges;

            foreach (var index in HardwareStoreExteriorDoorSegments)
                if (index == 1 || index == 2 || index == 27 || index == 28)
                    edges.Add(VehicleDoorEdge(index, 24, 17));
            foreach (var (ax, az, bx, bz) in HardwareStoreVehicleCutDoorEdges)
                edges.Add((new Vector2Int(ax, az), new Vector2Int(bx, bz)));
            return edges;
        }

        private static List<(Vector2Int owned, Vector2Int outside)> HardwareStoreOpenEdges()
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>(HardwareStoreOpenEdgePairs.Length);
            foreach (var (ownedIx, ownedIz, outIx, outIz) in HardwareStoreOpenEdgePairs)
                edges.Add((new Vector2Int(ownedIx, ownedIz), new Vector2Int(outIx, outIz)));
            return edges;
        }

        private static Dictionary<int, string> HardwareStoreLootTags(List<RoomRegion> rooms)
        {
            var tags = new Dictionary<int, string>();
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == "Covered materials yard" || rooms[i].Name == "Receiving" ||
                    rooms[i].Name == "Stockroom" || rooms[i].Name == "Order pickup" ||
                    rooms[i].Name == "Order pickup / dispatch")
                    tags[i] = "crafting";
            return tags;
        }
    }
}
#endif
