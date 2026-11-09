#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private readonly struct SupermarketRoomSpec
        {
            internal readonly string Name;
            internal readonly RoomType Type;
            internal readonly (int x0, int z0, int x1, int z1)[] Spans;

            internal SupermarketRoomSpec(string name, RoomType type,
                params (int x0, int z0, int x1, int z1)[] spans)
            {
                Name = name;
                Type = type;
                Spans = spans;
            }
        }

        // The SM1a Rooms table, inclusive spans converted to the exclusive form this planner uses.
        private static readonly SupermarketRoomSpec[] SupermarketRooms =
        {
            new("Staff room", RoomType.StaffRoom, (0, 10, 2, 12)),
            new("Staff WC", RoomType.Bathroom, (2, 10, 3, 12)),
            new("Office", RoomType.Office, (3, 10, 4, 12)),
            new("Cleaning store", RoomType.Utility, (4, 10, 5, 12)),
            new("Cold store", RoomType.ColdRoom, (5, 10, 7, 12)),
            new("Freezer store", RoomType.ColdRoom, (7, 10, 9, 12)),
            new("Stockroom", RoomType.Stockroom, (9, 10, 12, 12)),
            new("Receiving", RoomType.Stockroom, (12, 10, 15, 12)),
            new("Staff / service corridor", RoomType.Hallway, (0, 9, 13, 10), (0, 2, 1, 9)),
            new("Butchery prep", RoomType.CommercialKitchen, (13, 8, 15, 10)),
            new("Deli prep", RoomType.CommercialKitchen, (1, 7, 3, 9)),
            new("Deli", RoomType.CommercialKitchen, (1, 5, 3, 7)),
            new("Bakery prep", RoomType.CommercialKitchen, (1, 4, 3, 5)),
            new("Bakery", RoomType.CommercialKitchen, (1, 2, 3, 4)),
            new("Customer service", RoomType.Reception, (9, 1, 11, 2)),
            new("Public WC", RoomType.Bathroom, (9, 2, 10, 3)),
            new("Accessible WC", RoomType.Bathroom, (10, 2, 11, 3)),
            new("Exit", RoomType.Entry, (11, 0, 12, 2)),
            new("Entrance", RoomType.Entry, (12, 0, 14, 1)),
            new("Sales floor", RoomType.SalesFloor,
                (0, 0, 11, 1), (14, 0, 15, 1), (0, 1, 9, 2),
                (12, 1, 15, 2), (3, 2, 9, 3), (11, 2, 15, 3),
                (3, 3, 15, 8), (3, 8, 13, 9))
        };

        // The SM1a door table, normalised to the low cell first.
        private static readonly HashSet<(int ax, int az, int bx, int bz)> SupermarketDoors = new()
        {
            (1, 9, 1, 10),
            (2, 9, 2, 10),
            (3, 9, 3, 10),
            (4, 9, 4, 10),
            (5, 9, 5, 10),
            (8, 9, 8, 10),
            (10, 9, 10, 10),
            (12, 9, 12, 10),
            (12, 9, 13, 9),
            (1, 8, 1, 9),
            (0, 4, 1, 4),
            (3, 8, 3, 9),
            (9, 8, 9, 9),
            (1, 6, 1, 7),
            (1, 3, 1, 4),
            (9, 1, 9, 2),
            (10, 1, 10, 2),
            (10, 0, 11, 0)
        };

        // The four SM1a counter/desk fronts, two open edges each.
        private static readonly HashSet<(int ax, int az, int bx, int bz)> SupermarketArchEdges = new()
        {
            (2, 5, 3, 5),
            (2, 6, 3, 6),
            (2, 2, 3, 2),
            (2, 3, 3, 3),
            (9, 0, 9, 1),
            (10, 0, 10, 1),
            (12, 0, 12, 1),
            (13, 0, 13, 1)
        };

        private readonly struct SupermarketArchSpec
        {
            internal readonly string RoomA;
            internal readonly string RoomB;
            internal readonly float X;
            internal readonly float Z;
            internal readonly bool AlongX;
            internal readonly int Tiles;

            internal SupermarketArchSpec(string roomA, string roomB, float x, float z, bool alongX, int tiles)
            {
                RoomA = roomA;
                RoomB = roomB;
                X = x;
                Z = z;
                AlongX = alongX;
                Tiles = tiles;
            }
        }

        private static readonly SupermarketArchSpec[] SupermarketArches =
        {
            new("Deli", "Sales floor", 7.5f, 15f, false, 2),
            new("Bakery", "Sales floor", 7.5f, 6f, false, 2),
            new("Customer service", "Sales floor", 27f, 1.5f, true, 2),
            new("Entrance", "Sales floor", 36f, 1.5f, true, 2)
        };

        private static readonly int[] SupermarketExteriorDoors = { 11, 12, 13, 16, 39, 52 };

        private static readonly string[] SupermarketReachRoomNames =
        {
            "Staff room", "Staff / service corridor", "Exit", "Entrance", "Receiving"
        };

        private readonly struct SupermarketFixtureSpec
        {
            internal readonly string Kind;
            internal readonly int X;
            internal readonly int Z;
            internal readonly int W;
            internal readonly int H;
            internal readonly float Yaw;
            internal readonly float Depth;

            internal SupermarketFixtureSpec(string kind, int x, int z, int w, int h, float yaw, float depth)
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

        private static readonly SupermarketFixtureSpec[] SupermarketFixtureCells =
        {
            new("Shelf3m_URP Variant", 4, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 5, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 6, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 7, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 8, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 9, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 10, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 11, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 12, 4, 1, 3, 90f, 0.4f),
            new("Shelf3m_URP Variant", 13, 4, 1, 3, 90f, 0.4f),
            new("Refrigerator_093x093x185_White", 4, 8, 2, 1, 180f, 0.3f),
            new("Refrigerator_093x098x185_White", 6, 8, 3, 1, 180f, 0.3f),
            new("Refrigerator_093x093x185_White", 10, 8, 3, 1, 180f, 0.3f),
            new("SM_Desk", 0, 1, 1, 1, 90f, 0.35f),
            new("SM_Desk", 1, 1, 1, 1, 90f, 0.35f),
            new("SM_Desk", 2, 1, 1, 1, 90f, 0.35f),
            new("SM_Desk", 3, 1, 1, 1, 90f, 0.35f),
            new("SM_Desk", 4, 1, 1, 1, 90f, 0.35f),
            new("SM_Desk", 5, 1, 1, 1, 90f, 0.35f),
            new("SM_Kiosk Variant Variant", 6, 1, 1, 1, 90f, 0.4f),
            new("SM_Kiosk Variant Variant", 7, 1, 1, 1, 90f, 0.4f),
            new("SM_Kiosk Variant Variant", 8, 1, 1, 1, 90f, 0.4f),
            new("Table20", 12, 2, 2, 1, 0f, 0.5f),
            new("Shelf1m_URP Variant", 14, 0, 1, 2, 270f, 0.3f),
            new("CabinetBase_E01_042x060x092_White", 3, 2, 1, 2, 90f, 0.35f),
            new("CabinetBase_E01_042x060x092_White", 3, 5, 1, 2, 90f, 0.35f)
        };
    }
}
#endif
