#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     The hotel's fixed room, door, core and part tables. Plain data only: the lab projects the same
        ///     tables into its reference plan, so there is one definition of the programme.
        /// </summary>
        internal static class HotelLayout
        {
            internal const int Width = 18;
            internal const int Depth = 14;
            internal static readonly RectInt Courtyard = new(3, 0, 12, 9);

            /// <summary>Inclusive cell rect plus extra cells as x/z pairs.</summary>
            internal readonly struct RoomSpec
            {
                internal readonly string Name;
                internal readonly RoomType Type;
                internal readonly int Ix0;
                internal readonly int Iz0;
                internal readonly int Ix1;
                internal readonly int Iz1;
                internal readonly int[] Extra;

                internal RoomSpec(string name, RoomType type, int ix0, int iz0, int ix1, int iz1,
                    int[] extra = null)
                {
                    Name = name;
                    Type = type;
                    Ix0 = ix0;
                    Iz0 = iz0;
                    Ix1 = ix1;
                    Iz1 = iz1;
                    Extra = extra;
                }
            }

            internal readonly struct DoorSpec
            {
                internal readonly int Ax;
                internal readonly int Az;
                internal readonly int Bx;
                internal readonly int Bz;

                internal DoorSpec(int ax, int az, int bx, int bz)
                {
                    Ax = ax;
                    Az = az;
                    Bx = bx;
                    Bz = bz;
                }
            }

            internal readonly struct CoreSpec
            {
                internal readonly int X0;
                internal readonly int Z0;
                internal readonly int X1;
                internal readonly int Z1;
                internal readonly (int ix, int iz) EvenStair;
                internal readonly (int ix, int iz) OddStair;
                internal readonly float EvenRotation;
                internal readonly float OddRotation;

                internal CoreSpec(int x0, int z0, int x1, int z1,
                    (int ix, int iz) evenStair, float evenRotation,
                    (int ix, int iz) oddStair, float oddRotation)
                {
                    X0 = x0;
                    Z0 = z0;
                    X1 = x1;
                    Z1 = z1;
                    EvenStair = evenStair;
                    OddStair = oddStair;
                    EvenRotation = evenRotation;
                    OddRotation = oddRotation;
                }

                internal bool Contains(int ix, int iz) =>
                    ix >= X0 && ix < X1 && iz >= Z0 && iz < Z1;
            }

            internal readonly struct PartSpec
            {
                internal readonly string Name;
                internal readonly int Ix0;
                internal readonly int Iz0;
                internal readonly int Ix1;
                internal readonly int Iz1;
                internal readonly Vector2Int[] OpensInto;

                internal PartSpec(string name, int ix0, int iz0, int ix1, int iz1,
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

            internal static readonly CoreSpec[] Cores =
            {
                new(2, 12, 5, 14, (3, 12), 90f, (3, 13), 270f),
                new(13, 12, 16, 14, (14, 12), 270f, (14, 13), 90f)
            };

            internal static readonly PartSpec[] Parts =
            {
                new("Bar terrace", 3, 0, 3, 3, new Vector2Int(2, 1)),
                new("Drop-off loop", 4, 0, 14, 3),
                new("Footpath", 8, 4, 9, 8, new Vector2Int(8, 9), new Vector2Int(9, 9)),
                new("Garden west", 3, 4, 7, 8),
                new("Garden east", 10, 4, 14, 8)
            };

            private static readonly RoomSpec[] s_GroundRooms =
            {
                new("Pantry", RoomType.Stockroom, 0, 12, 0, 13),
                new("Wash-up", RoomType.CommercialKitchen, 1, 12, 1, 13),
                new("West hall", RoomType.Hallway, 2, 9, 2, 11, new[]
                {
                    2, 12, 3, 12, 4, 12, 2, 13, 3, 13, 4, 13
                }),
                new("Office", RoomType.Office, 5, 12, 5, 13),
                new("Reception", RoomType.Reception, 6, 12, 7, 13),
                new("Lift 1", RoomType.LiftShaft, 8, 12, 8, 13),
                new("Lift 2", RoomType.LiftShaft, 9, 12, 9, 13),
                new("Public WC", RoomType.Bathroom, 10, 12, 10, 13),
                new("Lounge", RoomType.Lounge, 11, 12, 12, 13),
                new("Lobby", RoomType.Waiting, 3, 9, 15, 11),
                new("East stair hall", RoomType.Hallway, 13, 12, 15, 13),
                new("Plant", RoomType.Storage, 16, 12, 17, 13),
                new("Kitchen", RoomType.CommercialKitchen, 0, 9, 1, 11),
                new("Restaurant", RoomType.Dining, 0, 4, 2, 8),
                new("Bar", RoomType.Dining, 0, 0, 2, 3),
                new("Meeting", RoomType.Briefing, 15, 7, 15, 8),
                new("Breakfast", RoomType.Dining, 15, 3, 15, 6),
                new("Fitness", RoomType.Gym, 15, 0, 17, 2),
                new("East corridor", RoomType.Hallway, 16, 3, 16, 11),
                new("Linen store", RoomType.CleanUtility, 17, 10, 17, 11),
                new("Laundry", RoomType.Utility, 17, 7, 17, 9),
                new("Staff WC", RoomType.Bathroom, 17, 6, 17, 6),
                new("Staff room", RoomType.StaffRoom, 17, 3, 17, 5)
            };

            private static readonly DoorSpec[] s_GroundDoors =
            {
                new(0, 12, 0, 11), new(1, 12, 1, 11), new(1, 10, 2, 10), new(0, 9, 0, 8),
                new(2, 9, 2, 8), new(1, 4, 1, 3), new(2, 10, 3, 10),
                new(5, 13, 6, 13), new(6, 12, 6, 11), new(8, 12, 8, 11), new(9, 12, 9, 11),
                new(10, 12, 10, 11), new(11, 12, 11, 11), new(15, 8, 15, 9), new(15, 10, 16, 10),
                new(15, 12, 15, 11),
                new(16, 12, 16, 11), new(17, 10, 16, 10), new(17, 8, 16, 8), new(17, 6, 16, 6),
                new(17, 4, 16, 4), new(15, 5, 16, 5), new(16, 2, 16, 3)
            };

            private static readonly DoorSpec[] s_GuestDoors =
            {
                new(0, 12, 0, 11), new(1, 12, 1, 11),
                new(7, 12, 7, 11), new(6, 12, 7, 12),
                new(10, 12, 10, 11), new(11, 12, 10, 12),
                new(17, 12, 17, 11), new(16, 12, 17, 12),
                new(8, 12, 8, 11), new(9, 12, 9, 11),
                new(4, 10, 4, 11), new(3, 10, 4, 10),
                new(6, 10, 6, 11), new(5, 10, 6, 10),
                new(8, 10, 8, 11), new(7, 10, 8, 10),
                new(10, 10, 10, 11), new(9, 10, 10, 10),
                new(12, 10, 12, 11), new(11, 10, 12, 10),
                new(14, 10, 14, 11), new(13, 10, 14, 10),
                new(1, 1, 2, 1), new(1, 2, 1, 1),
                new(1, 4, 2, 4), new(1, 3, 1, 4),
                new(1, 6, 2, 6), new(1, 5, 1, 6),
                new(1, 8, 2, 8), new(1, 7, 1, 8),
                new(1, 10, 2, 10), new(1, 9, 1, 10),
                new(16, 1, 15, 1), new(16, 2, 16, 1),
                new(16, 4, 15, 4), new(16, 3, 16, 4),
                new(16, 6, 15, 6), new(16, 5, 16, 6),
                new(16, 8, 15, 8), new(16, 7, 16, 8),
                new(16, 10, 15, 10), new(16, 9, 16, 10)
            };

            private static readonly int[] s_CorridorExtra =
            {
                2, 0, 2, 1, 2, 2, 2, 3, 2, 4, 2, 5, 2, 6, 2, 7, 2, 8, 2, 9, 2, 10,
                15, 0, 15, 1, 15, 2, 15, 3, 15, 4, 15, 5, 15, 6, 15, 7, 15, 8, 15, 9, 15, 10,
                2, 12, 3, 12, 4, 12, 2, 13, 3, 13, 4, 13,
                13, 12, 14, 12, 15, 12, 13, 13, 14, 13, 15, 13
            };

            internal static IReadOnlyList<RoomSpec> GroundRooms() => s_GroundRooms;

            internal static IReadOnlyList<DoorSpec> DoorsFor(int level) =>
                level == 0 ? s_GroundDoors : s_GuestDoors;

            internal static (int ix, int iz) StairCell(CoreSpec core, int level) =>
                (level & 1) == 0 ? core.EvenStair : core.OddStair;

            internal static float StairRotation(CoreSpec core, int level) =>
                (level & 1) == 0 ? core.EvenRotation : core.OddRotation;

            /// <summary>
            ///     Stable name for a non-suite bay. Deliberately NOT context.Random: drawing names from the
            ///     planning stream would move every later decision in the plan.
            /// </summary>
            internal static string BayName(int seed, int level, int bay)
            {
                var hash = unchecked(seed * 73856093 ^ level * 19349663 ^ bay * 83492791);
                return unchecked((uint)hash * 2654435761u) >> 31 == 0 ? "Standard" : "Twin";
            }

            internal static List<RoomSpec> GuestRooms(int seed, int level)
            {
                var rooms = new List<RoomSpec>(45);
                rooms.Add(new RoomSpec("Corridor", RoomType.Hallway, 0, 11, 17, 11, s_CorridorExtra));
                rooms.Add(new RoomSpec("Housekeeping", RoomType.CleanUtility, 0, 12, 0, 13));
                rooms.Add(new RoomSpec("Linen", RoomType.CleanUtility, 1, 12, 1, 13));
                rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, 5, 12, 6, 12));
                rooms.Add(new RoomSpec("Accessible", RoomType.Bedroom, 5, 13, 7, 13, new[] { 7, 12 }));
                rooms.Add(new RoomSpec("Lift 1", RoomType.LiftShaft, 8, 12, 8, 13));
                rooms.Add(new RoomSpec("Lift 2", RoomType.LiftShaft, 9, 12, 9, 13));
                rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, 11, 12, 12, 12));
                rooms.Add(new RoomSpec("Accessible", RoomType.Bedroom, 10, 13, 12, 13, new[] { 10, 12 }));
                rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, 16, 12, 16, 12));
                rooms.Add(new RoomSpec(BayName(seed, level, 0), RoomType.Bedroom, 16, 13, 17, 13,
                    new[] { 17, 12 }));

                var bay = 1;
                for (var x = 3; x <= 13; x += 2)
                {
                    rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, x, 10, x, 10));
                    rooms.Add(new RoomSpec(BayName(seed, level, bay++), RoomType.Bedroom,
                        x, 9, x + 1, 9, new[] { x + 1, 10 }));
                }

                rooms.Add(new RoomSpec("Suite", RoomType.Bedroom, 0, 0, 0, 2, new[] { 1, 0, 1, 1 }));
                rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, 1, 2, 1, 2));
                AddWestBays(rooms, seed, level, ref bay);

                rooms.Add(new RoomSpec("Suite", RoomType.Bedroom, 17, 0, 17, 2, new[] { 16, 0, 16, 1 }));
                rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, 16, 2, 16, 2));
                AddEastBays(rooms, seed, level, ref bay);
                return rooms;
            }

            private static void AddWestBays(List<RoomSpec> rooms, int seed, int level, ref int bay)
            {
                for (var z = 3; z <= 9; z += 2)
                {
                    rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, 1, z, 1, z));
                    rooms.Add(new RoomSpec(BayName(seed, level, bay++), RoomType.Bedroom,
                        0, z + 1, 1, z + 1, new[] { 0, z }));
                }
            }

            private static void AddEastBays(List<RoomSpec> rooms, int seed, int level, ref int bay)
            {
                for (var z = 3; z <= 9; z += 2)
                {
                    rooms.Add(new RoomSpec("Ensuite", RoomType.Bathroom, 16, z, 16, z));
                    rooms.Add(new RoomSpec(BayName(seed, level, bay++), RoomType.Bedroom,
                        16, z + 1, 17, z + 1, new[] { 17, z }));
                }
            }
        }
    }
}
#endif
