#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string FactoryDisplayName = "Factory";

        internal static bool UsesFactoryProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Industrial && t.DisplayName == FactoryDisplayName;

        internal const int FactoryWidth = 24;
        internal const int FactoryDepth = 19;

        private static readonly (int X0, int Z0, int X1, int Z1)[] s_FactoryCorridorRects =
        {
            (4, 14, 4, 16), (15, 14, 15, 16), (5, 16, 14, 16)
        };

        // Name, type, and the inclusive rects it owns. The Production hall is one rect: Preparation is
        // claimed first and cells are never stolen, so the hall's notch falls out of the claim order.
        private static readonly (string Name, RoomType Type, (int X0, int Z0, int X1, int Z1)[] Rects)[]
            s_FactoryRooms =
            {
                ("Receiving", RoomType.Stockroom, new[] { (0, 17, 3, 18) }),
                ("Equipment charging", RoomType.Utility, new[] { (4, 17, 6, 18) }),
                ("Utilities", RoomType.Utility, new[] { (7, 17, 9, 18) }),
                ("Cleaning", RoomType.Utility, new[] { (10, 17, 12, 18) }),
                ("Packing", RoomType.ProductionHall, new[] { (13, 17, 17, 18) }),
                ("Finished goods", RoomType.Stockroom, new[] { (18, 17, 20, 18) }),
                ("Dispatch", RoomType.Stockroom, new[] { (21, 14, 23, 18) }),
                ("Raw materials", RoomType.Stockroom, new[] { (0, 14, 3, 16) }),
                ("Walkway corridor", RoomType.Hallway, s_FactoryCorridorRects),
                ("Tool store", RoomType.Stockroom, new[] { (5, 14, 6, 15) }),
                ("Maintenance", RoomType.Workshop, new[] { (7, 14, 9, 15) }),
                ("Spare parts", RoomType.Stockroom, new[] { (10, 14, 11, 15) }),
                ("Production office", RoomType.Office, new[] { (12, 14, 14, 15) }),
                ("Staging", RoomType.Stockroom, new[] { (16, 14, 20, 16) }),
                ("Preparation", RoomType.Workshop, new[] { (0, 5, 3, 12) }),
                ("Production hall", RoomType.ProductionHall, new[] { (0, 4, 20, 13) }),
                ("Quality control", RoomType.Laboratory, new[] { (21, 10, 23, 13) }),
                ("Test room", RoomType.Laboratory, new[] { (21, 7, 23, 9) }),
                ("Rework", RoomType.Workshop, new[] { (21, 4, 23, 6) }),
                ("Staff room", RoomType.StaffRoom, new[] { (4, 0, 7, 3) }),
                ("Staff corridor", RoomType.Hallway, new[] { (8, 3, 19, 3), (20, 2, 20, 3) }),
                ("Lockers", RoomType.LockerRoom, new[] { (8, 0, 9, 2) }),
                ("Showers / WC", RoomType.Bathroom, new[] { (10, 0, 11, 2) }),
                ("Accessible WC", RoomType.Bathroom, new[] { (12, 0, 12, 2) }),
                ("First aid", RoomType.ExamRoom, new[] { (13, 0, 13, 2) }),
                ("Meeting / training", RoomType.Briefing, new[] { (14, 0, 17, 2) }),
                ("Office", RoomType.Office, new[] { (18, 0, 19, 2) }),
                ("Offices", RoomType.Office, new[] { (21, 2, 23, 3) }),
                ("Reception", RoomType.Reception, new[] { (20, 0, 23, 1) })
            };

        private static readonly (int Ax, int Az, int Bx, int Bz)[] s_FactoryDoors =
        {
            (1, 17, 1, 16), (3, 14, 3, 13),
            (5, 17, 5, 16), (8, 17, 8, 16), (11, 17, 11, 16), (13, 17, 13, 16),
            (5, 15, 5, 16), (8, 15, 8, 16), (10, 15, 10, 16), (13, 15, 13, 16),
            (4, 14, 4, 13), (15, 14, 15, 13), (8, 14, 8, 13),
            (16, 17, 16, 16), (17, 17, 18, 17), (19, 17, 19, 16), (20, 17, 21, 17),
            (20, 15, 21, 15), (17, 14, 17, 13),
            (2, 12, 2, 13), (2, 5, 2, 4), (3, 8, 4, 8),
            (21, 12, 20, 12), (21, 8, 20, 8), (21, 5, 20, 5),
            (8, 4, 8, 3), (16, 4, 16, 3),
            (7, 3, 8, 3), (9, 2, 9, 3), (10, 2, 10, 3), (12, 2, 12, 3),
            (13, 2, 13, 3), (15, 2, 15, 3), (18, 2, 18, 3), (21, 3, 20, 3),
            (20, 1, 20, 2)
        };

        private static readonly (int OwnedIx, int OwnedIz, int OutsideIx, int OutsideIz, bool Vehicle,
            bool Cut)[] s_FactoryExteriorDoors =
            {
                (22, 0, 22, -1, false, false),
                (1, 18, 1, 19, true, false),
                (3, 18, 3, 19, false, false),
                (22, 18, 22, 19, true, false),
                (23, 18, 23, 19, false, false),
                (2, 4, 2, 3, false, true),
                (4, 1, 3, 1, false, true),
                (0, 13, -1, 13, false, false)
            };

        private static readonly (string Kind, int X, int Z, int W, int H, float Yaw)[] s_FactoryFixtures =
        {
            ("LineInput", 6, 11, 1, 2, 270f), ("LineInput", 6, 8, 1, 2, 270f),
            ("LineInput", 6, 5, 1, 2, 270f),
            ("AssemblyLine", 7, 11, 12, 2, 180f), ("AssemblyLine", 7, 8, 12, 2, 180f),
            ("AssemblyLine", 7, 5, 12, 2, 180f),
            ("FinalInspection", 19, 11, 1, 2, 90f), ("FinalInspection", 19, 8, 1, 2, 90f),
            ("FinalInspection", 19, 5, 1, 2, 90f),
            ("Workbench", 0, 5, 1, 3, 90f), ("MachineTool", 0, 9, 1, 4, 90f),
            ("MachineTool", 3, 10, 1, 2, 270f), ("DrillPress", 3, 5, 1, 1, 270f),
            ("Racking", 0, 14, 1, 3, 90f), ("Racking", 2, 14, 1, 2, 270f),
            ("PalletBay", 0, 17, 1, 2, 90f),
            ("ChargingStation", 4, 18, 2, 1, 180f), ("Forklift", 6, 18, 1, 1, 180f),
            ("ToolRack", 6, 14, 1, 2, 270f),
            ("Workbench", 7, 14, 1, 2, 90f), ("ToolBoard", 9, 14, 1, 2, 270f),
            ("Racking", 11, 14, 1, 2, 270f),
            ("PackingBench", 14, 18, 3, 1, 180f), ("Racking", 18, 18, 3, 1, 180f),
            ("PalletBay", 18, 14, 2, 1, 0f), ("PalletBay", 23, 14, 1, 3, 270f)
        };

        internal readonly struct FactoryZoneSpec
        {
            internal readonly string Name;
            internal readonly string Kind;
            internal readonly string Parent;
            internal readonly (int ix, int iz)[] Cells;

            internal FactoryZoneSpec(string name, string kind, string parent, (int ix, int iz)[] cells)
            {
                Name = name;
                Kind = kind;
                Parent = parent;
                Cells = cells;
            }
        }

        internal readonly struct FactorySitePartSpec
        {
            internal readonly string Name;
            internal readonly string Kind;
            internal readonly int X0;
            internal readonly int Z0;
            internal readonly int X1;
            internal readonly int Z1;

            internal FactorySitePartSpec(string name, string kind, int x0, int z0, int x1, int z1)
            {
                Name = name;
                Kind = kind;
                X0 = x0;
                Z0 = z0;
                X1 = x1;
                Z1 = z1;
            }
        }

        private static readonly FactoryZoneSpec[] s_FactoryZones = BuildFactoryZones();

        private static readonly FactorySitePartSpec[] s_FactorySiteParts =
        {
            new("Loading / manoeuvring yard", "Yard", -4, 19, 23, 26),
            new("Service driveway", "Driveway", -3, 0, -1, 18),
            new("Truck entry", "CurbCut", -4, 20, -4, 22),
            new("Recycling / scrap", "Recycling", 0, 0, 1, 3),
            new("Service yard", "ServiceYard", 2, 0, 3, 3),
            new("Front walk", "Walk", 4, -1, 23, -1),
            new("Parking bay 1", "ParkingBay", 8, -3, 8, -2),
            new("Parking bay 2", "ParkingBay", 9, -3, 9, -2),
            new("Parking bay 3", "ParkingBay", 10, -3, 10, -2),
            new("Parking bay 4", "ParkingBay", 11, -3, 11, -2),
            new("Parking bay 5", "ParkingBay", 12, -3, 12, -2),
            new("Parking bay 6", "ParkingBay", 13, -3, 13, -2),
            new("Parking bay 7", "ParkingBay", 14, -3, 14, -2),
            new("Accessible bay", "AccessibleBay", 15, -3, 16, -2),
            new("Car park aisle", "Aisle", 4, -5, 23, -4),
            new("Entrance crossing", "Crossing", 22, -5, 22, -2),
            new("Car park entry", "CurbCut", 4, -7, 5, -6),
            new("Landscape", "Landscape", 17, -3, 21, -2),
            new("Landscape", "Landscape", 23, -3, 23, -2)
        };

        /// <summary>The fixed 24x19 factory plan. The 4x4 service-yard cut-out stays unowned.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceFactoryRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            if (level > 0)
                return PlaceHospitalProgramRooms(context, level, width, depth, blockedDoorwayCells);

            var rooms = new List<RoomRegion>(s_FactoryRooms.Length);
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            foreach (var spec in s_FactoryRooms)
                AddFactoryRoom(context.Plan, level, rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static void AddFactoryRoom(GenerationPlan plan, int level, List<RoomRegion> rooms,
            int[,] roomAt, (string Name, RoomType Type, (int X0, int Z0, int X1, int Z1)[] Rects) spec)
        {
            var bounds = FactoryBounds(spec.Rects);
            var index = rooms.Count;
            rooms.Add(new RoomRegion(bounds.X0, bounds.Z0, bounds.X1 + 1, bounds.Z1 + 1, spec.Name, spec.Type));
            foreach (var (x0, z0, x1, z1) in spec.Rects)
                for (var x = x0; x <= x1; x++)
                    for (var z = z0; z <= z1; z++)
                        ClaimFactoryCell(plan, level, roomAt, index, x, z);
        }

        private static (int X0, int Z0, int X1, int Z1) FactoryBounds(
            (int X0, int Z0, int X1, int Z1)[] rects)
        {
            var x0 = int.MaxValue;
            var z0 = int.MaxValue;
            var x1 = int.MinValue;
            var z1 = int.MinValue;
            foreach (var rect in rects)
            {
                if (rect.X0 < x0) x0 = rect.X0;
                if (rect.Z0 < z0) z0 = rect.Z0;
                if (rect.X1 > x1) x1 = rect.X1;
                if (rect.Z1 > z1) z1 = rect.Z1;
            }

            return (x0, z0, x1, z1);
        }

        private static void ClaimFactoryCell(GenerationPlan plan, int level, int[,] roomAt, int room,
            int x, int z)
        {
            if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                return;
            if (IsCut(plan, level, x, z)) // factory dispatch
                return;
            if (roomAt[x, z] < 0)
                roomAt[x, z] = room;
        }

        /// <summary>The six ring doors off the reference; the (22,0) door stays primary.</summary>
        private static HashSet<int> PickFactoryDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            var primary = -1;
            foreach (var spec in s_FactoryExteriorDoors)
            {
                if (spec.Cut)
                    continue;
                if (!TryFactorySegment(spec.OwnedIx, spec.OwnedIz, spec.OutsideIx, spec.OutsideIz,
                        groundWidth, groundDepth, out var index))
                    continue;
                doors.Add(index);
                if (spec.OwnedIx == 22 && spec.OwnedIz == 0)
                    primary = index;
            }

            if (settings != null)
                settings.GroundDoorCount = doors.Count;
            if (plan != null)
                plan.PrimaryDoorSegmentIndex = primary;
            return doors;
        }

        private static bool TryFactorySegment(int ownedIx, int ownedIz, int outsideIx, int outsideIz,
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

        private static List<RectInt> FactoryFootprintCutouts(int level) =>
            level == 0 ? new List<RectInt> { new(0, 0, 4, 4) } : new List<RectInt>();

        private static List<(Vector2Int owned, Vector2Int cut)> FactoryCutoutDoors(int level)
        {
            var doors = new List<(Vector2Int owned, Vector2Int cut)>();
            if (level != 0)
                return doors;
            foreach (var spec in s_FactoryExteriorDoors)
                if (spec.Cut)
                    doors.Add((new Vector2Int(spec.OwnedIx, spec.OwnedIz),
                        new Vector2Int(spec.OutsideIx, spec.OutsideIz)));
            return doors;
        }

        private static List<(Vector2Int owned, Vector2Int outside)> FactoryVehicleDoorEdges(int level)
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>();
            if (level != 0)
                return edges;
            foreach (var spec in s_FactoryExteriorDoors)
                if (spec.Vehicle && TryFactorySegment(spec.OwnedIx, spec.OwnedIz, spec.OutsideIx,
                        spec.OutsideIz, FactoryWidth, FactoryDepth, out var index))
                    edges.Add(VehicleDoorEdge(index, FactoryWidth, FactoryDepth));
            return edges;
        }

        /// <summary>Exactly the reference interior doors; every other shared edge stays solid.</summary>
        private static void ApplyFactoryDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in s_FactoryDoors)
                doors.Add(EdgeKey(door.Ax, door.Az, door.Bx, door.Bz));

            doorCells?.Clear();
            for (var i = 0; i < planned.Count; i++)
            {
                var wall = planned[i];
                if (!TryWallCellPair(width, depth, wall, out var a, out var b))
                    continue;

                var isDoor = doors.Contains(EdgeKey(a.x, a.z, b.x, b.z));
                planned[i] = new PlannedInteriorWallSegment(wall.Segment, wall.RoomA, wall.RoomB,
                    wall.SegmentIndex, isDoor);
                if (!isDoor || doorCells == null)
                    continue;
                doorCells.Add((a.x, a.z));
                doorCells.Add((b.x, b.z));
            }
        }

        /// <summary>One seed per room that owns a ring door or a cut door.</summary>
        private static List<int> FactoryReachSeeds(List<RoomRegion> rooms, int[,] roomAt, int level)
        {
            var seeds = new List<int>();
            if (level != 0 || roomAt == null)
                return seeds;
            foreach (var spec in s_FactoryExteriorDoors)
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

        internal static List<LargeFixture> FactoryFixtures(int level)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0)
                return fixtures;
            foreach (var spec in s_FactoryFixtures)
                fixtures.Add(new LargeFixture(new RectInt(spec.X, spec.Z, spec.W, spec.H), spec.Kind,
                    spec.Yaw));
            return fixtures;
        }

        internal static Dictionary<int, string> FactoryLootTags(int level)
        {
            var tags = new Dictionary<int, string>();
            if (level != 0)
                return tags;
            for (var i = 0; i < s_FactoryRooms.Length; i++)
                if (IsFactoryIndustrialRoom(s_FactoryRooms[i].Name))
                    tags[i] = "industrial";
            return tags;
        }

        private static bool IsFactoryIndustrialRoom(string name) =>
            name == "Tool store" || name == "Spare parts" || name == "Maintenance" ||
            name == "Production hall";

        internal static IReadOnlyList<FactoryZoneSpec> FactoryFloorZones(int level) =>
            level == 0 ? s_FactoryZones : System.Array.Empty<FactoryZoneSpec>();

        internal static IReadOnlyList<FactorySitePartSpec> FactorySiteParts() => s_FactorySiteParts;

        private static FactoryZoneSpec[] BuildFactoryZones()
        {
            var zones = new List<FactoryZoneSpec>();
            var aisleCells = new HashSet<(int ix, int iz)>();
            foreach (var (name, x, z, width) in new[]
                     {
                         ("Aisle A-B", 4, 10, 17),
                         ("Aisle B-C", 4, 7, 17)
                     })
            {
                var cells = new List<(int ix, int iz)>();
                for (var ix = x; ix < x + width; ix++)
                {
                    cells.Add((ix, z));
                    aisleCells.Add((ix, z));
                }

                zones.Add(new FactoryZoneSpec(name, "aisle", null, cells.ToArray()));
            }

            foreach (var cell in new[] { (4, 7), (4, 10), (20, 7), (20, 10) })
            {
                var aisle = cell.Item2 == 10 ? "Aisle A-B" : "Aisle B-C";
                zones.Add(new FactoryZoneSpec("Crossing " + aisle + " " + cell.Item1, "crossing", aisle,
                    new[] { cell }));
            }

            var walkway = new HashSet<(int ix, int iz)>();
            for (var ix = 0; ix <= 20; ix++)
            {
                walkway.Add((ix, 4));
                walkway.Add((ix, 13));
            }

            for (var iz = 4; iz <= 13; iz++)
            {
                walkway.Add((4, iz));
                walkway.Add((20, iz));
            }

            foreach (var (x0, z0, x1, z1) in s_FactoryCorridorRects)
                for (var x = x0; x <= x1; x++)
                    for (var z = z0; z <= z1; z++)
                        walkway.Add((x, z));

            var pedestrian = new List<(int ix, int iz)>();
            foreach (var cell in walkway)
                if (!aisleCells.Contains(cell))
                    pedestrian.Add(cell);
            pedestrian.Sort((a, b) => a.ix != b.ix ? a.ix.CompareTo(b.ix) : a.iz.CompareTo(b.iz));
            zones.Add(new FactoryZoneSpec("Walkway", "pedestrian", null, pedestrian.ToArray()));
            return zones.ToArray();
        }

        internal static ResidentialHouseTemplate CreateFactoryTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = FactoryDisplayName;
            template.DisplayName = FactoryDisplayName;
            template.LotType = CityDistrictType.Industrial;
            template.PreferredFloorCount = 1;
            template.MinFootprintWidth = FactoryWidth;
            template.MaxFootprintWidth = FactoryWidth;
            template.MinFootprintDepth = FactoryDepth;
            template.MaxFootprintDepth = FactoryDepth;
            // The template range rule counts ring and cut doors, so the min/max is both.
            var doorCount = PickFactoryDoorIndices(null, null, FactoryWidth, FactoryDepth).Count +
                            FactoryCutoutDoors(0).Count;
            template.MinExteriorDoors = doorCount;
            template.MaxExteriorDoors = doorCount;
            template.RequiredRooms = new[]
            {
                Entry(RoomType.Stockroom, 7), Entry(RoomType.Utility, 3),
                Entry(RoomType.ProductionHall, 2), Entry(RoomType.Hallway, 2),
                Entry(RoomType.Workshop, 3), Entry(RoomType.Office, 3),
                Entry(RoomType.Laboratory, 2), Entry(RoomType.StaffRoom, 1),
                Entry(RoomType.LockerRoom, 1), Entry(RoomType.Bathroom, 2),
                Entry(RoomType.ExamRoom, 1), Entry(RoomType.Briefing, 1),
                Entry(RoomType.Reception, 1)
            };
            return template;
        }
    }
}
#endif
