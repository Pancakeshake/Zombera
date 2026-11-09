#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string FireStationDisplayName = "Fire Station";

        internal static bool UsesFireStationProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.CityCore && t.DisplayName == FireStationDisplayName;

        internal const int FireStationWidth = 15;
        internal const int FireStationDepth = 11;

        // Name, type, inclusive cell rect, then extra cells as x/z pairs (the Corridor's arms).
        private static readonly (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra)[]
            s_FireStationRooms =
            {
                ("Apparatus hall", RoomType.VehicleBay, 0, 0, 5, 8, null),
                ("Gear room", RoomType.LockerRoom, 6, 0, 7, 2, null),
                ("Decontamination", RoomType.DirtyUtility, 6, 3, 7, 3, null),
                ("Laundry", RoomType.Utility, 6, 4, 7, 4, null),
                ("Equipment store", RoomType.Stockroom, 6, 5, 7, 6, null),
                ("Workshop", RoomType.Workshop, 6, 7, 7, 7, null),
                ("Medical supplies", RoomType.Pharmacy, 6, 8, 7, 8, null),
                ("Service delivery", RoomType.Stockroom, 7, 9, 7, 10, null),
                ("Corridor", RoomType.Hallway, 8, 2, 8, 10, new[]
                {
                    9, 2, 10, 2, 11, 2, 12, 2, 13, 2, 14, 2, 14, 1, 9, 3, 10, 3,
                    10, 4, 10, 5, 10, 6, 11, 5, 12, 5, 13, 5, 14, 5,
                    9, 8, 10, 8, 11, 8, 12, 8, 13, 8
                }),
                ("Station office", RoomType.Office, 8, 0, 9, 1, null),
                ("Captain", RoomType.Office, 10, 0, 10, 1, null),
                ("Meeting", RoomType.Briefing, 11, 0, 12, 1, null),
                ("Public WC", RoomType.Bathroom, 13, 1, 13, 1, null),
                ("Reception", RoomType.Reception, 13, 0, 14, 0, null),
                ("Training / briefing", RoomType.Briefing, 11, 3, 14, 3, null),
                ("Staff lockers", RoomType.LockerRoom, 9, 4, 9, 5, null),
                ("Accessible WC", RoomType.Bathroom, 9, 6, 9, 6, null),
                ("Bunk room 3", RoomType.Bedroom, 11, 4, 12, 4, null),
                ("Bunk room 4", RoomType.Bedroom, 13, 4, 14, 4, null),
                ("Bunk room 1", RoomType.Bedroom, 11, 6, 12, 6, null),
                ("Bunk room 2", RoomType.Bedroom, 13, 6, 14, 6, null),
                ("Showers / WC", RoomType.Bathroom, 9, 7, 10, 7, null),
                ("Kitchen", RoomType.CommercialKitchen, 11, 7, 12, 7, null),
                ("Dining", RoomType.Dining, 13, 7, 14, 7, null),
                ("Fitness", RoomType.Gym, 9, 9, 10, 10, null),
                ("Dayroom", RoomType.Lounge, 11, 9, 13, 10, null)
            };

        private static readonly (int Ax, int Az, int Bx, int Bz)[] s_FireStationDoors =
        {
            (5, 1, 6, 1), (5, 3, 6, 3), (5, 4, 6, 4),
            (5, 5, 6, 5), (5, 7, 6, 7), (5, 8, 6, 8),
            (8, 2, 7, 2), (8, 3, 7, 3), (8, 9, 7, 9),
            (8, 2, 8, 1), (10, 2, 10, 1), (11, 2, 11, 1),
            (10, 3, 11, 3), (10, 4, 9, 4), (10, 6, 9, 6),
            (11, 5, 11, 4), (13, 5, 13, 4), (11, 5, 11, 6),
            (13, 5, 13, 6), (10, 8, 10, 7), (11, 8, 11, 7),
            (13, 8, 13, 7), (8, 9, 9, 9), (11, 8, 11, 9),
            (14, 1, 14, 0), (12, 7, 13, 7), (13, 0, 13, 1)
        };

        // The reference exterior openings. Cut = the outside cell is a footprint cut-out cell.
        private static readonly (int OwnedIx, int OwnedIz, int OutsideIx, int OutsideIz, bool Vehicle,
            bool Cut)[] s_FireStationExteriorDoors =
        {
            (0, 0, 0, -1, true, false), (1, 0, 1, -1, true, false), (2, 0, 2, -1, true, false),
            (3, 0, 3, -1, true, false), (4, 0, 4, -1, true, false), (5, 0, 5, -1, true, false),
            (0, 8, 0, 9, true, true), (1, 8, 1, 9, true, true), (2, 8, 2, 9, true, true),
            (3, 8, 3, 9, true, true), (4, 8, 4, 9, true, true), (5, 8, 5, 9, true, true),
            (13, 0, 13, -1, false, false),
            (8, 10, 8, 11, false, false),
            (7, 10, 7, 11, false, false),
            (14, 3, 15, 3, false, false),
            (13, 9, 14, 9, false, true)
        };

        internal readonly struct FireStationPartSpec
        {
            internal readonly string Name;
            internal readonly int Ix0;
            internal readonly int Iz0;
            internal readonly int Ix1;
            internal readonly int Iz1;
            internal readonly Vector2Int[] OpensInto;

            internal FireStationPartSpec(string name, int ix0, int iz0, int ix1, int iz1,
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

        // Half-open rects, like PartView: Ix1/Iz1 already include the last cell.
        private static readonly FireStationPartSpec[] s_FireStationParts =
        {
            new("Front apron", -2, -3, 6, 0,
                new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(2, 0), new Vector2Int(3, 0),
                new Vector2Int(4, 0), new Vector2Int(5, 0)),
            new("Side access", -2, 0, 0, 9),
            new("Rear training yard", -2, 9, 7, 13,
                new Vector2Int(0, 8), new Vector2Int(1, 8), new Vector2Int(2, 8), new Vector2Int(3, 8),
                new Vector2Int(4, 8), new Vector2Int(5, 8)),
            new("Training area", 0, 10, 3, 12),
            new("Service apron", 7, 11, 9, 13, new Vector2Int(7, 10), new Vector2Int(8, 10)),
            new("Crew patio", 14, 8, 16, 11, new Vector2Int(13, 9)),
            new("Refuse enclosure", 13, 11, 15, 12),
            new("Public entrance", 13, -1, 14, 0, new Vector2Int(13, 0)),
            new("Staff path", 15, 1, 16, 8, new Vector2Int(14, 3)),
            new("Staff parking", 16, 2, 18, 8),
            new("Accessible bay", 16, 1, 18, 2)
        };

        internal static IReadOnlyList<FireStationPartSpec> FireStationParts() => s_FireStationParts;

        /// <summary>The fixed 15x11 fire-station plan. The two cut-outs stay unowned.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceFireStationRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>(s_FireStationRooms.Length);
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            foreach (var spec in s_FireStationRooms)
                AddFireStationRoom(context.Plan, level, rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static void AddFireStationRoom(GenerationPlan plan, int level, List<RoomRegion> rooms,
            int[,] roomAt, (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra) spec)
        {
            var index = rooms.Count;
            rooms.Add(new RoomRegion(spec.Ix0, spec.Iz0, spec.Ix1 + 1, spec.Iz1 + 1,
                spec.Name, spec.Type));
            for (var x = spec.Ix0; x <= spec.Ix1; x++)
                for (var z = spec.Iz0; z <= spec.Iz1; z++)
                    ClaimFireStationCell(plan, level, roomAt, index, x, z);
            if (spec.Extra == null)
                return;
            for (var i = 0; i + 1 < spec.Extra.Length; i += 2)
                ClaimFireStationCell(plan, level, roomAt, index, spec.Extra[i], spec.Extra[i + 1]);
        }

        private static void ClaimFireStationCell(GenerationPlan plan, int level, int[,] roomAt, int room,
            int x, int z)
        {
            if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                return;
            if (IsCut(plan, level, x, z)) // fire-station dispatch
                return;
            if (roomAt[x, z] < 0)
                roomAt[x, z] = room;
        }

        /// <summary>The ten reference doors off the ring; the public entrance stays primary.</summary>
        private static HashSet<int> PickFireStationDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            var primary = -1;
            foreach (var spec in s_FireStationExteriorDoors)
            {
                if (spec.Cut)
                    continue;
                if (!TryFireStationSegment(spec.OwnedIx, spec.OwnedIz, spec.OutsideIx, spec.OutsideIz,
                        groundWidth, groundDepth, out var index))
                    continue;
                doors.Add(index);
                if (spec.OwnedIx == 13 && spec.OwnedIz == 0)
                    primary = index;
            }

            if (settings != null)
                settings.GroundDoorCount = doors.Count;
            if (plan != null)
                plan.PrimaryDoorSegmentIndex = primary;
            return doors;
        }

        private static bool TryFireStationSegment(int ownedIx, int ownedIz, int outsideIx, int outsideIz,
            int width, int depth, out int index)
        {
            if (ownedIz == 0 && outsideIz < 0)
                index = ownedIx;
            else if (ownedIz == depth - 1 && outsideIz >= depth)
                index = width + ownedIx;
            else if (ownedIx == 0 && outsideIx < 0)
                index = 2 * width + ownedIz;
            else if (ownedIx == width - 1 && outsideIx >= width)
                index = 2 * width + depth + ownedIz;
            else
            {
                index = -1;
                return false;
            }

            return index >= 0;
        }

        private static List<RectInt> FireStationFootprintCutouts(int level) =>
            level == 0
                ? new List<RectInt> { new(0, 9, 7, 2), new(14, 8, 1, 3) }
                : new List<RectInt>();

        /// <summary>The rear bay doors and the crew-patio door all sit on a cut edge.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> FireStationCutoutDoors(int level)
        {
            var doors = new List<(Vector2Int owned, Vector2Int cut)>();
            if (level != 0)
                return doors;
            foreach (var spec in s_FireStationExteriorDoors)
                if (spec.Cut)
                    doors.Add((new Vector2Int(spec.OwnedIx, spec.OwnedIz),
                        new Vector2Int(spec.OutsideIx, spec.OutsideIz)));
            return doors;
        }

        /// <summary>Front and rear roller-door edges; LB1f will consume this shape.</summary>
        private static List<(Vector2Int owned, Vector2Int outside)> FireStationVehicleDoorEdges(int level)
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>();
            if (level != 0)
                return edges;
            foreach (var spec in s_FireStationExteriorDoors)
                if (spec.Vehicle)
                    edges.Add((new Vector2Int(spec.OwnedIx, spec.OwnedIz),
                        new Vector2Int(spec.OutsideIx, spec.OutsideIz)));
            return edges;
        }

        /// <summary>One seed per room that owns a ground door or a cut door.</summary>
        private static List<int> FireStationReachSeeds(List<RoomRegion> rooms, int[,] roomAt, int level)
        {
            var seeds = new List<int>();
            if (level != 0 || roomAt == null)
                return seeds;
            foreach (var spec in s_FireStationExteriorDoors)
            {
                if (spec.OwnedIx < 0 || spec.OwnedIz < 0 || spec.OwnedIx >= roomAt.GetLength(0) ||
                    spec.OwnedIz >= roomAt.GetLength(1))
                    continue;
                var room = roomAt[spec.OwnedIx, spec.OwnedIz];
                if (room >= 0 && room < rooms.Count && !seeds.Contains(room))
                    seeds.Add(room);
            }

            return seeds;
        }

        /// <summary>Exactly the reference interior doors; every other shared edge stays solid.</summary>
        private static void ApplyFireStationDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in s_FireStationDoors)
                doors.Add(FireStationEdgeKey(door.Ax, door.Az, door.Bx, door.Bz));

            doorCells?.Clear();
            for (var i = 0; i < planned.Count; i++)
            {
                var wall = planned[i];
                if (!TryWallCellPair(width, depth, wall, out var a, out var b))
                    continue;

                var isDoor = doors.Contains(FireStationEdgeKey(a.x, a.z, b.x, b.z));
                planned[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoor);
                if (!isDoor || doorCells == null)
                    continue;
                doorCells.Add((a.x, a.z));
                doorCells.Add((b.x, b.z));
            }
        }

        private static (int ax, int az, int bx, int bz) FireStationEdgeKey(int ax, int az, int bx, int bz) =>
            ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);

        internal static ResidentialHouseTemplate CreateFireStationTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = FireStationDisplayName;
            template.DisplayName = FireStationDisplayName;
            template.LotType = CityDistrictType.CityCore;
            template.PreferredFloorCount = 1;
            template.MinFootprintWidth = FireStationWidth;
            template.MaxFootprintWidth = FireStationWidth;
            template.MinFootprintDepth = FireStationDepth;
            template.MaxFootprintDepth = FireStationDepth;
            // The template range rule counts ring and cut doors, so the min/max is both.
            var doorCount = PickFireStationDoorIndices(null, null, FireStationWidth, FireStationDepth).Count +
                            FireStationCutoutDoors(0).Count;
            template.MinExteriorDoors = doorCount;
            template.MaxExteriorDoors = doorCount;
            template.RequiredRooms = new[]
            {
                FireStationEntry(RoomType.VehicleBay, 1), FireStationEntry(RoomType.LockerRoom, 2),
                FireStationEntry(RoomType.DirtyUtility, 1), FireStationEntry(RoomType.Utility, 1),
                FireStationEntry(RoomType.Stockroom, 2), FireStationEntry(RoomType.Workshop, 1),
                FireStationEntry(RoomType.Pharmacy, 1), FireStationEntry(RoomType.Hallway, 1),
                FireStationEntry(RoomType.Office, 2), FireStationEntry(RoomType.Briefing, 2),
                FireStationEntry(RoomType.Bathroom, 3), FireStationEntry(RoomType.Reception, 1),
                FireStationEntry(RoomType.Bedroom, 4), FireStationEntry(RoomType.CommercialKitchen, 1),
                FireStationEntry(RoomType.Dining, 1), FireStationEntry(RoomType.Gym, 1),
                FireStationEntry(RoomType.Lounge, 1)
            };
            return template;
        }

        private static RoomTemplateEntry FireStationEntry(RoomType type, int count) =>
            new() { RoomType = type, MinCount = count, MaxCount = count };
    }
}
#endif
