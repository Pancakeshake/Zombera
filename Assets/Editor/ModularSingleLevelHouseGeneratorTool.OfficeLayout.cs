#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The office programme as plain data so the lab reads the same rooms, doors and fixtures.</summary>
        internal static class OfficeLayout
        {
            internal static readonly OfficeRoomSpec[] GroundRooms =
            {
                new("Flexible offices", RoomType.Office, R(0, 5, 4, 8)),
                new("Office 1", RoomType.Office, R(5, 7, 6, 8)),
                new("Office 2", RoomType.Office, R(5, 5, 6, 6)),
                new("Print / copy", RoomType.Utility, R(7, 5, 7, 8)),
                new("WC", RoomType.Bathroom, R(8, 7, 10, 8)),
                new("Accessible WC", RoomType.Bathroom, R(11, 8, 11, 8)),
                new("WC", RoomType.Bathroom, R(12, 7, 14, 8)),
                new("IT / comms", RoomType.Utility, R(8, 5, 8, 6)),
                new("Cleaning", RoomType.Utility, R(9, 5, 9, 6)),
                new("Lift 1", RoomType.LiftShaft, R(10, 5, 10, 6)),
                new("Lift 2", RoomType.LiftShaft, R(12, 5, 12, 6)),
                new("Building management", RoomType.Utility, R(13, 5, 13, 6)),
                new("Stores", RoomType.Storage, R(14, 5, 14, 6)),
                new("Training", RoomType.Briefing, R(16, 5, 20, 8)),
                new("Staff lounge", RoomType.Lounge, R(21, 5, 23, 8)),
                new("Service corridor", RoomType.Hallway, R(15, 5, 15, 8)),
                new("Vestibule", RoomType.Entry, R(11, 0, 12, 0)),
                new("Reception", RoomType.Reception, R(10, 3, 12, 3)),
                new("Lobby", RoomType.Waiting, R(8, 0, 15, 3)),
                new("Cafe", RoomType.Dining, R(2, 0, 7, 2), R(2, 3, 3, 3)),
                new("Prep / pantry", RoomType.CommercialKitchen, R(4, 3, 7, 3)),
                new("Corridor", RoomType.Hallway, R(2, 4, 21, 4), R(11, 5, 11, 7),
                    R(0, 0, 1, 4), R(22, 0, 23, 4)),
                new("Conference foyer", RoomType.Waiting, R(16, 3, 21, 3)),
                new("Conference 12", RoomType.Briefing, R(16, 0, 19, 2)),
                new("Meeting 6", RoomType.Briefing, R(20, 0, 20, 2)),
                new("Meeting 4", RoomType.Briefing, R(21, 0, 21, 2))
            };

            internal static readonly OfficeRoomSpec[] TypicalRooms =
            {
                new("Private office 1", RoomType.Office, R(0, 7, 3, 8)),
                new("Private office 2", RoomType.Office, R(4, 7, 7, 8)),
                new("Private office 3", RoomType.Office, R(16, 7, 19, 8)),
                new("Private office 4", RoomType.Office, R(20, 7, 23, 8)),
                new("WC", RoomType.Bathroom, R(8, 7, 10, 8)),
                new("Accessible WC", RoomType.Bathroom, R(11, 8, 11, 8)),
                new("WC", RoomType.Bathroom, R(12, 7, 14, 8)),
                new("Print / copy", RoomType.Utility, R(8, 5, 8, 6)),
                new("IT / comms", RoomType.Utility, R(9, 5, 9, 6)),
                new("Lift 1", RoomType.LiftShaft, R(10, 5, 10, 6)),
                new("Lift 2", RoomType.LiftShaft, R(12, 5, 12, 6)),
                new("Cleaning", RoomType.Utility, R(13, 5, 13, 6)),
                new("Stores", RoomType.Storage, R(14, 5, 14, 6)),
                new("Open workspace A", RoomType.Office, R(2, 2, 6, 5)),
                new("Open workspace B", RoomType.Office, R(17, 2, 21, 5), R(16, 4, 16, 5)),
                new("Focus 1", RoomType.Briefing, R(7, 3, 7, 3)),
                new("Focus 2", RoomType.Briefing, R(7, 2, 7, 2)),
                new("Meeting 6 A", RoomType.Briefing, R(8, 2, 9, 3)),
                new("Boardroom", RoomType.Briefing, R(10, 2, 13, 3)),
                new("Meeting 6 B", RoomType.Briefing, R(14, 2, 15, 3)),
                new("Phone booth 1", RoomType.Briefing, R(16, 3, 16, 3)),
                new("Phone booth 2", RoomType.Briefing, R(16, 2, 16, 2)),
                new("Kitchen / dining", RoomType.StaffRoom, R(2, 0, 9, 1)),
                new("Breakout", RoomType.Lounge, R(10, 0, 21, 1)),
                new("Corridor", RoomType.Hallway, R(0, 6, 7, 6), R(0, 5, 1, 5),
                    R(7, 4, 7, 5), R(8, 4, 15, 4), R(11, 5, 11, 7), R(15, 5, 15, 8),
                    R(16, 6, 23, 6), R(22, 5, 23, 5), R(0, 0, 1, 4), R(22, 0, 23, 4))
            };

            internal static readonly OfficeDoorSpec[] GroundDoors =
            {
                new(4, 5, 4, 4), new(5, 7, 4, 7), new(5, 5, 4, 5),
                new(7, 5, 7, 4), new(15, 5, 15, 4), new(14, 6, 15, 6),
                new(16, 5, 16, 4), new(20, 5, 20, 4), new(21, 5, 21, 4),
                new(10, 7, 11, 7), new(11, 8, 11, 7), new(12, 7, 11, 7),
                new(10, 5, 10, 4), new(12, 5, 12, 4),
                new(8, 5, 8, 4), new(9, 5, 9, 4), new(13, 5, 13, 4), new(14, 5, 14, 4),
                new(2, 3, 2, 4), new(7, 1, 8, 1), new(5, 3, 5, 2),
                new(8, 3, 8, 4), new(15, 3, 15, 4),
                new(11, 3, 11, 2), new(11, 0, 11, 1), new(12, 0, 12, 1),
                new(16, 3, 16, 4), new(21, 3, 21, 4),
                new(17, 2, 17, 3), new(20, 2, 20, 3), new(21, 2, 21, 3)
            };

            internal static readonly OfficeDoorSpec[] TypicalDoors =
            {
                new(2, 7, 2, 6), new(5, 7, 5, 6), new(17, 7, 17, 6), new(21, 7, 21, 6),
                new(3, 5, 3, 6), new(19, 5, 19, 6), new(16, 4, 15, 4),
                new(7, 3, 7, 4), new(7, 2, 6, 2),
                new(8, 3, 8, 4), new(11, 3, 11, 4), new(15, 3, 15, 4),
                new(16, 3, 17, 3), new(16, 2, 17, 2),
                new(2, 1, 2, 2), new(18, 1, 18, 2),
                new(10, 7, 11, 7), new(11, 8, 11, 7), new(12, 7, 11, 7),
                new(10, 5, 10, 4), new(12, 5, 12, 4),
                new(8, 5, 8, 4), new(9, 5, 9, 4), new(13, 5, 13, 4), new(14, 5, 14, 4)
            };

            internal static readonly OfficeFixtureSpec[] GroundFixtures =
            {
                new(R(0, 5, 3, 7), "SM_Desk", 0f, 0.45f),
                new(R(6, 8, 6, 8), "SM_Desk", 180f, 0.45f),
                new(R(6, 6, 6, 6), "SM_Desk", 180f, 0.45f),
                new(R(3, 0, 3, 0), "Table20", 0f), new(R(5, 0, 5, 0), "Table20", 0f),
                new(R(3, 2, 3, 2), "Table20", 180f), new(R(6, 2, 6, 2), "Table20", 180f),
                new(R(6, 3, 7, 3), "CabinetBase_E01_042x060x092_White", 270f),
                new(R(13, 1, 13, 1), "Chair04", 0f),
                new(R(14, 1, 14, 1), "Chair04", 0f),
                new(R(15, 1, 15, 1), "Chair04", 0f),
                new(R(10, 3, 10, 3), "CabinetBase_E01_042x060x092_White", 90f),
                new(R(12, 3, 12, 3), "CabinetBase_E01_042x060x092_White", 270f),
                new(R(22, 6, 22, 6), "Chair04", 0f),
                new(R(23, 6, 23, 6), "Chair04", 0f),
                new(R(22, 8, 22, 8), "Chair04", 180f),
                new(R(17, 6, 19, 6), "Table20", 180f),
                new(R(17, 7, 19, 7), "Chair04", 0f),
                new(R(20, 0, 20, 0), "Table20", 0f),
                new(R(21, 0, 21, 0), "Table20", 0f),
                new(R(16, 0, 18, 0), "Table20", 0f),
                new(R(19, 1, 19, 1), "Chair04", 270f),
                new(R(19, 2, 19, 2), "Chair04", 270f)
            };

            internal static readonly OfficeFixtureSpec[] TypicalFixtures =
            {
                new(R(0, 8, 0, 8), "SM_Desk", 180f, 0.45f),
                new(R(4, 8, 4, 8), "SM_Desk", 180f, 0.45f),
                new(R(16, 8, 16, 8), "SM_Desk", 180f, 0.45f),
                new(R(20, 8, 20, 8), "SM_Desk", 180f, 0.45f),
                new(R(3, 2, 5, 4), "SM_Desk", 0f, 0.45f),
                new(R(6, 3, 6, 5), "SM_Desk", 180f, 0.45f),
                new(R(2, 3, 2, 5), "SM_Desk", 180f, 0.45f),
                new(R(19, 2, 21, 4), "SM_Desk", 0f, 0.45f),
                new(R(17, 4, 18, 5), "SM_Desk", 270f, 0.45f),
                new(R(18, 3, 18, 3), "SM_Desk", 270f, 0.45f),
                new(R(8, 1, 9, 1), "CabinetBase_E01_042x060x092_White", 270f),
                new(R(4, 0, 4, 0), "Table20", 0f), new(R(6, 0, 6, 0), "Table20", 0f),
                new(R(11, 0, 11, 0), "Chair04", 0f),
                new(R(13, 0, 13, 0), "Chair04", 0f),
                new(R(15, 0, 15, 0), "Chair04", 0f),
                new(R(8, 2, 8, 2), "Table20", 90f),
                new(R(10, 2, 12, 2), "Table20", 0f),
                new(R(13, 2, 13, 2), "Chair04", 0f),
                new(R(13, 3, 13, 3), "Chair04", 270f),
                new(R(14, 2, 14, 2), "Table20", 90f)
            };

            internal static readonly OfficePartSpec[] Parts =
            {
                new("Sidewalk", 0, -3, 23, -3),
                new("Entrance plaza", 9, -2, 14, -1, new Vector2Int(11, 0), new Vector2Int(12, 0)),
                new("Bike racks", 2, -1, 4, -1),
                new("Planters", 5, -1, 8, -1),
                new("Planters 2", 15, -1, 20, -1)
            };

            internal static IReadOnlyList<OfficeRoomSpec> RoomsFor(int level) =>
                level == 0 ? GroundRooms : TypicalRooms;

            internal static IReadOnlyList<OfficeDoorSpec> DoorsFor(int level) =>
                level == 0 ? GroundDoors : TypicalDoors;

            internal static IReadOnlyList<OfficeFixtureSpec> FixturesFor(int level) =>
                level == 0 ? GroundFixtures : TypicalFixtures;

            /// <summary>Inclusive cell rect to the RectInt the plan model stores.</summary>
            private static RectInt R(int x0, int z0, int x1, int z1) =>
                new(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
        }

        internal readonly struct OfficeRoomSpec
        {
            internal readonly string Name;
            internal readonly RoomType Type;
            internal readonly RectInt[] Rects;

            internal OfficeRoomSpec(string name, RoomType type, params RectInt[] rects)
            {
                Name = name;
                Type = type;
                Rects = rects;
            }
        }

        internal readonly struct OfficeDoorSpec
        {
            internal readonly int Ax;
            internal readonly int Az;
            internal readonly int Bx;
            internal readonly int Bz;

            internal OfficeDoorSpec(int ax, int az, int bx, int bz)
            {
                Ax = ax;
                Az = az;
                Bx = bx;
                Bz = bz;
            }
        }

        internal readonly struct OfficeFixtureSpec
        {
            internal readonly RectInt Cells;
            internal readonly string Kind;
            internal readonly float Yaw;
            internal readonly float Depth;

            internal OfficeFixtureSpec(RectInt cells, string kind, float yaw, float depth = 0.45f)
            {
                Cells = cells;
                Kind = kind;
                Yaw = yaw;
                Depth = depth;
            }
        }

        internal readonly struct OfficePartSpec
        {
            internal readonly string Name;
            internal readonly int Ix0;
            internal readonly int Iz0;
            internal readonly int Ix1;
            internal readonly int Iz1;
            internal readonly Vector2Int[] OpensInto;

            internal OfficePartSpec(string name, int ix0, int iz0, int ix1, int iz1,
                params Vector2Int[] opensInto)
            {
                Name = name;
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
                OpensInto = opensInto;
            }
        }
    }
}
#endif
