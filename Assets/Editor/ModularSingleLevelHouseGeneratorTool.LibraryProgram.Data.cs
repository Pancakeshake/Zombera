#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private readonly struct LibraryRoomSpec
        {
            internal readonly string Name;
            internal readonly RoomType Type;
            internal readonly (int x0, int z0, int x1, int z1)[] Spans;

            internal LibraryRoomSpec(string name, RoomType type,
                params (int x0, int z0, int x1, int z1)[] spans)
            {
                Name = name;
                Type = type;
                Spans = spans;
            }
        }

        private readonly struct LibraryFixtureSpec
        {
            internal readonly int X;
            internal readonly int Z;
            internal readonly int W;
            internal readonly int H;
            internal readonly string Kind;
            internal readonly float Yaw;
            internal readonly float Depth;

            internal LibraryFixtureSpec(int x, int z, int w, int h, string kind, float yaw, float depth)
            {
                X = x;
                Z = z;
                W = w;
                H = h;
                Kind = kind;
                Yaw = yaw;
                Depth = depth;
            }
        }

        /// <summary>The 29 rooms in brief order; four rooms carry two spans but one region.</summary>
        private static readonly LibraryRoomSpec[] LibraryRoomSpecs =
        {
            new("Arrival lobby", RoomType.Waiting, (5, 1, 10, 3), (5, 0, 6, 1), (8, 0, 10, 1)),
            new("Vestibule", RoomType.Entry, (6, 0, 8, 1)),
            new("Reception / loans", RoomType.Reception, (5, 3, 8, 4)),
            new("Self-service", RoomType.Waiting, (8, 3, 10, 5)),
            new("Staff workspace", RoomType.Office, (5, 4, 8, 5)),
            new("Stack hall", RoomType.Library, (4, 4, 5, 9), (5, 5, 11, 9)),
            new("Local history", RoomType.Library, (4, 9, 6, 11)),
            new("Quiet reading", RoomType.Library, (6, 9, 11, 11)),
            new("Study room 1", RoomType.Briefing, (11, 10, 13, 11)),
            new("Study room 2", RoomType.Briefing, (11, 9, 13, 10)),
            new("Computer area", RoomType.Office, (11, 5, 13, 9)),
            new("Public corridor", RoomType.Hallway, (10, 2, 11, 5)),
            new("Family room", RoomType.Bathroom, (11, 4, 13, 5)),
            new("Accessible WC", RoomType.Bathroom, (11, 3, 13, 4)),
            new("WC", RoomType.Bathroom, (11, 2, 13, 3)),
            new("Community room", RoomType.Briefing, (10, 0, 13, 2), (13, 1, 14, 2)),
            new("Community store", RoomType.Storage, (13, 0, 14, 1)),
            new("Children's library", RoomType.Library, (0, 1, 5, 4), (3, 0, 5, 1)),
            new("Story room", RoomType.Lounge, (0, 0, 3, 1)),
            new("Teen area", RoomType.Lounge, (0, 4, 4, 6)),
            new("Staff corridor", RoomType.Hallway, (0, 6, 4, 7)),
            new("Staff passage", RoomType.Hallway, (1, 7, 2, 9)),
            new("Staff WC", RoomType.Bathroom, (0, 7, 1, 8)),
            new("IT / services", RoomType.Storage, (2, 7, 3, 8)),
            new("Cleaning", RoomType.Storage, (3, 7, 4, 8)),
            new("Office", RoomType.Office, (0, 8, 1, 9)),
            new("Staff room", RoomType.StaffRoom, (2, 8, 4, 9)),
            new("Workroom", RoomType.Workshop, (0, 9, 3, 11)),
            new("Book store", RoomType.Stockroom, (3, 9, 4, 11))
        };

        private static readonly (int ax, int az, int bx, int bz)[] LibraryDoorEdges =
        {
            (6, 0, 6, 1), (7, 0, 7, 1), (4, 1, 5, 1), (2, 0, 2, 1), (4, 3, 4, 4),
            (3, 5, 4, 5), (4, 4, 5, 4), (6, 4, 6, 3), (9, 2, 10, 2), (10, 4, 10, 5),
            (10, 2, 11, 2), (10, 3, 11, 3), (10, 4, 11, 4), (10, 1, 10, 2), (13, 0, 13, 1),
            (5, 8, 5, 9), (7, 8, 7, 9), (9, 8, 9, 9), (10, 10, 11, 10), (10, 9, 11, 9),
            (3, 6, 4, 6), (1, 6, 1, 7), (0, 6, 0, 7), (2, 6, 2, 7), (3, 6, 3, 7),
            (0, 8, 1, 8), (1, 8, 2, 8), (1, 8, 1, 9), (2, 10, 3, 10)
        };

        private static readonly (int ax, int az, int bx, int bz)[] LibraryOpenEdgeList =
        {
            (8, 2, 8, 3), (9, 2, 9, 3), (8, 4, 8, 5), (9, 4, 9, 5),
            (10, 5, 11, 5), (10, 6, 11, 6), (10, 7, 11, 7), (10, 8, 11, 8),
            (5, 2, 5, 3), (6, 2, 6, 3), (7, 2, 7, 3)
        };

        private static readonly int[] LibraryDoorIndices = { 6, 7, 16 };

        private static readonly (int x, int z)[] LibraryFrontWindowCells =
        {
            (1, 0), (2, 0), (4, 0), (5, 0), (8, 0), (9, 0), (10, 0), (11, 0), (12, 0)
        };

        private static readonly (int x, int z)[] LibraryWestWindowCells =
        {
            (0, 1), (0, 2), (0, 3), (0, 4), (0, 5), (0, 6), (0, 8)
        };

        private static readonly (int x, int z)[] LibraryBackWindowCells =
        {
            (3, 10), (6, 10), (7, 10), (8, 10), (9, 10), (10, 10)
        };

        private static readonly (int x, int z, int ox, int oz)[] LibraryCutWindowCells =
        {
            (12, 10, 13, 10), (12, 9, 13, 9), (12, 5, 13, 5),
            (12, 7, 13, 7), (12, 8, 13, 8), (13, 1, 14, 1)
        };

        private static readonly (int x, int z, int ox, int oz)[] LibraryCutDoorCells =
        {
            (12, 6, 13, 6)
        };

        /// <summary>The 35 fixtures in brief order; the label the lab draws is not part of the plan.</summary>
        private static readonly LibraryFixtureSpec[] LibraryFixtureSpecs =
        {
            new(5, 6, 1, 2, "Shelving", 90f, 0.5f),
            new(6, 6, 1, 2, "Shelving", 270f, 0.5f),
            new(7, 6, 1, 2, "Shelving", 90f, 0.5f),
            new(8, 6, 1, 2, "Shelving", 270f, 0.5f),
            new(9, 6, 1, 2, "Shelving", 90f, 0.5f),
            new(6, 5, 1, 1, "ReadingTable", 270f, 0.6f),
            new(7, 5, 1, 1, "ReadingTable", 90f, 0.6f),
            new(5, 2, 3, 1, "Counter", 180f, 0.5f),
            new(5, 0, 1, 1, "BookDisplay", 90f, 0.5f),
            new(9, 0, 1, 1, "Seats", 270f, 0.5f),
            new(9, 1, 1, 1, "Seats", 270f, 0.5f),
            new(9, 3, 1, 1, "Kiosk", 270f, 0.4f),
            new(9, 4, 1, 1, "ReturnsChute", 270f, 0.4f),
            new(7, 4, 1, 1, "Desk", 180f, 0.5f),
            new(11, 8, 2, 1, "ComputerDesk", 180f, 0.5f),
            new(11, 7, 2, 1, "ComputerDesk", 0f, 0.5f),
            new(11, 5, 1, 1, "Printer", 0f, 0.4f),
            new(6, 9, 1, 1, "Armchair", 90f, 0.5f),
            new(7, 10, 1, 1, "ReadingTable", 180f, 0.5f),
            new(9, 10, 1, 1, "ReadingTable", 180f, 0.5f),
            new(4, 9, 1, 2, "Shelving", 90f, 0.5f),
            new(12, 10, 1, 1, "Table", 270f, 0.6f),
            new(12, 9, 1, 1, "Table", 270f, 0.6f),
            new(0, 4, 1, 2, "Shelving", 90f, 0.5f),
            new(2, 5, 1, 1, "Table", 180f, 0.5f),
            new(1, 3, 3, 1, "Shelving", 180f, 0.5f),
            new(1, 2, 2, 1, "Rug", 180f, 1f),
            new(4, 0, 1, 1, "Armchair", 270f, 0.5f),
            new(0, 0, 1, 1, "Beanbag", 90f, 0.5f),
            new(12, 0, 1, 1, "Screen", 270f, 0.3f),
            new(11, 0, 1, 1, "Table", 270f, 0.5f),
            new(11, 1, 1, 1, "Table", 270f, 0.5f),
            new(0, 9, 1, 2, "Workbench", 90f, 0.5f),
            new(3, 9, 1, 1, "Shelving", 270f, 0.5f),
            new(3, 8, 1, 1, "Table", 270f, 0.6f)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> LibraryDoorSet =
            BuildLibraryEdges(LibraryDoorEdges);
        private static readonly HashSet<(int ax, int az, int bx, int bz)> LibraryOpenEdge =
            BuildLibraryEdges(LibraryOpenEdgeList);
        private static readonly HashSet<(int x, int z, int ox, int oz)> LibraryWindowEdges =
            BuildLibraryWindows();
    }
}
#endif
