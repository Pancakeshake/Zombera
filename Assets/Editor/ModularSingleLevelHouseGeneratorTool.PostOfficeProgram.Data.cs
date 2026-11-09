#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private readonly struct PostOfficeRoomSpec
        {
            internal readonly string Name;
            internal readonly RoomType Type;
            internal readonly (int x0, int z0, int x1, int z1)[] Spans;

            internal PostOfficeRoomSpec(string name, RoomType type,
                params (int x0, int z0, int x1, int z1)[] spans)
            {
                Name = name;
                Type = type;
                Spans = spans;
            }
        }

        private static readonly PostOfficeRoomSpec[] PostOfficeRooms =
        {
            new("Customer lobby", RoomType.Waiting, (0, 0, 8, 2), (2, 2, 8, 3)),
            new("Vestibule", RoomType.Entry, (8, 0, 10, 1)),
            new("Service counters", RoomType.Reception, (2, 3, 8, 4)),
            new("Parcel collection", RoomType.Reception, (0, 2, 2, 4)),
            new("Passage", RoomType.Hallway, (8, 1, 9, 4)),
            new("Accessible WC", RoomType.Bathroom, (9, 1, 10, 3)),
            new("PO box lobby", RoomType.Waiting, (10, 0, 13, 3)),
            new("Staff circulation", RoomType.Hallway, (2, 4, 11, 5), (9, 3, 11, 4)),
            new("Staff corridor", RoomType.Hallway, (11, 3, 12, 10), (12, 3, 13, 4)),
            new("IT / services", RoomType.Utility, (12, 4, 13, 5)),
            new("Cleaning", RoomType.Utility, (12, 5, 13, 6)),
            new("Staff WC", RoomType.Bathroom, (12, 6, 13, 7)),
            new("Lockers", RoomType.LockerRoom, (12, 7, 13, 8)),
            new("Staff room", RoomType.StaffRoom, (12, 8, 13, 9)),
            new("Office", RoomType.Office, (12, 9, 13, 10)),
            new("Parcel hold", RoomType.Storage, (0, 4, 2, 7)),
            new("Packaging / supplies", RoomType.Storage, (2, 5, 4, 7)),
            new("Receiving", RoomType.Stockroom, (0, 7, 3, 10), (3, 7, 4, 8)),
            new("Returns", RoomType.Stockroom, (3, 8, 4, 10)),
            new("Sorting hall", RoomType.ProductionHall, (4, 5, 9, 10)),
            new("Route preparation", RoomType.ProductionHall, (9, 5, 11, 8)),
            new("Dispatch staging", RoomType.Stockroom, (9, 8, 11, 10))
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> PostOfficeDoors = new()
        {
            (7, 0, 8, 0),
            (7, 1, 8, 1),
            (8, 2, 9, 2),
            (8, 3, 8, 4),
            (3, 3, 3, 4),
            (6, 3, 6, 4),
            (1, 3, 1, 4),
            (1, 4, 2, 4),
            (2, 4, 2, 5),
            (5, 4, 5, 5),
            (7, 4, 7, 5),
            (9, 4, 9, 5),
            (8, 6, 9, 6),
            (8, 8, 9, 8),
            (10, 7, 10, 8),
            (3, 7, 4, 7),
            (3, 7, 3, 8),
            (1, 6, 1, 7),
            (10, 4, 11, 4),
            (11, 4, 12, 4),
            (11, 5, 12, 5),
            (11, 6, 12, 6),
            (11, 7, 12, 7),
            (11, 8, 12, 8),
            (11, 9, 12, 9)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> PostOfficeOpenEdges = new()
        {
            (2, 2, 2, 3),
            (3, 2, 3, 3),
            (4, 2, 4, 3),
            (5, 2, 5, 3),
            (6, 2, 6, 3),
            (7, 2, 7, 3),
            (0, 1, 0, 2),
            (1, 1, 1, 2)
        };

        private readonly struct PostOfficeFixtureSpec
        {
            internal readonly string Kind;
            internal readonly int X;
            internal readonly int Z;
            internal readonly int W;
            internal readonly int H;
            internal readonly float Yaw;
            internal readonly float Depth;

            internal PostOfficeFixtureSpec(string kind, int x, int z, int w, int h, float yaw,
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

        // Cell-safe placements. A one-cell staff room is itself a door cell, so its furniture is
        // drawn and rule-checked from the lab legend rather than placed here.
        private static readonly PostOfficeFixtureSpec[] PostOfficeFixtureCells =
        {
            new("Counter", 2, 2, 1, 1, 180f),
            new("Counter", 4, 2, 1, 1, 180f),
            new("Counter", 5, 2, 1, 1, 180f),
            new("Counter", 7, 2, 1, 1, 180f),
            new("Chair", 2, 3, 1, 1, 0f),
            new("Chair", 4, 3, 1, 1, 0f),
            new("Chair", 5, 3, 1, 1, 0f),
            new("Chair", 7, 3, 1, 1, 0f),
            new("Counter", 1, 2, 1, 1, 180f),
            new("Shelving", 0, 3, 1, 1, 90f),
            new("QueueBarrier", 3, 2, 4, 1, 0f),
            new("Table", 1, 0, 1, 1, 180f),
            new("Table", 5, 0, 1, 1, 180f),
            new("SuppliesRack", 7, 2, 1, 1, 270f),
            new("PoBoxWall", 10, 1, 1, 1, 90f, 0.35f),
            new("PoBoxWall", 12, 1, 1, 1, 270f, 0.35f),
            new("Shelving", 4, 9, 1, 1, 180f),
            new("Shelving", 6, 9, 1, 1, 180f),
            new("Table", 4, 8, 1, 1, 180f),
            new("Table", 6, 8, 1, 1, 180f),
            new("RollCage", 7, 8, 1, 1, 180f),
            new("RollCage", 7, 9, 1, 1, 180f),
            new("RollCage", 8, 9, 1, 1, 180f),
            new("SortingFrame", 4, 5, 1, 1, 0f),
            new("SortingFrame", 6, 5, 1, 1, 0f),
            new("SortingFrame", 4, 6, 1, 1, 0f),
            new("SortingFrame", 6, 6, 1, 1, 0f),
            new("SortingFrame", 5, 7, 1, 1, 0f),
            new("SortingFrame", 6, 7, 1, 1, 0f),
            new("PigeonholeFrame", 10, 5, 1, 1, 0f),
            new("PigeonholeFrame", 10, 6, 1, 1, 0f),
            new("PigeonholeFrame", 9, 7, 1, 1, 0f),
            new("Pallet", 0, 7, 1, 1, 0f),
            new("Pallet", 2, 7, 1, 1, 0f),
            new("RollCage", 0, 8, 1, 1, 0f),
            new("RollCage", 1, 8, 1, 1, 0f),
            new("RollCage", 2, 8, 1, 1, 0f),
            new("RollCage", 0, 9, 1, 1, 0f),
            new("Shelving", 3, 9, 1, 1, 270f),
            new("Rack", 0, 5, 1, 1, 90f),
            new("Rack", 1, 5, 1, 1, 270f),
            new("Shelving", 2, 6, 1, 1, 90f),
            new("Table", 3, 6, 1, 1, 180f)
        };
    }
}
#endif
