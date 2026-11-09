#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string LibraryDisplayName = "Library";

        internal static bool UsesLibraryProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.CityCore && t.DisplayName == LibraryDisplayName;

        /// <summary>The LI1 library as a fixed 15x11 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceLibraryRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 15 || depth != 11)
                return (rooms, roomAt);

            foreach (var spec in LibraryRoomSpecs)
                AddLibraryRoom(rooms, roomAt, spec.Name, spec.Type, spec.Spans);
            return (rooms, roomAt);
        }

        private static int AddLibraryRoom(List<RoomRegion> rooms, int[,] roomAt, string name,
            RoomType type, params (int x0, int z0, int x1, int z1)[] spans)
        {
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = int.MinValue;
            var maxZ = int.MinValue;
            foreach (var span in spans)
            {
                minX = Mathf.Min(minX, span.x0);
                minZ = Mathf.Min(minZ, span.z0);
                maxX = Mathf.Max(maxX, span.x1);
                maxZ = Mathf.Max(maxZ, span.z1);
            }

            var index = rooms.Count;
            rooms.Add(new RoomRegion(minX, minZ, maxX, maxZ, name, type));
            foreach (var span in spans)
            for (var x = span.x0; x < span.x1; x++)
            for (var z = span.z0; z < span.z1; z++)
                if (x >= 0 && z >= 0 && x < roomAt.GetLength(0) && z < roomAt.GetLength(1) && roomAt[x, z] < 0)
                    roomAt[x, z] = index;
            return index;
        }

        /// <summary>The 29 fixed doors, the eleven arch openings, and nothing else open.</summary>
        private static List<PlannedInteriorWallSegment> PlanLibraryInteriorWalls(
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
                        out var a, out var b) && LibraryDoorSet.Contains(GasEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !LibraryOpenEdge.Contains(GasEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            AddLibraryArch(archSpans, rooms, "Arrival lobby", "Self-service", 8f * CellSize,
                3f * CellSize - CellSize * 0.5f, true, 2);
            AddLibraryArch(archSpans, rooms, "Self-service", "Stack hall", 8f * CellSize,
                5f * CellSize - CellSize * 0.5f, true, 2);
            AddLibraryArch(archSpans, rooms, "Stack hall", "Computer area", 10f * CellSize + CellSize * 0.5f,
                5f * CellSize, false, 4);
            AddLibraryArch(archSpans, rooms, "Arrival lobby", "Reception / loans", 5f * CellSize,
                3f * CellSize - CellSize * 0.5f, true, 3);
            return planned;
        }

        private static void AddLibraryArch(List<ArchSpan> spans, List<RoomRegion> rooms,
            string nameA, string nameB, float x, float z, bool alongX, int tiles)
        {
            var a = LibraryRoomIndex(rooms, nameA);
            var b = LibraryRoomIndex(rooms, nameB);
            if (a < 0 || b < 0)
                return;
            var rotation = alongX ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
            var toward = alongX
                ? new Vector3(0f, 0f, InteriorWallInset)
                : new Vector3(-InteriorWallInset, 0f, 0f);
            spans.Add(new ArchSpan(new Vector3(x, 0f, z), rotation, toward, tiles, a, b, 0));
        }

        private static int LibraryRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        private static HashSet<(int, int, int, int)> BuildLibraryEdges(
            IReadOnlyList<(int ax, int az, int bx, int bz)> edges)
        {
            var set = new HashSet<(int, int, int, int)>();
            foreach (var (ax, az, bx, bz) in edges)
                set.Add(GasEdge((ax, az), (bx, bz)));
            return set;
        }

        private static HashSet<(int x, int z, int ox, int oz)> BuildLibraryWindows()
        {
            var set = new HashSet<(int x, int z, int ox, int oz)>();
            foreach (var (x, z) in LibraryFrontWindowCells) set.Add((x, z, x, -1));
            foreach (var (x, z) in LibraryBackWindowCells) set.Add((x, z, x, 11));
            foreach (var (x, z) in LibraryWestWindowCells) set.Add((x, z, -1, z));
            foreach (var (x, z, ox, oz) in LibraryCutWindowCells) set.Add((x, z, ox, oz));
            return set;
        }

        internal static bool IsLibraryWindowEdge(Vector2Int owned, Vector2Int outside) =>
            LibraryWindowEdges.Contains((owned.x, owned.y, outside.x, outside.y));

        private static bool LibraryWindowSegment(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth)
        {
            if (level != 0)
                return false;
            var edge = VehicleDoorEdge(segmentIndex, levelWidth, levelDepth);
            return IsLibraryWindowEdge(edge.owned, edge.outside);
        }

        /// <summary>The three facade doors: vestibule pair and the rear delivery door at x=1.</summary>
        private static HashSet<int> PickLibraryDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 15 && groundDepth == 11)
                foreach (var index in LibraryDoorIndices)
                    doors.Add(index);

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>The one cut-out door: Computer area out into the Reading garden.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> LibraryCutoutDoors(int level)
        {
            var doors = new List<(Vector2Int owned, Vector2Int cut)>();
            if (level != 0)
                return doors;
            foreach (var (x, z, ox, oz) in LibraryCutDoorCells)
                doors.Add((new Vector2Int(x, z), new Vector2Int(ox, oz)));
            return doors;
        }

        /// <summary>A one-storey library has no stair cores.</summary>
        private static List<LargeCoreRect> LibraryCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        private static List<int> LibraryReachSeeds(List<RoomRegion> rooms, int level)
        {
            var seeds = new List<int>();
            if (level != 0)
                return seeds;
            var vestibule = LibraryRoomIndex(rooms, "Vestibule");
            if (vestibule >= 0)
                seeds.Add(vestibule);
            return seeds;
        }

        private static List<LargeFixture> LibraryFixtures(int level)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0)
                return fixtures;
            foreach (var spec in LibraryFixtureSpecs)
                fixtures.Add(new LargeFixture(new RectInt(spec.X, spec.Z, spec.W, spec.H),
                    spec.Kind, spec.Yaw, spec.Depth));
            return fixtures;
        }
    }
}
#endif
