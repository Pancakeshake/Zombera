#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private readonly struct BankRoomSpec
        {
            internal readonly string Name;
            internal readonly RoomType Type;
            internal readonly (int x0, int z0, int x1, int z1)[] Spans;

            internal BankRoomSpec(string name, RoomType type,
                params (int x0, int z0, int x1, int z1)[] spans)
            {
                Name = name;
                Type = type;
                Spans = spans;
            }
        }

        /// <summary>The 21 rooms in brief order; two L-shaped rooms carry two spans but one region.</summary>
        private static readonly BankRoomSpec[] BankRoomSpecs =
        {
            new("Banking hall", RoomType.Waiting, (4, 1, 12, 6), (3, 1, 4, 7)),
            new("Vestibule", RoomType.Entry, (7, 0, 9, 1)),
            new("ATMs", RoomType.Entry, (9, 0, 11, 1)),
            new("Teller counters", RoomType.Reception, (4, 6, 12, 8)),
            new("Consultation 1", RoomType.Office, (0, 6, 3, 8)),
            new("Consultation 2", RoomType.Office, (0, 4, 3, 6)),
            new("Consultation 3", RoomType.Office, (0, 1, 3, 4)),
            new("Customer service", RoomType.Office, (12, 5, 14, 7)),
            new("Public WC", RoomType.Bathroom, (14, 5, 16, 7)),
            new("Business banking", RoomType.Briefing, (12, 1, 16, 5)),
            new("Staff passage", RoomType.Hallway, (3, 7, 4, 8)),
            new("Staff corridor", RoomType.Hallway, (0, 8, 16, 9), (12, 7, 14, 8)),
            new("Branch manager", RoomType.Office, (0, 9, 2, 12)),
            new("Open office", RoomType.Office, (2, 9, 5, 12)),
            new("Meeting room", RoomType.Briefing, (5, 9, 7, 12)),
            new("Records", RoomType.Records, (7, 9, 9, 12)),
            new("Vault", RoomType.Vault, (9, 9, 12, 12)),
            new("Staff room", RoomType.StaffRoom, (12, 9, 14, 12)),
            new("Staff WC", RoomType.Bathroom, (14, 10, 16, 12)),
            new("IT / services", RoomType.Utility, (14, 9, 16, 10)),
            new("Cleaning", RoomType.Utility, (14, 7, 16, 8))
        };

        private static readonly (int ax, int az, int bx, int bz)[] BankDoorEdges =
        {
            (7, 0, 7, 1), (8, 0, 8, 1),
            (2, 6, 3, 6), (2, 4, 3, 4), (2, 2, 3, 2),
            (11, 5, 12, 5), (11, 4, 12, 4), (13, 6, 14, 6),
            (3, 7, 3, 8), (3, 7, 4, 7), (11, 7, 12, 7),
            (14, 7, 14, 8), (15, 8, 15, 9), (13, 10, 14, 10),
            (12, 8, 12, 9), (10, 8, 10, 9), (7, 8, 7, 9),
            (5, 8, 5, 9), (3, 8, 3, 9), (1, 8, 1, 9)
        };

        private static readonly (int ax, int az, int bx, int bz)[] BankOpenEdgeList =
        {
            (4, 5, 4, 6), (5, 5, 5, 6), (6, 5, 6, 6), (7, 5, 7, 6),
            (8, 5, 8, 6), (9, 5, 9, 6), (10, 5, 10, 6), (11, 5, 11, 6)
        };

        private static readonly int[] BankDoorIndices = { 7, 8, 10, 24, 40 };

        private static readonly (int x, int z)[] BankBackWindowCells =
        {
            (3, 11), (6, 11), (12, 11)
        };

        private static readonly (int x, int z)[] BankEastWindowCells =
        {
            (15, 10), (15, 9), (15, 6), (15, 3), (15, 2)
        };

        private static readonly (int x, int z)[] BankWestWindowCells =
        {
            (0, 7), (0, 5), (0, 2)
        };

        private static readonly (int x, int z)[] BankCutWindowCells =
        {
            (0, 1), (2, 1), (4, 1), (5, 1), (12, 1), (14, 1)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> BankDoorSet = BuildBankEdges(BankDoorEdges);
        private static readonly HashSet<(int ax, int az, int bx, int bz)> BankOpenEdge = BuildBankEdges(BankOpenEdgeList);
        private static readonly HashSet<(int x, int z, int ox, int oz)> BankWindowEdges = BuildBankWindows();

        internal readonly struct BankFixtureSpec
        {
            internal readonly string Kind;
            internal readonly int X;
            internal readonly int Z;
            internal readonly int W;
            internal readonly int H;
            internal readonly float Yaw;
            internal readonly float Depth;

            internal BankFixtureSpec(string kind, int x, int z, int w, int h, float yaw,
                float depth = 0.5f)
            {
                Kind = kind;
                X = x;
                Z = z;
                W = w;
                H = h;
                Yaw = yaw;
                Depth = depth;
            }
        }

        // Cell-safe placements. The customer service chair has no cell-safe place beside its desk in the
        // 2x2 room with diagonal doors, so it stays in the lab legend rather than being placed here.
        internal static readonly BankFixtureSpec[] BankFixtureCells =
        {
            new("Counter", 4, 6, 2, 1, 180f, 0.5f),
            new("Counter", 6, 6, 2, 1, 180f, 0.5f),
            new("Counter", 8, 6, 2, 1, 180f, 0.5f),
            new("Counter", 10, 6, 2, 1, 180f, 0.5f),
            new("Chair", 5, 7, 1, 1, 180f),
            new("Chair", 7, 7, 1, 1, 180f),
            new("Chair", 8, 7, 1, 1, 180f),
            new("Chair", 10, 7, 1, 1, 180f),
            new("QueueBarrier", 5, 4, 6, 1, 180f, 0.2f),
            new("Desk", 10, 2, 2, 1, 180f),
            new("Seats", 4, 1, 2, 1, 0f),
            new("Seats", 4, 3, 2, 1, 180f),
            new("Table", 5, 2, 1, 1, 0f),
            new("Chair", 9, 2, 1, 1, 180f),
            new("Desk", 0, 7, 1, 1, 180f),
            new("Chair", 0, 6, 1, 1, 0f),
            new("Desk", 0, 5, 1, 1, 180f),
            new("Chair", 0, 4, 1, 1, 0f),
            new("Desk", 0, 3, 1, 1, 180f),
            new("Chair", 0, 2, 1, 1, 0f),
            new("Desk", 13, 5, 1, 1, 180f),
            new("Table", 13, 2, 2, 1, 0f),
            new("Chair", 13, 3, 1, 1, 180f),
            new("Chair", 14, 3, 1, 1, 180f),
            new("Chair", 13, 1, 1, 1, 0f),
            new("Chair", 14, 1, 1, 1, 0f),
            new("Chair", 12, 2, 1, 1, 90f),
            new("Chair", 15, 2, 1, 1, 270f),
            new("Shelving", 8, 10, 1, 1, 270f),
            new("Table", 6, 10, 1, 2, 0f),
            new("Chair", 5, 10, 1, 1, 90f),
            new("Chair", 5, 11, 1, 1, 270f),
            new("Desk", 0, 10, 1, 1, 180f),
            new("Chair", 0, 11, 1, 1, 180f),
            new("Chair", 1, 11, 1, 1, 0f),
            new("Desk", 2, 9, 1, 1, 180f),
            new("Desk", 2, 10, 1, 1, 180f),
            new("Desk", 3, 10, 1, 1, 180f),
            new("Desk", 4, 10, 1, 1, 180f),
            new("Kitchenette", 13, 11, 1, 1, 270f),
            new("Table", 12, 10, 1, 1, 0f),
            new("Shelving", 9, 11, 3, 1, 180f)
        };
    }
}
#endif
