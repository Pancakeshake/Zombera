#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static readonly HashSet<(int ax, int az, int bx, int bz)> MallDoors = BuildMallDoors();
        private static readonly HashSet<(int ax, int az, int bx, int bz)> MallArches = BuildMallArches();

        private static readonly (int ax, int az, int bx, int bz)[] MallExterior =
        {
            (21, 0, 21, -1), (22, 0, 22, -1),
            (0, 15, -1, 15), (0, 16, -1, 16),
            (43, 15, 44, 15), (43, 16, 44, 16),
            (25, 33, 25, 34), (28, 33, 28, 34),
            (14, 33, 14, 34),
            (0, 1, -1, 1), (43, 1, 44, 1)
        };

        private static readonly (int x, int z)[] MallVehicleCells = { (25, 33), (28, 33) };

        private static HashSet<(int ax, int az, int bx, int bz)> BuildMallDoors()
        {
            var d = new HashSet<(int ax, int az, int bx, int bz)>();
            void D((int ix, int iz) a, (int ix, int iz) b) => d.Add(MallEdge(a, b));

            D((4, 23), (4, 22));
            D((9, 23), (9, 22));
            D((3, 30), (3, 31));
            D((2, 32), (2, 33));
            D((34, 23), (34, 22));
            D((39, 23), (39, 22));
            D((40, 30), (40, 31));
            D((41, 32), (41, 33));
            D((4, 8), (4, 9));
            D((10, 8), (10, 9));
            D((3, 2), (4, 2));
            D((2, 1), (2, 0));

            foreach (var x in new[] { 13, 15, 27, 29 })
            {
                var fx = x == 15 ? x + 1 : x;
                D((fx, 23), (fx, 22));
                D((x, 29), (x, 30));
                D((x, 32), (x, 33));
            }

            D((20, 23), (20, 22));
            D((23, 23), (23, 22));
            D((18, 25), (19, 25));
            D((19, 27), (19, 26));
            D((21, 27), (21, 26));
            D((25, 27), (25, 26));

            foreach (var z in new[] { 20, 18, 16 })
            {
                D((10, z), (9, z));
                D((13, z), (14, z));
                D((15, z), (16, z));
                D((33, z), (34, z));
                D((30, z), (29, z));
                D((28, z), (27, z));
            }

            foreach (var x in new[] { 3, 8, 13, 29, 34, 40 })
            {
                D((x, 11), (x, 10));
                D((x, 12), (x, 13));
                D((x, 13), (x, 14));
            }

            D((17, 8), (17, 9));
            D((16, 7), (15, 7));
            D((15, 7), (14, 7));
            D((18, 3), (19, 3));
            D((16, 3), (15, 3));
            D((15, 3), (14, 3));
            D((26, 8), (26, 9));
            D((27, 7), (28, 7));
            D((28, 7), (29, 7));
            D((25, 3), (24, 3));
            D((27, 3), (28, 3));
            D((28, 3), (29, 3));

            foreach (var a in new[] { 31, 36, 41 })
            {
                D((a, 7), (a, 6));
                D((a, 8), (a, 7));
                D((a, 3), (a, 4));
                D((a, 2), (a, 3));
                D((a, 2), (a, 1));
            }

            foreach (var x in new[] { 31, 33, 36, 38, 41 })
                D((x, 0), (x, 1));

            D((5, 20), (6, 20));
            D((1, 17), (1, 16));
            D((4, 17), (4, 16));
            D((38, 20), (37, 20));
            D((39, 17), (39, 16));
            D((42, 17), (42, 16));
            return d;
        }

        private static HashSet<(int ax, int az, int bx, int bz)> BuildMallArches()
        {
            var a = new HashSet<(int ax, int az, int bx, int bz)>();
            void A((int ix, int iz) from, (int ix, int iz) to) => a.Add(MallEdge(from, to));

            foreach (var z in new[] { 15, 16 })
            {
                A((5, z), (6, z));
                A((37, z), (38, z));
            }

            for (var x = 6; x < 10; x++)
                A((x, 20), (x, 21));
            for (var x = 34; x < 38; x++)
                A((x, 20), (x, 21));
            for (var x = 17; x < 27; x++)
            {
                A((x, 21), (x, 20));
                A((x, 11), (x, 10));
            }

            for (var x = 19; x < 25; x++)
            {
                A((x, 9), (x, 8));
                A((x, 2), (x, 1));
            }

            foreach (var x in new[] { 33, 34, 38, 39 })
                A((x, 8), (x, 9));
            return a;
        }
    }
}
#endif
