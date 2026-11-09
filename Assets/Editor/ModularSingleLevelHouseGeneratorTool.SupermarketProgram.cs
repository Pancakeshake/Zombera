#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string SupermarketDisplayName = "Supermarket";

        internal static bool UsesSupermarketProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == SupermarketDisplayName;

        /// <summary>The SM1a reference store as a fixed 15x12 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceSupermarketRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 15 || depth != 12)
                return (rooms, roomAt);

            foreach (var spec in SupermarketRooms)
                AddSupermarketRoom(rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static int AddSupermarketRoom(List<RoomRegion> rooms, int[,] roomAt,
            SupermarketRoomSpec spec)
        {
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = int.MinValue;
            var maxZ = int.MinValue;
            foreach (var span in spec.Spans)
            {
                minX = Mathf.Min(minX, span.x0);
                minZ = Mathf.Min(minZ, span.z0);
                maxX = Mathf.Max(maxX, span.x1);
                maxZ = Mathf.Max(maxZ, span.z1);
            }

            var index = rooms.Count;
            rooms.Add(new RoomRegion(minX, minZ, maxX, maxZ, spec.Name, spec.Type));
            foreach (var span in spec.Spans)
            for (var x = span.x0; x < span.x1; x++)
            for (var z = span.z0; z < span.z1; z++)
                if (x >= 0 && z >= 0 && x < roomAt.GetLength(0) && z < roomAt.GetLength(1) &&
                    roomAt[x, z] < 0)
                    roomAt[x, z] = index;
            return index;
        }

        /// <summary>The fixed door set, with the four counter fronts left as arches.</summary>
        private static List<PlannedInteriorWallSegment> PlanSupermarketInteriorWalls(
            Dictionary<(int, int), List<InteriorWallSegment>> boundaries,
            List<RoomRegion> rooms, int[,] roomAt, int width, int depth,
            HashSet<(int ix, int iz)> doorCells,
            List<ArchSpan> archSpans, List<PlannedInteriorWallSegment> archRemoved)
        {
            var planned = new List<PlannedInteriorWallSegment>();
            foreach (var kv in boundaries)
            {
                var segments = kv.Value;
                for (var i = 0; i < segments.Count; i++)
                {
                    var interior = segments[i];
                    var isDoor = TryWallCellPair(width, depth,
                        new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i, false),
                        out var a, out var b) && SupermarketDoors.Contains(SupermarketEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !SupermarketArchEdges.Contains(SupermarketEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            foreach (var spec in SupermarketArches)
                AddSupermarketArch(archSpans, rooms, spec);
            return planned;
        }

        private static void AddSupermarketArch(List<ArchSpan> spans, List<RoomRegion> rooms,
            SupermarketArchSpec spec)
        {
            var a = SupermarketRoomIndex(rooms, spec.RoomA);
            var b = SupermarketRoomIndex(rooms, spec.RoomB);
            if (a < 0 || b < 0)
                return;

            // The reference uses the first tile's wall as the span origin and a unit open-side direction.
            spans.Add(new ArchSpan(new Vector3(spec.X, 0f, spec.Z),
                Quaternion.Euler(0f, spec.AlongX ? 0f : 90f, 0f),
                spec.AlongX ? Vector3.forward : Vector3.right, spec.Tiles, a, b, spans.Count));
        }

        private static (int ax, int az, int bx, int bz) SupermarketEdge((int x, int z) a, (int x, int z) b) =>
            a.x < b.x || (a.x == b.x && a.z < b.z)
                ? (a.x, a.z, b.x, b.z)
                : (b.x, b.z, a.x, a.z);

        private static int SupermarketRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        /// <summary>The six SM1a exterior doors: three front, one rear, one west, one east.</summary>
        private static HashSet<int> PickSupermarketDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 15 && groundDepth == 12)
                foreach (var index in SupermarketExteriorDoors)
                    doors.Add(index);

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        private static List<int> SupermarketReachSeeds(List<RoomRegion> rooms, int level)
        {
            var seeds = new List<int>();
            if (level != 0)
                return seeds;
            foreach (var name in SupermarketReachRoomNames)
            {
                var index = SupermarketRoomIndex(rooms, name);
                if (index >= 0)
                    seeds.Add(index);
            }

            return seeds;
        }

        /// <summary>Segment 52 is Receiving's east roller door.</summary>
        private static List<(Vector2Int owned, Vector2Int outside)> SupermarketVehicleDoorEdges(
            GenerationPlan plan, int level)
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>();
            if (level != 0 || plan == null || plan.Width != 15 || plan.Depth != 12)
                return edges;
            edges.Add((new Vector2Int(14, 10), new Vector2Int(15, 10)));
            return edges;
        }

        /// <summary>A one-storey supermarket has no stair cores.</summary>
        private static List<LargeCoreRect> SupermarketCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        private static List<LargeFixture> PlaceSupermarketFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            if (level != 0 || context?.Plan?.Width != 15 || context.Plan.Depth != 12)
                return new List<LargeFixture>();
            return SupermarketFixtureTable();
        }

        internal static List<LargeFixture> SupermarketFixtureTable()
        {
            var fixtures = new List<LargeFixture>(SupermarketFixtureCells.Length);
            foreach (var spec in SupermarketFixtureCells)
                fixtures.Add(new LargeFixture(new RectInt(spec.X, spec.Z, spec.W, spec.H), spec.Kind,
                    spec.Yaw, spec.Depth));
            return fixtures;
        }
    }
}
#endif
