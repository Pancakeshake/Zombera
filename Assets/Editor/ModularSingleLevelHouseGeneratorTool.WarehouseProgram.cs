#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string WarehouseDisplayName = "Warehouse";

        internal static bool UsesWarehouseProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Industrial && t.DisplayName == WarehouseDisplayName;

        /// <summary>
        ///     The maintenance room is left empty: the workshop palette's corner ladder clips its west door path.
        /// </summary>
        internal static bool WarehouseRoomLeftEmpty(string roomName) =>
            string.Equals(roomName, "Maintenance", StringComparison.OrdinalIgnoreCase);

        // Name, type, inclusive cell rect, then extra cells as x/z pairs.
        private static readonly (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra)[]
            s_WarehouseRooms =
            {
                ("Driver check-in", RoomType.Reception, 0, 19, 1, 20, null),
                ("Returns / quarantine", RoomType.Stockroom, 0, 10, 3, 12, null),
                ("Cart / pallet store", RoomType.Storage, 26, 17, 29, 20, null),
                ("Maintenance", RoomType.Workshop, 26, 15, 29, 16, null),
                ("Equipment charging", RoomType.Utility, 26, 12, 29, 14, null),
                ("Store", RoomType.Storage, 26, 9, 29, 11, null),
                ("Staff room", RoomType.StaffRoom, 26, 4, 29, 8, null),
                ("Cleaning", RoomType.Utility, 19, 4, 19, 5, null),
                ("First aid", RoomType.ExamRoom, 20, 4, 20, 5, null),
                ("Lockers", RoomType.LockerRoom, 21, 4, 22, 5, null),
                ("WC", RoomType.Bathroom, 23, 4, 23, 5, null),
                ("Accessible WC", RoomType.Bathroom, 24, 4, 25, 5, null),
                ("Staff corridor", RoomType.Hallway, 19, 3, 29, 3, null),
                ("Office", RoomType.Office, 19, 0, 21, 2, null),
                ("Meeting", RoomType.Briefing, 22, 0, 24, 2, null),
                ("Reception", RoomType.Reception, 25, 0, 29, 2, null),
                ("Warehouse floor", RoomType.ProductionHall, 0, 0, 25, 20, null)
            };

        private static readonly (int Ax, int Az, int Bx, int Bz)[] s_WarehouseDoors =
        {
            (1, 19, 1, 18), (3, 10, 4, 10),
            (26, 19, 25, 19), (26, 15, 25, 15), (26, 13, 25, 13), (26, 10, 25, 10),
            (28, 4, 28, 3),
            (19, 4, 19, 3), (20, 4, 20, 3), (21, 4, 21, 3), (23, 4, 23, 3),
            (24, 4, 24, 3),
            (20, 2, 20, 3), (23, 2, 23, 3), (27, 2, 27, 3),
            (19, 3, 18, 3)
        };

        private static readonly int[] s_WarehouseDockEdges = { 36, 37, 38, 39, 49, 50, 51, 52 };

        // Kind, x, z, w, h, yaw; the reference fixture order.
        private static readonly (string Kind, int X, int Z, int W, int H, int Yaw)[] s_WarehouseFixtures =
        {
            ("PalletRack", 7, 8, 1, 9, 90),
            ("PalletRack", 7, 3, 1, 3, 90),
            ("PalletRack", 9, 8, 1, 9, 90),
            ("PalletRack", 9, 3, 1, 3, 90),
            ("PalletRack", 11, 8, 1, 9, 90),
            ("PalletRack", 11, 3, 1, 3, 90),
            ("PalletRack", 13, 8, 1, 9, 90),
            ("PalletRack", 13, 3, 1, 3, 90),
            ("PalletRack", 15, 8, 1, 9, 90),
            ("PalletRack", 15, 3, 1, 3, 90),
            ("PalletRack", 17, 8, 1, 9, 270),
            ("PalletRack", 17, 3, 1, 3, 90),
            ("Shelving", 18, 10, 1, 5, 90),
            ("Shelving", 24, 10, 1, 5, 270),
            ("PackBench", 20, 14, 3, 1, 180),
            ("PackBench", 20, 12, 3, 1, 180),
            ("PackBench", 20, 10, 3, 1, 180),
            ("PackBench", 0, 13, 1, 2, 90),
            ("Pallet", 0, 2, 1, 3, 90),
            ("Pallet", 3, 2, 1, 3, 270),
            ("Pallet", 1, 16, 4, 1, 180),
            ("Pallet", 19, 16, 4, 1, 180),
            ("Pallet", 19, 8, 5, 1, 180),
            ("Pallet", 0, 11, 3, 1, 0)
        };

        internal readonly struct WarehousePartSpec
        {
            internal readonly string Name;
            internal readonly int Ix0;
            internal readonly int Iz0;
            internal readonly int Ix1;
            internal readonly int Iz1;
            internal readonly string NestsIn;
            internal readonly Vector2Int[] OpensInto;

            internal WarehousePartSpec(string name, int ix0, int iz0, int ix1, int iz1, string nestsIn,
                params Vector2Int[] opensInto)
            {
                Name = name;
                Ix0 = ix0;
                Iz0 = iz0;
                Ix1 = ix1;
                Iz1 = iz1;
                NestsIn = nestsIn;
                OpensInto = opensInto;
            }
        }

        private static readonly WarehousePartSpec[] s_WarehouseParts =
        {
            new("Loading yard", -1, 21, 36, 26, null,
                new Vector2Int(0, 20), new Vector2Int(6, 20), new Vector2Int(7, 20),
                new Vector2Int(8, 20), new Vector2Int(9, 20), new Vector2Int(19, 20),
                new Vector2Int(20, 20), new Vector2Int(21, 20), new Vector2Int(22, 20)),
            new("Truck gate", 12, 26, 14, 26, "Loading yard"),
            new("Truck exit", 23, 26, 25, 26, "Loading yard"),
            new("Truck holding bay", 31, 21, 36, 26, "Loading yard"),
            new("Refuse / recycling", 0, 22, 4, 25, "Loading yard"),
            new("Covered pallet return", 27, 22, 30, 25, "Loading yard"),
            new("Landscape W", -1, -1, -1, 20, null),
            new("Landscape S", 0, -1, 18, -1, null, new Vector2Int(6, 0)),
            new("Entrance forecourt", 19, -1, 29, -1, null, new Vector2Int(26, 0)),
            new("Staff parking", 30, -1, 33, 6, null),
            new("Car park entry", 30, -1, 31, -1, "Staff parking"),
            new("Landscape NE", 30, 7, 33, 20, null),
            new("Landscape E", 34, -1, 36, 20, null)
        };

        internal readonly struct WarehouseZoneSpec
        {
            internal readonly string Name;
            internal readonly string Parent;
            internal readonly string Kind;
            internal readonly Vector2Int[] Cells;

            internal WarehouseZoneSpec(string name, string parent, string kind, Vector2Int[] cells)
            {
                Name = name;
                Parent = parent;
                Kind = kind;
                Cells = cells;
            }
        }

        private static readonly WarehouseZoneSpec[] s_WarehouseZones =
        {
            new("Receiving", null, "receiving", Cells((2, 18, 9, 20), (0, 18, 1, 18))),
            new("Inbound staging", null, "receiving", WarehouseCells(0, 15, 5, 17)),
            new("Inspection", null, "receiving", WarehouseCells(0, 13, 5, 14)),
            new("Dispatch", null, "dispatch", WarehouseCells(18, 18, 24, 20)),
            new("Outbound staging", null, "dispatch", WarehouseCells(18, 15, 24, 17)),
            new("Pick / pack", null, "pickpack", WarehouseCells(18, 7, 24, 14)),
            new("Packing staging", "Pick / pack", "pickpack", WarehouseCells(19, 8, 23, 9)),
            new("Rear cross-aisle", null, "aisle", WarehouseCells(10, 17, 17, 20)),
            new("Middle cross-aisle", null, "aisle", WarehouseCells(5, 6, 17, 7)),
            new("Front cross-aisle", null, "aisle", WarehouseCells(5, 1, 17, 2)),
            new("Oversize storage", null, "oversize", WarehouseCells(0, 1, 4, 5)),
            new("Pedestrian route", null, "pedestrian",
                Cells((0, 0, 18, 0), (18, 1, 18, 6), (19, 6, 25, 6), (25, 7, 25, 20))),
            Crossing("M", "Middle cross-aisle", 6), Crossing("M", "Middle cross-aisle", 10),
            Crossing("M", "Middle cross-aisle", 14), Crossing("F", "Front cross-aisle", 6),
            Crossing("F", "Front cross-aisle", 10), Crossing("F", "Front cross-aisle", 14)
        };

        internal static IReadOnlyList<WarehousePartSpec> WarehouseParts() => s_WarehouseParts;

        internal static IReadOnlyList<WarehouseZoneSpec> WarehouseZones() => s_WarehouseZones;

        private static WarehouseZoneSpec Crossing(string row, string parent, int x) =>
            new("Crossing " + row + x, parent, "crossing",
                WarehouseCells(x, row == "M" ? 6 : 1, x, row == "M" ? 7 : 2));

        private static Vector2Int[] WarehouseCells(int x0, int z0, int x1, int z1)
        {
            var cells = new List<Vector2Int>((x1 - x0 + 1) * (z1 - z0 + 1));
            for (var ix = x0; ix <= x1; ix++)
            for (var iz = z0; iz <= z1; iz++)
                cells.Add(new Vector2Int(ix, iz));
            return cells.ToArray();
        }

        private static Vector2Int[] Cells(params (int x0, int z0, int x1, int z1)[] rects)
        {
            var cells = new List<Vector2Int>();
            foreach (var (x0, z0, x1, z1) in rects)
                cells.AddRange(WarehouseCells(x0, z0, x1, z1));
            return cells.ToArray();
        }

        /// <summary>The fixed 30x21 warehouse plan. No random draws are used here.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceWarehouseRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>(s_WarehouseRooms.Length);
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
                for (var z = 0; z < depth; z++)
                    roomAt[x, z] = -1;

            foreach (var spec in s_WarehouseRooms)
                AddWarehouseRoom(context.Plan, level, rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static void AddWarehouseRoom(GenerationPlan plan, int level, List<RoomRegion> rooms, int[,] roomAt,
            (string Name, RoomType Type, int Ix0, int Iz0, int Ix1, int Iz1, int[] Extra) spec)
        {
            var index = rooms.Count;
            rooms.Add(new RoomRegion(spec.Ix0, spec.Iz0, spec.Ix1 + 1, spec.Iz1 + 1,
                spec.Name, spec.Type));
            for (var x = spec.Ix0; x <= spec.Ix1; x++)
                for (var z = spec.Iz0; z <= spec.Iz1; z++)
                    ClaimWarehouseCell(plan, level, roomAt, index, x, z);
            if (spec.Extra == null)
                return;
            for (var i = 0; i + 1 < spec.Extra.Length; i += 2)
                ClaimWarehouseCell(plan, level, roomAt, index, spec.Extra[i], spec.Extra[i + 1]);
        }

        private static void ClaimWarehouseCell(GenerationPlan plan, int level, int[,] roomAt, int room, int x, int z)
        {
            if (x < 0 || z < 0 || x >= roomAt.GetLength(0) || z >= roomAt.GetLength(1))
                return;
            if (IsCut(plan, level, x, z)) // warehouse dispatch
                return;
            if (roomAt[x, z] < 0)
                roomAt[x, z] = room;
        }

        /// <summary>Exactly the reference's eleven exterior doors: yard, reception, check-in and eight docks.</summary>
        private static HashSet<int> PickWarehouseDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int> { 6, 26, 30, 36, 37, 38, 39, 49, 50, 51, 52 };
            settings.GroundDoorCount = doors.Count;
            plan.PrimaryDoorSegmentIndex = 26;
            return doors;
        }

        /// <summary>One reachability seed per zone, from the exterior doors the picker chose.</summary>
        private static List<int> WarehouseReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>();
            if (level != 0 || context == null)
                return seeds;

            foreach (var door in PickWarehouseDoorIndices(context.Plan, context.Settings, width, depth))
            {
                var cell = PoliceDoorCell(door, width, depth);
                var room = roomAt[cell.ix, cell.iz];
                if (room >= 0 && room < rooms.Count && !seeds.Contains(room))
                    seeds.Add(room);
            }

            return seeds;
        }

        private static List<LargeCoreRect> WarehouseCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        /// <summary>A warehouse is a single fixed slab: it never cuts its footprint.</summary>
        private static List<RectInt> WarehouseFootprintCutouts(GenerationPlan plan,
            ResidentialHouseTemplate template, int level) => new();

        /// <summary>Exactly the reference interior doors; every other shared edge stays solid.</summary>
        private static void ApplyWarehouseDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            var width = roomAt.GetLength(0);
            var depth = roomAt.GetLength(1);
            var doors = new HashSet<(int ax, int az, int bx, int bz)>();
            foreach (var door in s_WarehouseDoors)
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

        private static List<(Vector2Int owned, Vector2Int outside)> WarehouseVehicleDoorEdges(
            GenerationPlan plan, ResidentialHouseTemplate template, int level)
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>();
            if (level != 0)
                return edges;
            foreach (var index in s_WarehouseDockEdges)
                edges.Add(VehicleDoorEdge(index, plan.Width, plan.Depth));
            return edges;
        }

        private static List<LargeFixture> WarehouseFixtures(int level)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0)
                return fixtures;
            foreach (var spec in s_WarehouseFixtures)
                fixtures.Add(new LargeFixture(new RectInt(spec.X, spec.Z, spec.W, spec.H), spec.Kind, spec.Yaw));
            return fixtures;
        }

        internal static ResidentialHouseTemplate CreateWarehouseTemplate()
        {
            var template = ScriptableObject.CreateInstance<ResidentialHouseTemplate>();
            template.name = WarehouseDisplayName;
            template.DisplayName = WarehouseDisplayName;
            template.LotType = CityDistrictType.Industrial;
            template.PreferredFloorCount = 1;
            template.MinFootprintWidth = 30;
            template.MaxFootprintWidth = 30;
            template.MinFootprintDepth = 21;
            template.MaxFootprintDepth = 21;
            template.MinExteriorDoors = 11;
            template.MaxExteriorDoors = 11;
            template.RequiredRooms = new[]
            {
                Entry(RoomType.Reception, 2), Entry(RoomType.Stockroom, 1),
                Entry(RoomType.Storage, 2), Entry(RoomType.Workshop, 1),
                Entry(RoomType.Utility, 2), Entry(RoomType.StaffRoom, 1),
                Entry(RoomType.ExamRoom, 1), Entry(RoomType.LockerRoom, 1),
                Entry(RoomType.Bathroom, 2), Entry(RoomType.Hallway, 1),
                Entry(RoomType.Office, 1), Entry(RoomType.Briefing, 1),
                Entry(RoomType.ProductionHall, 1)
            };
            return template;
        }
    }
}
#endif
