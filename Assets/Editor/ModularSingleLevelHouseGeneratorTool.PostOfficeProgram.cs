#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string PostOfficeDisplayName = "Post Office";

        internal static bool IsPostOfficeDisplayName(string displayName) =>
            displayName == PostOfficeDisplayName;

        internal static bool UsesPostOfficeProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && IsPostOfficeDisplayName(t.DisplayName);

        /// <summary>Retail window-rule hook: the same predicate this program uses for its own perimeter.</summary>
        private static bool PostOfficeWindowRule(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth) =>
            IsPostOfficeWindowEdge(segmentIndex, levelWidth, levelDepth); // post-office dispatch

        /// <summary>The PO1 reference post office as a fixed 13x10 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlacePostOfficeRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 13 || depth != 10)
                return (rooms, roomAt);

            foreach (var spec in PostOfficeRooms)
                AddPostOfficeRoom(rooms, roomAt, spec);
            return (rooms, roomAt);
        }

        private static int AddPostOfficeRoom(List<RoomRegion> rooms, int[,] roomAt, PostOfficeRoomSpec spec)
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

        /// <summary>The fixed door set, with the two counter lines left as arches.</summary>
        private static List<PlannedInteriorWallSegment> PlanPostOfficeInteriorWalls(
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
                        out var a, out var b) && PostOfficeDoors.Contains(GasEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !PostOfficeOpenEdges.Contains(GasEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            AddPostOfficeArch(archSpans, rooms, "Customer lobby", "Service counters", 6f, 7.5f, 6, 0);
            AddPostOfficeArch(archSpans, rooms, "Customer lobby", "Parcel collection", 0f, 4.5f, 2, 1);
            return planned;
        }

        private static void AddPostOfficeArch(List<ArchSpan> spans, List<RoomRegion> rooms, string roomA,
            string roomB, float x, float z, int tiles, int ordinal)
        {
            var a = PostOfficeRoomIndex(rooms, roomA);
            var b = PostOfficeRoomIndex(rooms, roomB);
            if (a < 0 || b < 0)
                return;
            spans.Add(new ArchSpan(new Vector3(x, 0f, z), Quaternion.Euler(0f, 0f, 0f),
                Vector3.forward, tiles, a, b, ordinal));
        }

        private static int PostOfficeRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        /// <summary>Front doors x=8,9,11, back x=1,2,10 and the east staff door at z=3.</summary>
        private static HashSet<int> PickPostOfficeDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 13 && groundDepth == 10)
            {
                doors.Add(8);
                doors.Add(9);
                doors.Add(11);
                doors.Add(14);
                doors.Add(15);
                doors.Add(23);
                doors.Add(39);
            }

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        private static List<int> PostOfficeReachSeeds(List<RoomRegion> rooms, int level)
        {
            var seeds = new List<int>();
            if (level != 0)
                return seeds;
            AddPostOfficeSeed(seeds, rooms, "Vestibule");
            AddPostOfficeSeed(seeds, rooms, "PO box lobby");
            AddPostOfficeSeed(seeds, rooms, "Receiving");
            AddPostOfficeSeed(seeds, rooms, "Dispatch staging");
            AddPostOfficeSeed(seeds, rooms, "Staff corridor");
            return seeds;
        }

        private static void AddPostOfficeSeed(List<int> seeds, List<RoomRegion> rooms, string name)
        {
            var index = PostOfficeRoomIndex(rooms, name);
            if (index >= 0)
                seeds.Add(index);
        }

        /// <summary>Deterministic windows: ten on the front, two on the east wall.</summary>
        private static bool IsPostOfficeWindowEdge(int segmentIndex, int width, int depth)
        {
            if (segmentIndex < 0 || segmentIndex >= 2 * width + 2 * depth)
                return false;
            if (segmentIndex < width)
            {
                var x = segmentIndex;
                return x <= 7 || x == 10 || x == 12;
            }

            if (segmentIndex < 2 * width + depth)
                return false;
            var z = segmentIndex - 2 * width - depth;
            return z == 8 || z == 9;
        }

        /// <summary>The three back doors keep their pick but become roller doors.</summary>
        private static List<(Vector2Int owned, Vector2Int outside)> PostOfficeVehicleDoorEdges(
            GenerationPlan plan, int level)
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>();
            if (level != 0 || plan == null || plan.Width != 13 || plan.Depth != 10)
                return edges;
            edges.Add((new Vector2Int(1, 9), new Vector2Int(1, 10)));
            edges.Add((new Vector2Int(2, 9), new Vector2Int(2, 10)));
            edges.Add((new Vector2Int(10, 9), new Vector2Int(10, 10)));
            return edges;
        }

        private static List<LargeFixture> PlacePostOfficeFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0 || context?.Plan?.Width != 13 || context.Plan.Depth != 10)
                return fixtures;
            foreach (var spec in PostOfficeFixtureCells)
                fixtures.Add(new LargeFixture(new RectInt(spec.X, spec.Z, spec.W, spec.H), spec.Kind,
                    spec.Yaw, spec.Depth));
            return fixtures;
        }

        /// <summary>A one-storey post office has no stair cores.</summary>
        private static List<LargeCoreRect> PostOfficeCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();
    }
}
#endif
